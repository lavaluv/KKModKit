using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using ActionGame.H;
using BepInEx;
using BepInEx.Bootstrap;
using ChaCustom;
using BepInEx.Logging;
using HarmonyLib;
using Manager;
using Mono.Cecil;
using UnityEngine;

namespace KKModKit.TestHarness
{
    /// <summary>
    /// 常驻测试宿主：不退出游戏即可反复进入/退出 H 场景，并支持热加载热补丁程序集。
    ///
    /// 控制协议（文件位于游戏根目录）：
    ///   - dev-harness.command：由外部脚本原子写入，一行 "id<TAB>command args"
    ///   - dev-harness.result ：插件执行完成后写入 id/status/message
    ///
    /// 命令：
    ///   ping | state | wait_title
    ///   enter_h [femaleCardRel] [maleCardRel] | exit_h | reenter_h
    ///   enter_maker [female|male] [tpose|normal] | exit_maker | reenter_maker [female|male] [tpose|normal]
    ///   hotload <name> | unload <name> | unload_all
    ///   plugins [filter] | plugin_disable <guid|name|asm> | plugin_enable <...> | plugin_toggle <...>
    ///   quit
    ///
    /// 热补丁约定（无需引用本插件）：
    ///   程序集放在游戏根目录 hotpatch/&lt;name&gt;.dll，入口类优先查找 KKModKit.HotPatch.Entry，
    ///   否则查找任意公开静态方法 Start(HarmonyLib.Harmony, UnityEngine.GameObject)。
    ///   可选静态方法 Stop()。卸载时会调用 Stop、UnpatchSelf 并销毁该程序集中的 MonoBehaviour。
    /// </summary>
    [BepInPlugin("org.kkmodkit.testharness", "KK Test Harness", "1.1.1")]
    [BepInProcess("Koikatu.exe")]
    public class Plugin : BaseUnityPlugin
    {
        private const string CommandFileName = "dev-harness.command";
        private const string ResultFileName = "dev-harness.result";
        private const string HotPatchDirName = "hotpatch";
        private const string DefaultFemaleCard = @"UserData\chara\female\target.png";
        private const string DefaultMaleCard = @"UserData\chara\male\testm.png";

        internal static Plugin Instance;
        private static string CommandPath { get { return Path.Combine(Paths.GameRootPath, CommandFileName); } }
        private static string ResultPath { get { return Path.Combine(Paths.GameRootPath, ResultFileName); } }
        private static string HotPatchDir { get { return Path.Combine(Paths.GameRootPath, HotPatchDirName); } }

        private sealed class LoadedPatch
        {
            public string Name;
            public string Path;
            public Assembly Assembly;
            public Harmony Harmony;
            public Type EntryType;
            public MethodInfo StopMethod;
            public long Generation;
        }

        private sealed class CmdResult
        {
            public string Status = "ok";
            public string Message = "";
        }

        private readonly Dictionary<string, LoadedPatch> _patches = new Dictionary<string, LoadedPatch>(StringComparer.OrdinalIgnoreCase);
        private readonly List<GameObject> _hosts = new List<GameObject>();
        private GameObject _host;
        private bool _busy;
        private long _patchGeneration;
        private float _nextFilePoll;
        private float _nextPluginSweep;

        private sealed class SavedHarmonyPatch
        {
            public MethodBase Original;
            public HarmonyPatchType Type;
            public Patch Patch;
        }

        private sealed class DisabledPluginState
        {
            public Assembly Assembly;
            public string AssemblyName;
            public List<string> PluginGuis = new List<string>();
            public List<string> PluginNames = new List<string>();
            public Dictionary<int, MonoBehaviour> DisabledComponents = new Dictionary<int, MonoBehaviour>();
            public List<SavedHarmonyPatch> RemovedPatches = new List<SavedHarmonyPatch>();
            public int NewlyDisabledComponents;
        }

        private readonly Dictionary<string, DisabledPluginState> _disabledPlugins = new Dictionary<string, DisabledPluginState>(StringComparer.OrdinalIgnoreCase);
        private static Harmony _toggleHarmony;
        private static Harmony _makerTPoseHarmony;
        private static bool _makerTPosePending;
        internal static bool SuppressMakerTPose;

        private static void TryInstallMakerTPosePatches()
        {
            if (_makerTPoseHarmony != null) return;
            try
            {
                var h = new Harmony("org.kkmodkit.testharness.makertpose");
                MethodInfo init = AccessTools.Method(typeof(CustomScene), "Initialize");
                if (init != null)
                {
                    h.Patch(init, postfix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(OnCustomSceneInitialized), BindingFlags.Static | BindingFlags.NonPublic)));
                }
                else
                {
                    Instance.Logger.LogWarning("[Harness] CustomScene.Initialize not found; early Maker T-Pose disabled");
                }
                Type md = AccessTools.TypeByName("KK_Plugins.MakerDefaults");
                if (md != null)
                {
                    MethodInfo finished = AccessTools.Method(md, "MakerFinishedLoading", new Type[] { typeof(object), typeof(EventArgs) });
                    if (finished != null)
                    {
                        h.Patch(finished, postfix: new HarmonyMethod(typeof(Plugin).GetMethod(nameof(OnMakerDefaultsFinished), BindingFlags.Static | BindingFlags.NonPublic)));
                    }
                }
                _makerTPoseHarmony = h;
            }
            catch (Exception e)
            {
                Instance.Logger.LogWarning("[Harness] early Maker T-Pose patch failed: " + e.Message);
            }
        }

        private static void OnCustomSceneInitialized()
        {
            if (SuppressMakerTPose) return;
            try
            {
                var cb = CustomBase.IsInstance() ? Singleton<CustomBase>.Instance : null;
                if (cb == null || cb.chaCtrl == null) return;
                string info;
                if (ApplyMakerTPose(cb, cb.chaCtrl, out info))
                {
                    _makerTPosePending = true;
                    if (Instance != null) Instance.Logger.LogInfo("[Harness] Maker initial pose -> " + info);
                }
            }
            catch (Exception e)
            {
                if (Instance != null) Instance.Logger.LogWarning("[Harness] early Maker T-Pose failed: " + e.Message);
            }
        }

        private static void OnMakerDefaultsFinished()
        {
            if (SuppressMakerTPose || !_makerTPosePending) return;
            try
            {
                var cb = CustomBase.IsInstance() ? Singleton<CustomBase>.Instance : null;
                if (cb == null || cb.chaCtrl == null) return;
                string info;
                ApplyMakerTPose(cb, cb.chaCtrl, out info);
                _makerTPosePending = false;
            }
            catch (Exception e)
            {
                if (Instance != null) Instance.Logger.LogWarning("[Harness] MakerDefaults T-Pose override failed: " + e.Message);
            }
        }

        private void Awake()
        {
            if (!System.IO.File.Exists(System.IO.Path.Combine(Paths.GameRootPath, ".kit-ready")) ||
                !System.IO.File.Exists(System.IO.Path.Combine(Paths.GameRootPath, ".kit-tools")))
            {
                enabled = false;
                return;
            }
            Instance = this;
            InstallLaunchDisplay();
            TryInstallMakerTPosePatches();
            try { File.Delete(CommandPath); } catch { }
            try { File.Delete(ResultPath); } catch { }
            _host = new GameObject("KKModKitHotPatchHost");
            DontDestroyOnLoad(_host);
            _hosts.Add(_host);
            Logger.LogInfo("TestHarness ready.");
        }

        private static int? launchWidth, launchHeight, launchFullscreen;

        private void InstallLaunchDisplay()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 1; i + 1 < args.Length; i++)
            {
                int value;
                if (!int.TryParse(args[i + 1], out value)) continue;
                switch (args[i].ToLowerInvariant())
                {
                    case "-screen-width": if (value > 0) launchWidth = value; break;
                    case "-screen-height": if (value > 0) launchHeight = value; break;
                    case "-screen-fullscreen": if (value == 0 || value == 1) launchFullscreen = value; break;
                }
            }
            if (!launchWidth.HasValue && !launchHeight.HasValue && !launchFullscreen.HasValue) return;
            try
            {
                // InitScene reapplies setup.xml after Unity processes its arguments.
                // Replace only that call, leaving quality settings and later changes alone.
                new Harmony("org.kkmodkit.testharness.display").Patch(
                    AccessTools.Method(AccessTools.TypeByName("InitScene"), "xmlRead"),
                    transpiler: new HarmonyMethod(typeof(Plugin), nameof(ReplaceLaunchDisplay)));
            }
            catch (Exception e) { Logger.LogWarning("[Harness] Cannot apply launch display: " + e.Message); }
        }

        private static IEnumerable<CodeInstruction> ReplaceLaunchDisplay(IEnumerable<CodeInstruction> instructions)
        {
            var original = AccessTools.Method(typeof(Screen), nameof(Screen.SetResolution),
                new[] { typeof(int), typeof(int), typeof(bool) });
            var replacement = AccessTools.Method(typeof(Plugin), nameof(ApplyLaunchDisplay));
            bool found = false;
            foreach (var instruction in instructions)
            {
                if (original != null && original.Equals(instruction.operand))
                {
                    instruction.operand = replacement;
                    found = true;
                }
                yield return instruction;
            }
            if (!found) Instance.Logger.LogWarning("[Harness] InitScene resolution call not found");
        }

        private static void ApplyLaunchDisplay(int width, int height, bool full)
        {
            int w = launchWidth ?? width, h = launchHeight ?? height;
            bool fullscreen = launchFullscreen.HasValue ? launchFullscreen.Value == 1 : full;
            Instance.Logger.LogInfo("[Harness] setup.xml " + width + "x" + height + " full=" + full +
                " -> requested " + w + "x" + h + " full=" + fullscreen);
            Screen.SetResolution(w, h, fullscreen);
        }

        private void Update()
        {
            if (_disabledPlugins.Count > 0 && Time.unscaledTime >= _nextPluginSweep)
            {
                _nextPluginSweep = Time.unscaledTime + 0.25f;
                foreach (var st in _disabledPlugins.Values)
                    DisableAssemblyComponents(st);
            }
            if (_busy) return;
            if (Time.unscaledTime < _nextFilePoll) return;
            _nextFilePoll = Time.unscaledTime + 0.05f;
            if (!File.Exists(CommandPath)) return;

            string raw;
            try
            {
                raw = File.ReadAllText(CommandPath, Encoding.UTF8);
                File.Delete(CommandPath);
            }
            catch { return; }

            raw = (raw ?? "").Trim();
            if (raw.Length == 0) return;
            int tab = raw.IndexOf('\t');
            string id, line;
            if (tab < 0)
            {
                id = raw;
                line = "";
            }
            else
            {
                id = raw.Substring(0, tab).Trim();
                line = raw.Substring(tab + 1).Trim();
            }
            if (line.Length == 0) return;

            _busy = true;
            StartCoroutine(ExecuteCommand(id, line));
        }

        private IEnumerator ExecuteCommand(string id, string line)
        {
            string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            string cmd = parts.Length > 0 ? parts[0].ToLowerInvariant() : "";
            string[] args = parts.Length > 1 ? parts.Skip(1).ToArray() : new string[0];
            CmdResult result = new CmdResult();
            Logger.LogInfo("[Harness] cmd id=" + id + " " + line);

            if (cmd == "ping")
            {
                result.Message = "pong";
            }
            else if (cmd == "zipmod")
            {
                try
                {
                    var loader = AppDomain.CurrentDomain.GetAssemblies()
                        .Select(a => a.GetType("Sideloader.Sideloader")).First(t => t != null);
                    var manifest = loader.GetMethod("GetManifest", new[] { typeof(string) })
                        .Invoke(null, new object[] { args[0] });
                    if (manifest == null) throw new Exception("GUID not loaded");
                    var version = (string)manifest.GetType().GetProperty("Version").GetValue(manifest, null);
                    if (version != args[1]) throw new Exception("Unexpected version " + version);
                    result.Message = "Sideloader OK " + args[0] + " " + version;
                }
                catch (Exception ex) { result.Status = "error"; result.Message = "Sideloader check failed " + ex.Message; }
            }
            else if (cmd == "state")
            {
                result.Message = DescribeState();
            }
            else if (cmd == "wait_title")
            {
                yield return WaitTitleRoutine(args.Length > 0 ? 30f : 60f, result);
            }
            else if (cmd == "enter_h")
            {
                string female = args.Length > 0 ? args[0] : DefaultFemaleCard;
                string male = args.Length > 1 ? args[1] : DefaultMaleCard;
                yield return EnterHRoutine(female, male, result);
            }
            else if (cmd == "exit_h")
            {
                yield return ExitHRoutine(false, result);
            }
            else if (cmd == "reenter_h")
            {
                yield return ExitHRoutine(true, result);
                if (result.Status == "ok")
                    yield return EnterHRoutine(DefaultFemaleCard, DefaultMaleCard, result);
            }
            else if (cmd == "enter_maker")
            {
                yield return EnterMakerRoutine(args.Length > 0 ? args[0] : "female", args.Length > 1 ? args[1] : "tpose", result);
            }
            else if (cmd == "exit_maker")
            {
                yield return ExitMakerRoutine(result);
            }
            else if (cmd == "reenter_maker")
            {
                yield return ExitMakerRoutine(result);
                if (result.Status == "ok")
                    yield return EnterMakerRoutine(args.Length > 0 ? args[0] : "female", args.Length > 1 ? args[1] : "tpose", result);
            }
            else if (cmd == "hotload")
            {
                if (args.Length < 1) { result.Status = "error"; result.Message = "hotload requires <name>"; }
                else
                {
                    yield return UnloadPatchRoutine(args[0], result);
                    if (result.Status == "ok") yield return null;
                    if (result.Status == "ok") result = HotLoadRoutine(args[0]);
                }
            }
            else if (cmd == "unload")
            {
                if (args.Length < 1) { result.Status = "error"; result.Message = "unload requires <name>"; }
                else yield return UnloadPatchRoutine(args[0], result);
            }
            else if (cmd == "unload_all")
            {
                yield return UnloadAllPatchesRoutine(result);
            }
            else if (cmd == "plugins" || cmd == "plugin_list")
            {
                result.Message = ListPlugins(args.Length > 0 ? string.Join(" ", args) : "");
            }
            else if (cmd == "plugin_disable")
            {
                string target = string.Join(" ", args);
                result.Message = SetPluginEnabled(target, false);
                if (result.Message.StartsWith("error:", StringComparison.OrdinalIgnoreCase)) result.Status = "error";
            }
            else if (cmd == "plugin_enable")
            {
                string target = string.Join(" ", args);
                result.Message = SetPluginEnabled(target, true);
                if (result.Message.StartsWith("error:", StringComparison.OrdinalIgnoreCase)) result.Status = "error";
            }
            else if (cmd == "plugin_toggle")
            {
                string target = string.Join(" ", args);
                result.Message = TogglePlugin(target);
                if (result.Message.StartsWith("error:", StringComparison.OrdinalIgnoreCase)) result.Status = "error";
            }
            else if (cmd == "quit")
            {
                result.Message = "quitting";
                WriteResult(id, result);
                yield return new WaitForSecondsRealtime(0.2f);
                var manager = Singleton<Manager.Scene>.Instance;
                if (manager != null) manager.GameEnd(false);
                else Application.Quit();
                _busy = false;
                yield break;
            }
            else
            {
                result.Status = "error";
                result.Message = "unknown command: " + cmd;
            }

            WriteResult(id, result);
            _busy = false;
        }

        private void WriteResult(string id, CmdResult result)
        {
            string status = result != null ? result.Status : "error";
            string msg = result != null ? (result.Message ?? "") : "";
            msg = msg.Replace("\r", " ").Replace("\n", " ");
            string text = "id=" + id + "\nstatus=" + status + "\nmessage=" + msg + "\n";
            try
            {
                string tmp = ResultPath + ".tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                if (File.Exists(ResultPath)) File.Delete(ResultPath);
                File.Move(tmp, ResultPath);
            }
            catch (Exception e)
            {
                Logger.LogError("[Harness] write result failed: " + e.Message);
            }
            Logger.LogInfo("[Harness] result id=" + id + " status=" + status + " " + msg);
        }

        // ---------------- Runtime plugin enable/disable (best effort) ----------------

        private static string PluginAssemblyKey(Assembly asm)
        {
            return asm != null ? asm.FullName : "";
        }

        private List<PluginInfo> ResolvePluginInfos(string target)
        {
            var list = new List<PluginInfo>();
            if (string.IsNullOrEmpty(target)) return list;
            string t = target.Trim();
            var all = Chainloader.PluginInfos.Values.ToList();
            // exact GUID
            foreach (var pi in all)
                if (pi.Metadata != null && string.Equals(pi.Metadata.GUID, t, StringComparison.OrdinalIgnoreCase)) list.Add(pi);
            if (list.Count > 0) return list;
            // exact assembly name / dll name
            foreach (var pi in all)
            {
                var asm = pi.Instance != null ? pi.Instance.GetType().Assembly : null;
                string asmName = asm != null ? asm.GetName().Name : null;
                string dllName = !string.IsNullOrEmpty(pi.Location) ? Path.GetFileNameWithoutExtension(pi.Location) : null;
                if (string.Equals(asmName, t, StringComparison.OrdinalIgnoreCase) || string.Equals(dllName, t, StringComparison.OrdinalIgnoreCase))
                    list.Add(pi);
            }
            if (list.Count > 0) return list;
            // exact display name
            foreach (var pi in all)
                if (pi.Metadata != null && string.Equals(pi.Metadata.Name, t, StringComparison.OrdinalIgnoreCase)) list.Add(pi);
            if (list.Count > 0) return list;
            // contains match on GUID / name / assembly / dll
            foreach (var pi in all)
            {
                var asm = pi.Instance != null ? pi.Instance.GetType().Assembly : null;
                string asmName = asm != null ? asm.GetName().Name : "";
                string dllName = !string.IsNullOrEmpty(pi.Location) ? Path.GetFileNameWithoutExtension(pi.Location) : "";
                string guid = pi.Metadata != null ? pi.Metadata.GUID : "";
                string name = pi.Metadata != null ? pi.Metadata.Name : "";
                if ((guid.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (name.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (asmName.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (dllName.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0))
                    list.Add(pi);
            }
            return list;
        }

        private string ListPlugins(string filter)
        {
            var all = Chainloader.PluginInfos.Values.OrderBy(p => p.Metadata != null ? p.Metadata.GUID : "", StringComparer.OrdinalIgnoreCase).ToList();
            var parts = new List<string>();
            int shown = 0;
            foreach (var pi in all)
            {
                if (pi == null || pi.Metadata == null) continue;
                var inst = pi.Instance;
                var asm = inst != null ? inst.GetType().Assembly : null;
                string key = PluginAssemblyKey(asm);
                DisabledPluginState st = null;
                bool off = key.Length > 0 && _disabledPlugins.TryGetValue(key, out st);
                string asmName = asm != null ? asm.GetName().Name : "?";
                string line = pi.Metadata.GUID + " | " + pi.Metadata.Name + " | " + asmName;
                if (!string.IsNullOrEmpty(filter))
                {
                    if (line.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                }
                string status = off ? ("[off comp=" + st.DisabledComponents.Count + " patch=" + st.RemovedPatches.Count + "]") : "[on]";
                parts.Add(status + " " + line);
                shown++;
            }
            return "plugins(" + shown + "/" + all.Count + "): " + string.Join("; ", parts.ToArray());
        }

        private string DescribeAssemblyPlugins(Assembly asm, out string firstGuid, out string firstKey)
        {
            var names = new List<string>();
            string guid = null;
            foreach (var pi in Chainloader.PluginInfos.Values)
            {
                if (pi == null || pi.Metadata == null || pi.Instance == null) continue;
                if (pi.Instance.GetType().Assembly != asm) continue;
                if (guid == null) guid = pi.Metadata.GUID;
                names.Add(pi.Metadata.GUID + "(" + pi.Metadata.Name + ")");
            }
            firstGuid = guid ?? "";
            firstKey = "";
            return string.Join(", ", names.ToArray());
        }

        private static bool IsHarmonyPatchOfAssembly(Patch p, Assembly asm)
        {
            try
            {
                if (p == null) return false;
                MethodInfo pm = p.PatchMethod;
                return pm != null && pm.DeclaringType != null && pm.DeclaringType.Assembly == asm;
            }
            catch { return false; }
        }

        private static void CollectAssemblyPatches(Assembly asm, List<SavedHarmonyPatch> outList)
        {
            List<MethodBase> originals;
            try { originals = Harmony.GetAllPatchedMethods().ToList(); }
            catch { return; }
            foreach (var original in originals)
            {
                Patches info;
                try { info = Harmony.GetPatchInfo(original); }
                catch { continue; }
                if (info == null) continue;
                AddPatchList(original, HarmonyPatchType.Prefix, info.Prefixes, asm, outList);
                AddPatchList(original, HarmonyPatchType.Postfix, info.Postfixes, asm, outList);
                AddPatchList(original, HarmonyPatchType.Transpiler, info.Transpilers, asm, outList);
                AddPatchList(original, HarmonyPatchType.Finalizer, info.Finalizers, asm, outList);
                try { AddPatchList(original, HarmonyPatchType.ILManipulator, info.ILManipulators, asm, outList); } catch { }
            }
        }

        private static void AddPatchList(MethodBase original, HarmonyPatchType type, IEnumerable<Patch> patches, Assembly asm, List<SavedHarmonyPatch> outList)
        {
            if (patches == null) return;
            foreach (var p in patches)
            {
                if (!IsHarmonyPatchOfAssembly(p, asm)) continue;
                outList.Add(new SavedHarmonyPatch { Original = original, Type = type, Patch = p });
            }
        }

        private static void DisableAssemblyComponents(DisabledPluginState st)
        {
            try
            {
                var objs = Resources.FindObjectsOfTypeAll(typeof(MonoBehaviour));
                if (objs == null) return;
                foreach (var o in objs)
                {
                    var mb = o as MonoBehaviour;
                    if (mb == null) continue;
                    if (mb.GetType().Assembly != st.Assembly) continue;
                    int id = mb.GetInstanceID();
                    if (st.DisabledComponents.ContainsKey(id)) continue;
                    if (!mb.enabled) continue;
                    mb.enabled = false;
                    st.DisabledComponents[id] = mb;
                    st.NewlyDisabledComponents++;
                }
                // Plugin components might be on inactive/undiscoverable objects; ensure plugin instances are covered.
                foreach (var pi in Chainloader.PluginInfos.Values)
                {
                    if (pi == null || pi.Instance == null) continue;
                    if (pi.Instance.GetType().Assembly != st.Assembly) continue;
                    var mb = pi.Instance;
                    int id = mb.GetInstanceID();
                    if (st.DisabledComponents.ContainsKey(id)) continue;
                    if (mb.enabled)
                    {
                        mb.enabled = false;
                        st.DisabledComponents[id] = mb;
                        st.NewlyDisabledComponents++;
                    }
                }
            }
            catch (Exception e)
            {
                Instance.Logger.LogWarning("[Harness] plugin component sweep failed: " + e.Message);
            }
        }

        private void ReapplyAssemblyPatches(DisabledPluginState st)
        {
            int restored = 0;
            foreach (var sp in st.RemovedPatches)
            {
                try
                {
                    if (sp.Original == null || sp.Patch == null || sp.Patch.PatchMethod == null) continue;
                    var hm = new HarmonyMethod(sp.Patch.PatchMethod)
                    {
                        priority = sp.Patch.priority,
                        before = sp.Patch.before,
                        after = sp.Patch.after,
                        debug = sp.Patch.debug,
                        wrapTryCatch = sp.Patch.wrapTryCatch,
                        debugEmitPath = sp.Patch.debugEmitPath
                    };
                    var owner = string.IsNullOrEmpty(sp.Patch.owner) ? "org.kkmodkit.testharness.plugintoggle" : sp.Patch.owner;
                    if (_toggleHarmony == null) _toggleHarmony = new Harmony("org.kkmodkit.testharness.plugintoggle");
                    switch (sp.Type)
                    {
                        case HarmonyPatchType.Prefix: _toggleHarmony.Patch(sp.Original, prefix: hm); break;
                        case HarmonyPatchType.Postfix: _toggleHarmony.Patch(sp.Original, postfix: hm); break;
                        case HarmonyPatchType.Transpiler: _toggleHarmony.Patch(sp.Original, transpiler: hm); break;
                        case HarmonyPatchType.Finalizer: _toggleHarmony.Patch(sp.Original, finalizer: hm); break;
                        case HarmonyPatchType.ILManipulator: _toggleHarmony.Patch(sp.Original, ilmanipulator: hm); break;
                    }
                    restored++;
                }
                catch (Exception e)
                {
                    Logger.LogWarning("[Harness] restore patch failed for " + (sp.Patch != null && sp.Patch.PatchMethod != null ? sp.Patch.PatchMethod.Name : "?") + ": " + e.Message);
                }
            }
            Logger.LogInfo("[Harness] restored " + restored + "/" + st.RemovedPatches.Count + " Harmony patches for " + st.AssemblyName);
        }

        private string SetPluginEnabled(string target, bool enable)
        {
            if (string.IsNullOrEmpty(target)) return "error: usage: " + (enable ? "plugin_enable" : "plugin_disable") + " <guid|name|assembly>";
            var matches = ResolvePluginInfos(target);
            if (matches.Count == 0) return "error: plugin not found: " + target;
            if (matches.Count > 1)
            {
                // If all matches share the same assembly, proceed with that assembly; otherwise report ambiguity.
                var asms = matches.Where(pi => pi.Instance != null).Select(pi => pi.Instance.GetType().Assembly).Distinct().ToList();
                if (asms.Count != 1)
                {
                    return "error: ambiguous plugin target '" + target + "': " + string.Join(", ", matches.Select(pi => pi.Metadata.GUID).Take(8).ToArray()) + (matches.Count > 8 ? " ..." : "");
                }
            }
            var first = matches.FirstOrDefault(pi => pi.Instance != null) ?? matches[0];
            if (first.Instance == null) return "error: plugin has no instance: " + target;
            var asm = first.Instance.GetType().Assembly;
            if (asm == typeof(Plugin).Assembly)
                return "error: cannot enable/disable TestHarness itself";
            string key = PluginAssemblyKey(asm);
            string asmName = asm.GetName().Name;
            DisabledPluginState state;
            bool currentlyDisabled = _disabledPlugins.TryGetValue(key, out state);

            if (!enable)
            {
                if (currentlyDisabled) return "already disabled: assembly=" + asmName + " plugins=[" + string.Join(", ", state.PluginGuis.ToArray()) + "]";
                state = new DisabledPluginState { Assembly = asm, AssemblyName = asmName };
                foreach (var pi in Chainloader.PluginInfos.Values)
                {
                    if (pi == null || pi.Metadata == null || pi.Instance == null) continue;
                    if (pi.Instance.GetType().Assembly != asm) continue;
                    state.PluginGuis.Add(pi.Metadata.GUID);
                    state.PluginNames.Add(pi.Metadata.Name);
                }
                // Unpatch Harmony patches owned by this assembly
                CollectAssemblyPatches(asm, state.RemovedPatches);
                if (_toggleHarmony == null) _toggleHarmony = new Harmony("org.kkmodkit.testharness.plugintoggle");
                int unpatched = 0;
                foreach (var sp in state.RemovedPatches)
                {
                    try { _toggleHarmony.Unpatch(sp.Original, sp.Patch.PatchMethod); unpatched++; }
                    catch (Exception e) { Logger.LogWarning("[Harness] unpatch failed for " + sp.Patch.PatchMethod.Name + ": " + e.Message); }
                }
                // Disable MonoBehaviour components
                DisableAssemblyComponents(state);
                _disabledPlugins[key] = state;
                string msg = "disabled assembly=" + asmName + " components=" + state.DisabledComponents.Count +
                    " harmonyPatches=" + unpatched + "/" + state.RemovedPatches.Count + " plugins=[" + string.Join(", ", state.PluginGuis.ToArray()) + "]";
                Logger.LogInfo("[Harness] " + msg);
                return msg;
            }
            else
            {
                if (!currentlyDisabled) return "already enabled: assembly=" + asmName;
                // Reapply saved Harmony patches
                ReapplyAssemblyPatches(state);
                // Re-enable components we disabled
                int enabledCount = 0;
                foreach (var kv in state.DisabledComponents)
                {
                    var mb = kv.Value;
                    if (mb == null) continue;
                    mb.enabled = true;
                    enabledCount++;
                }
                // Also ensure plugin instances are enabled (they are in DisabledComponents, but guard)
                foreach (var pi in Chainloader.PluginInfos.Values)
                {
                    if (pi == null || pi.Instance == null) continue;
                    if (pi.Instance.GetType().Assembly != asm) continue;
                    if (!pi.Instance.enabled) { pi.Instance.enabled = true; enabledCount++; }
                }
                _disabledPlugins.Remove(key);
                string msg = "enabled assembly=" + asmName + " components=" + enabledCount + " harmonyPatches=" + state.RemovedPatches.Count + " plugins=[" + string.Join(", ", state.PluginGuis.ToArray()) + "]";
                Logger.LogInfo("[Harness] " + msg);
                return msg;
            }
        }

        private string TogglePlugin(string target)
        {
            if (string.IsNullOrEmpty(target)) return "error: usage: plugin_toggle <guid|name|assembly>";
            var matches = ResolvePluginInfos(target);
            if (matches.Count == 0) return "error: plugin not found: " + target;
            var first = matches.FirstOrDefault(pi => pi.Instance != null) ?? matches[0];
            if (first.Instance == null) return "error: plugin has no instance: " + target;
            var asm = first.Instance.GetType().Assembly;
            if (asm == typeof(Plugin).Assembly) return "error: cannot enable/disable TestHarness itself";
            string key = PluginAssemblyKey(asm);
            bool disabled = _disabledPlugins.ContainsKey(key);
            return SetPluginEnabled(target, disabled);
        }

        private string DescribeState()
        {
            var scene = Singleton<Manager.Scene>.Instance;
            string sceneName = scene != null && scene.NowSceneNames != null && scene.NowSceneNames.Count > 0 ? scene.NowSceneNames[0] : "?";
            bool loading = scene == null || scene.IsNowLoading;
            var proc = UnityEngine.Object.FindObjectOfType<HSceneProc>();
            int compCount = 0;
            foreach (var h in _hosts) if (h != null) compCount += h.GetComponentsInChildren<MonoBehaviour>(true).Length;
            string hState = proc == null ? "none" :
                (proc.flags == null ? "noflags" : ("state=" + proc.flags.nowAnimStateName + " mode=" + proc.flags.mode + " end=" + proc.isEnd));
            string makerState = "";
            if (CustomBase.IsInstance())
            {
                CustomBase cb = Singleton<CustomBase>.Instance;
                if (cb != null && cb.chaCtrl != null)
                    makerState = " maker=" + (cb.modeSex == 0 ? "male" : "female") + (cb.modeNew ? ":new" : ":edit") + " chara=" + cb.chaCtrl.name;
            }
            string pluginsState = "";
            if (_disabledPlugins.Count > 0)
                pluginsState = " pluginsOff=" + string.Join(",", _disabledPlugins.Values.Select(x => x.AssemblyName).ToArray());
            return "scene=" + sceneName + " loading=" + loading + " h=" + hState + " patches=" + _patches.Count + " hostComps=" + compCount + makerState + pluginsState
                + " screen=" + Screen.width + "x" + Screen.height + " fullscreen=" + Screen.fullScreen;
        }

        private IEnumerator WaitTitleRoutine(float timeout, CmdResult result)
        {
            float start = Time.realtimeSinceStartup;
            bool ok = false;
            while (Time.realtimeSinceStartup - start < timeout)
            {
                if (IsTitleReady()) { ok = true; break; }
                yield return null;
            }
            result.Status = ok ? "ok" : "error";
            result.Message = ok ? "title ready" : "wait_title timeout (" + DescribeState() + ")";
        }

        private static bool IsTitleReady()
        {
            var scene = Singleton<Manager.Scene>.Instance;
            if (scene == null || scene.commonSpace == null) return false;
            if (scene.IsNowLoading) return false;
            return scene.NowSceneNames != null && scene.NowSceneNames.Count > 0 && scene.NowSceneNames[0] == "Title";
        }

        private IEnumerator EnterHRoutine(string femaleRel, string maleRel, CmdResult result)
        {
            if (UnityEngine.Object.FindObjectOfType<HSceneProc>() != null)
            {
                result.Status = "error";
                result.Message = "already in H scene (use reenter_h)";
                yield break;
            }

            float waitStart = Time.realtimeSinceStartup;
            while (!IsTitleReady() && Time.realtimeSinceStartup - waitStart < 60f) yield return null;
            if (!IsTitleReady())
            {
                result.Status = "error";
                result.Message = "title not ready: " + DescribeState();
                yield break;
            }

            try { Singleton<Game>.Instance.glSaveData.tutorialHash.Add(2); } catch { }
            string femalePath = Path.IsPathRooted(femaleRel) ? femaleRel : Path.Combine(Paths.GameRootPath, femaleRel);
            string malePath = Path.IsPathRooted(maleRel) ? maleRel : Path.Combine(Paths.GameRootPath, maleRel);
            var femaleFile = new ChaFileControl();
            bool okF = femaleFile.LoadCharaFile(femalePath, byte.MaxValue, true, true);
            var maleFile = new ChaFileControl();
            bool okM = maleFile.LoadCharaFile(malePath, byte.MaxValue, true, true);
            if (!okF || !okM)
            {
                result.Status = "error";
                result.Message = "card load failed female=" + okF + " male=" + okM + " femalePath=" + femalePath + " malePath=" + malePath;
                yield break;
            }

            var data = new OpenHData.Data
            {
                isFreeH = true,
                lstFemale = new List<SaveData.Heroine> { new SaveData.Heroine(femaleFile, false) },
                player = new SaveData.Player(maleFile, false),
                peepCategory = new List<int> { 0 },
                mapNoFreeH = 0,
                timezoneFreeH = 0,
                statusFreeH = 0,
                stageFreeH1 = 0,
                stageFreeH2 = 0,
                isFound = false,
                lstFemaleCoordinateType = new List<int> { 0 },
                maleCoordinateType = 0,
                position = Vector3.zero,
                rotation = Quaternion.identity
            };

            var scene = Singleton<Manager.Scene>.Instance;
            var cs = scene.commonSpace;
            if (cs == null)
            {
                result.Status = "error";
                result.Message = "commonSpace is null";
                yield break;
            }
            try
            {
                var back = cs.GetComponent<FreeH.FreeHBackData>();
                if (back != null) UnityEngine.Object.Destroy(back);
            }
            catch { }
            var open = cs.GetComponent<OpenHData>();
            if (open == null) open = cs.AddComponent<OpenHData>();
            open.data = data;
            open.isLoad = true;
            open.isAsync = false;
            open.isFade = false;
            open.fadeType = Manager.Scene.Data.FadeType.In;

            float t0 = Time.realtimeSinceStartup;
            HSceneProc proc = null;
            while (Time.realtimeSinceStartup - t0 < 120f)
            {
                proc = UnityEngine.Object.FindObjectOfType<HSceneProc>();
                if (proc != null && proc.enabled && proc.flags != null) break;
                yield return null;
            }
            if (proc == null || proc.flags == null)
            {
                result.Status = "error";
                result.Message = "enter_h timeout: " + DescribeState();
                yield break;
            }

            // Wait for the female ChaControl and animation state to become available
            // instead of a fixed 2s sleep (cuts ~1.7s from every enter_h).
            ChaControl female = null;
            float readyDeadline = Time.realtimeSinceStartup + 6f;
            while (Time.realtimeSinceStartup < readyDeadline)
            {
                proc = UnityEngine.Object.FindObjectOfType<HSceneProc>();
                if (proc == null || proc.flags == null)
                {
                    yield return null;
                    continue;
                }
                try
                {
                    var list = GetPrivateField(proc, "lstFemale") as List<ChaControl>;
                    female = list != null && list.Count > 0 ? list[0] : null;
                }
                catch { female = null; }
                if (female != null && !string.IsNullOrEmpty(proc.flags.nowAnimStateName))
                    break;
                yield return null;
            }
            if (female == null)
            {
                result.Status = "error";
                result.Message = "H scene ready but female ChaControl not found: " + DescribeState();
                yield break;
            }
            // Brief settle for scene UI/animation setup.
            yield return new WaitForSeconds(0.25f);

            proc = UnityEngine.Object.FindObjectOfType<HSceneProc>();
            if (proc == null || proc.flags == null)
            {
                result.Status = "error";
                result.Message = "H scene ended while settling: " + DescribeState();
                yield break;
            }
            try
            {
                var list = GetPrivateField(proc, "lstFemale") as List<ChaControl>;
                female = list != null && list.Count > 0 ? list[0] : female;
            }
            catch { }
            result.Message = "H ready female=" + female.name + " state=" + proc.flags.nowAnimStateName + " mode=" + proc.flags.mode;
        }

        private static bool TryParseMakerSex(string arg, out int modeSex)
        {
            string a = (arg ?? "").Trim().ToLowerInvariant();
            if (a.Length == 0 || a == "female" || a == "f" || a == "1")
            {
                modeSex = 1;
                return true;
            }
            if (a == "male" || a == "m" || a == "0")
            {
                modeSex = 0;
                return true;
            }
            modeSex = 1;
            return false;
        }

        private static bool IsUnitySceneLoadingDone()
        {
            var scene = Singleton<Manager.Scene>.Instance;
            return scene != null && !scene.IsNowLoading && scene.NowSceneNames != null && scene.NowSceneNames.Contains("CustomScene");
        }

        private static bool IsMakerApiFullyLoaded()
        {
            try
            {
                var t = AccessTools.TypeByName("KKAPI.Maker.MakerAPI");
                if (t == null) return true; // no KKAPI (e.g. Clean sandbox)
                var p = t.GetProperty("InsideAndLoaded", BindingFlags.Public | BindingFlags.Static);
                if (p == null) return true;
                return (bool)p.GetValue(null, null);
            }
            catch { return true; }
        }

        private static string NormalizeMakerPoseArg(string arg)
        {
            string a = (arg ?? "").Trim().ToLowerInvariant();
            if (a.Length == 0 || a == "tpose" || a == "t" || a == "initial" || a == "default") return "tpose";
            if (a == "normal" || a == "keep" || a == "none" || a == "off") return "normal";
            return null;
        }

        private static bool ApplyMakerTPose(CustomBase cb, ChaControl cha, out string info)
        {
            info = "";
            if (cb == null || cb.lstPose == null || cha == null)
            {
                info = "lstPose/cha missing";
                return false;
            }
            int idx = -1;
            for (int i = 0; i < cb.lstPose.Count; i++)
            {
                var row = cb.lstPose[i];
                if (row == null || row.list == null || row.list.Count <= 4) continue;
                if (row.list[2] == "tpose" || row.list[4] == "tpose" || row.list[3] == "初期ポーズ")
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0)
            {
                info = "tpose entry not found";
                return false;
            }
            var row2 = cb.lstPose[idx];
            var draw = UnityEngine.Object.FindObjectOfType<ChaCustom.CvsDrawCtrl>();
            if (draw != null)
            {
                draw.ChangeAnimationForce(idx, -1f);
                try { if (draw.ddPose != null && draw.ddPose.options != null && draw.ddPose.options.Count > idx) draw.ddPose.value = idx; } catch { }
            }
            else
            {
                cb.animeAssetBundleName = row2.list[1];
                cb.animeAssetName = row2.list[2];
                cb.LoadAnimation(row2.list[1], row2.list[2]);
                cb.PlayAnimation(row2.list[4], -1f);
            }
            // 冻结 Animator，使角色保持静态 T-Pose（Animate Pose 开关仍可手动恢复 speed=1）
            if (cha.animBody != null)
                cha.animBody.speed = 0f;
            info = "tpose idx=" + idx + " asset=" + row2.list[2] + " state=" + row2.list[4];
            return true;
        }

        private IEnumerator EnterMakerRoutine(string sexArg, string poseArg, CmdResult result)
        {
            int modeSex;
            if (!TryParseMakerSex(sexArg, out modeSex))
            {
                result.Status = "error";
                result.Message = "enter_maker sex must be female or male";
                yield break;
            }
            string poseMode = NormalizeMakerPoseArg(poseArg);
            if (poseMode == null)
            {
                result.Status = "error";
                result.Message = "enter_maker pose must be tpose or normal";
                yield break;
            }
            if (UnityEngine.Object.FindObjectOfType<HSceneProc>() != null)
            {
                result.Status = "error";
                result.Message = "currently in H scene (exit_h first)";
                yield break;
            }
            if (UnityEngine.Object.FindObjectOfType<CustomScene>() != null)
            {
                result.Status = "error";
                result.Message = "already in maker (use exit_maker)";
                yield break;
            }

            float waitStart = Time.realtimeSinceStartup;
            while (!IsTitleReady() && Time.realtimeSinceStartup - waitStart < 60f) yield return null;
            if (!IsTitleReady())
            {
                result.Status = "error";
                result.Message = "title not ready: " + DescribeState();
                yield break;
            }

            SuppressMakerTPose = poseMode == "normal";
            _makerTPosePending = false;

            // Same scene loading flow as TitleScene.OnCustomMale / OnCustomFemale.
            var data = new Manager.Scene.Data
            {
                levelName = "CustomScene",
                isAdd = false,
                isAsync = true,
                isFade = true
            };
            data.onLoad = delegate
            {
                CustomScene root = Manager.Scene.GetRootComponent<CustomScene>("CustomScene");
                if (root != null)
                {
                    root.modeNew = true;
                    root.modeSex = (byte)modeSex;
                    root.chaFileCtrl = null;
                }
            };
            Singleton<Manager.Scene>.Instance.LoadReserve(data, isLoadingImageDraw: true);

            float t0 = Time.realtimeSinceStartup;
            CustomBase cb = null;
            ChaControl cha = null;
            while (Time.realtimeSinceStartup - t0 < 120f)
            {
                if (IsUnitySceneLoadingDone())
                {
                    CustomScene root = UnityEngine.Object.FindObjectOfType<CustomScene>();
                    if (root != null && CustomBase.IsInstance())
                    {
                        cb = Singleton<CustomBase>.Instance;
                        if (cb != null && cb.customCtrl != null && cb.chaCtrl != null && !cb.updateCustomUI && IsMakerApiFullyLoaded())
                        {
                            cha = cb.chaCtrl;
                            break;
                        }
                    }
                }
                yield return null;
            }
            if (cha == null || cb == null)
            {
                SuppressMakerTPose = false;
                result.Status = "error";
                result.Message = "maker timeout: " + DescribeState();
                yield break;
            }
            yield return new WaitForSeconds(0.25f);

            cb = CustomBase.IsInstance() ? Singleton<CustomBase>.Instance : null;
            cha = cb != null ? cb.chaCtrl : null;
            if (cb == null || cha == null)
            {
                result.Status = "error";
                result.Message = "maker ended while settling: " + DescribeState();
                yield break;
            }
            SuppressMakerTPose = false;
            string poseInfo = "pose=normal";
            if (poseMode == "tpose")
            {
                string info;
                if (ApplyMakerTPose(cb, cha, out info))
                {
                    poseInfo = info;
                    // 等待 T-Pose 动画切换/物理重置生效后再返回
                    yield return null;
                    yield return new WaitForEndOfFrame();
                }
                else
                {
                    result.Status = "error";
                    poseInfo = "tpose unavailable (Maker is open): " + info;
                }
            }
            result.Message = "Maker ready sex=" + (cb.modeSex == 0 ? "male" : "female") +
                " new=" + cb.modeNew + " chaCtrl=" + cha.name + " " + poseInfo + " | " + DescribeState();
        }

        private IEnumerator ExitMakerRoutine(CmdResult result)
        {
            CustomScene root = UnityEngine.Object.FindObjectOfType<CustomScene>();
            if (root == null)
            {
                float w = Time.realtimeSinceStartup;
                while (!IsTitleReady() && Time.realtimeSinceStartup - w < 15f) yield return null;
                result.Status = IsTitleReady() ? "ok" : "error";
                result.Message = IsTitleReady() ? "not in maker (already at title)" : "not in maker and title not ready: " + DescribeState();
                yield break;
            }

            CmdResult unloadResult = new CmdResult();
            yield return UnloadAllPatchesRoutine(unloadResult);

            // Same return-to-title flow used by the game menus, skipping the confirmation dialog.
            StartCoroutine(Illusion.Game.Utils.Scene.ReturnTitle(true));

            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 45f)
            {
                if (UnityEngine.Object.FindObjectOfType<CustomScene>() == null && IsTitleReady()) break;
                yield return null;
            }
            root = UnityEngine.Object.FindObjectOfType<CustomScene>();
            if (root != null || !IsTitleReady())
            {
                result.Status = "error";
                result.Message = "exit_maker timeout: " + DescribeState();
                yield break;
            }
            yield return new WaitForSeconds(0.3f);
            result.Message = "Maker exited, title ready";
        }

        private IEnumerator ExitHRoutine(bool forReenter, CmdResult result)
        {
            var proc = UnityEngine.Object.FindObjectOfType<HSceneProc>();
            if (proc == null)
            {
                float w = Time.realtimeSinceStartup;
                while (!IsTitleReady() && Time.realtimeSinceStartup - w < 15f) yield return null;
                result.Status = IsTitleReady() ? "ok" : "error";
                result.Message = IsTitleReady() ? "not in H (already at title)" : "not in H and title not ready: " + DescribeState();
                yield break;
            }

            CmdResult unloadResult = new CmdResult();
            yield return UnloadAllPatchesRoutine(unloadResult);

            bool triggered = false;
            try
            {
                if (proc.flags != null)
                {
                    proc.flags.numEnd = 0;
                    proc.flags.isHSceneEnd = true;
                    triggered = true;
                }
            }
            catch (Exception e)
            {
                Logger.LogWarning("[Harness] exit_h set flag error: " + e.Message);
            }
            if (!triggered)
            {
                result.Status = "error";
                result.Message = "failed to trigger H end (flags missing)";
                yield break;
            }

            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 45f)
            {
                proc = UnityEngine.Object.FindObjectOfType<HSceneProc>();
                if (proc == null && IsTitleReady()) break;
                yield return null;
            }
            proc = UnityEngine.Object.FindObjectOfType<HSceneProc>();
            if (proc != null || !IsTitleReady())
            {
                result.Status = "error";
                result.Message = "exit_h timeout: " + DescribeState();
                yield break;
            }
            yield return new WaitForSeconds(forReenter ? 0.3f : 0.5f);
            result.Message = "H exited, title ready";
        }

        // ---------------- Hot patch loader ----------------

        private CmdResult HotLoadRoutine(string name)
        {
            var result = new CmdResult();
            if (string.IsNullOrEmpty(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name == "." || name == "..")
            {
                result.Status = "error";
                result.Message = "invalid hotpatch name: " + name;
                return result;
            }

            string path = Path.Combine(HotPatchDir, name + ".dll");
            if (!File.Exists(path))
            {
                result.Status = "error";
                result.Message = "hotpatch dll not found: " + path;
                return result;
            }

            try
            {
                long gen = ++_patchGeneration;
                byte[] bytes = File.ReadAllBytes(path);
                // Mono 对同名程序集可能复用已加载的旧程序集；改写本次加载的程序集名称，
                // 使每次 hotload/hotreload 都成为独立程序集（旧版本仍留在内存中但已被卸载补丁/组件）。
                string uniqueAsmName = System.IO.Path.GetFileNameWithoutExtension(path) + "__gen" + gen;
                try { bytes = RewriteAssemblyName(bytes, uniqueAsmName); }
                catch (Exception ce)
                {
                    Logger.LogWarning("[Harness] rewrite assembly name failed, load original bytes: " + ce.Message);
                }
                Assembly asm = Assembly.Load(bytes);
                Type entryType;
                MethodInfo startMethod = FindEntry(asm, out entryType);
                if (startMethod == null)
                {
                    result.Status = "error";
                    result.Message = "no hotpatch entry in " + path + " (expected KKModKit.HotPatch.Entry.Start(Harmony, GameObject) or any type with public static Start(Harmony, GameObject))";
                    return result;
                }

                string harmonyId = "kkdev.hotpatch." + name + "." + gen;
                var harmony = new Harmony(harmonyId);
                var patch = new LoadedPatch
                {
                    Name = name,
                    Path = path,
                    Assembly = asm,
                    Harmony = harmony,
                    EntryType = entryType,
                    StopMethod = FindOptionalStop(entryType),
                    Generation = gen
                };

                try
                {
                    startMethod.Invoke(null, new object[] { harmony, _host });
                }
                catch (Exception e)
                {
                    Exception inner = (e is TargetInvocationException && e.InnerException != null) ? e.InnerException : e;
                    try { harmony.UnpatchSelf(); } catch { }
                    result.Status = "error";
                    result.Message = "hotpatch Start failed: " + inner.GetType().Name + ": " + inner.Message;
                    Logger.LogError("[Harness] hotpatch Start failed: " + inner);
                    return result;
                }

                _patches[name] = patch;
                result.Message = "loaded " + name + " gen=" + gen + " asm=" + asm.GetName().Name + " entry=" + entryType.FullName;
            }
            catch (Exception e)
            {
                result.Status = "error";
                result.Message = "hotload failed: " + e.GetType().Name + ": " + e.Message;
                Logger.LogError("[Harness] hotload failed: " + e);
            }
            return result;
        }

        private static byte[] RewriteAssemblyName(byte[] source, string newName)
        {
            using (var input = new MemoryStream(source))
            using (var output = new MemoryStream())
            {
                var def = AssemblyDefinition.ReadAssembly(input, new ReaderParameters { ReadingMode = ReadingMode.Immediate });
                def.Name.Name = newName;
                if (def.MainModule != null) def.MainModule.Name = newName + ".dll";
                def.Write(output);
                return output.ToArray();
            }
        }

        private static MethodInfo FindEntry(Assembly asm, out Type entryType)
        {
            entryType = null;
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }

            Type preferred = types.FirstOrDefault(t => t.FullName == "KKModKit.HotPatch.Entry");
            MethodInfo m = preferred != null ? FindStartMethod(preferred) : null;
            if (m != null) { entryType = preferred; return m; }
            foreach (var t in types)
            {
                m = FindStartMethod(t);
                if (m != null) { entryType = t; return m; }
            }
            return null;
        }

        private static MethodInfo FindStartMethod(Type type)
        {
            if (type == null) return null;
            var method = type.GetMethod("Start", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy, null,
                new[] { typeof(Harmony), typeof(GameObject) }, null);
            return method;
        }

        private static MethodInfo FindOptionalStop(Type type)
        {
            if (type == null) return null;
            return type.GetMethod("Stop", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy, null, Type.EmptyTypes, null);
        }

        private IEnumerator UnloadPatchRoutine(string name, CmdResult result)
        {
            if (string.IsNullOrEmpty(name)) { result.Message = "nothing to unload"; yield break; }
            LoadedPatch patch;
            if (!_patches.TryGetValue(name, out patch) || patch == null)
            {
                result.Message = "not loaded: " + name;
                yield break;
            }
            _patches.Remove(name);
            DestroyPatch(patch);
            yield return null;
            result.Message = "unloaded " + name;
        }

        private IEnumerator UnloadAllPatchesRoutine(CmdResult result)
        {
            if (_patches.Count == 0) { result.Message = "no hotpatches loaded"; yield break; }
            var list = _patches.Values.ToList();
            _patches.Clear();
            foreach (var p in list) DestroyPatch(p);
            yield return null;
            result.Message = "unloaded " + list.Count + " hotpatch(es)";
        }

        private void DestroyPatch(LoadedPatch patch)
        {
            try
            {
                if (patch.StopMethod != null) patch.StopMethod.Invoke(null, null);
            }
            catch (Exception e)
            {
                Exception inner = (e is TargetInvocationException && e.InnerException != null) ? e.InnerException : e;
                Logger.LogWarning("[Harness] hotpatch Stop failed (" + patch.Name + "): " + inner.GetType().Name + ": " + inner.Message);
            }
            try { patch.Harmony.UnpatchSelf(); } catch { }

            try
            {
                var seen = new HashSet<int>();
                foreach (var h in _hosts)
                {
                    if (h == null) continue;
                    foreach (var mb in h.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (mb == null || mb.GetType().Assembly != patch.Assembly) continue;
                        if (seen.Add(mb.GetInstanceID())) UnityEngine.Object.Destroy(mb);
                    }
                }
                foreach (var mb in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
                {
                    if (mb == null || mb.GetType().Assembly != patch.Assembly) continue;
                    if (seen.Add(mb.GetInstanceID())) UnityEngine.Object.Destroy(mb);
                }
            }
            catch (Exception e)
            {
                Logger.LogWarning("[Harness] destroy hotpatch components failed: " + e.Message);
            }
        }

        private static object GetPrivateField(object obj, string name)
        {
            if (obj == null) return null;
            var t = obj.GetType();
            while (t != null)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(obj);
                t = t.BaseType;
            }
            return null;
        }

        private void OnDestroy()
        {
            foreach (var p in _patches.Values.ToList()) DestroyPatch(p);
            _patches.Clear();
            for (int i = 0; i < _hosts.Count; i++)
            {
                if (_hosts[i] != null) Destroy(_hosts[i]);
            }
            _hosts.Clear();
            _host = null;
            if (Instance == this) Instance = null;
        }
    }
}
