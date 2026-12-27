using System.Collections;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using KKModKit.DevTestPlugin.Patches;
using UnityEngine;

namespace KKModKit.DevTestPlugin
{
    /// <summary>
    /// 开发环境自检插件：验证 BepInEx 加载、配置项、Harmony 补丁、协程与游戏程序集引用是否都正常。
    /// 日志中出现 "SMOKE TEST OK" 即表示整条工具链可用（live.cmd 会自动检查）。
    /// </summary>
    [BepInPlugin(PluginInfo.GUID, PluginInfo.Name, PluginInfo.Version)]
    [BepInProcess("Koikatu.exe")]
    [BepInProcess("CharaStudio.exe")]
    public class DevTestPlugin : BaseUnityPlugin
    {
        internal static DevTestPlugin Instance { get; private set; }
        internal static ManualLogSource Log { get; private set; }

        private ConfigEntry<bool> _logEnvironment;
        private Harmony _harmony;

        private void Awake()
        {
            if (!System.IO.File.Exists(System.IO.Path.Combine(Paths.GameRootPath, ".kit-ready")) ||
                !System.IO.File.Exists(System.IO.Path.Combine(Paths.GameRootPath, ".kit-tools")))
            {
                enabled = false;
                return;
            }
            Instance = this;
            Log = Logger;

            _logEnvironment = Config.Bind(
                "General",
                "LogEnvironment",
                true,
                "插件启动时在日志中输出运行环境信息（Unity 版本、已加载插件数量）。");

            Log.LogInfo(PluginInfo.Name + " v" + PluginInfo.Version + " 正在初始化...");

            _harmony = new Harmony(PluginInfo.GUID);
            try
            {
                ConfigLoadPatch.Apply(_harmony);
            }
            catch (System.Exception e)
            {
                Log.LogError("Harmony 补丁应用失败: " + e);
            }

            if (_logEnvironment.Value)
            {
                Log.LogInfo("Unity = " + Application.unityVersion + ", Platform = " + Application.platform);
                Log.LogInfo("BepInEx 已加载插件数 = " + Chainloader.PluginInfos.Count);
            }

            StartCoroutine(SmokeTest());
        }

        private IEnumerator SmokeTest()
        {
            // 等待 Harmony 补丁（Manager.Config.Load）触发，最多等 20 秒
            float start = Time.realtimeSinceStartup;
            while (!ConfigLoadPatch.HasRun && Time.realtimeSinceStartup - start < 20f)
            {
                yield return null;
            }

            float waited = Time.realtimeSinceStartup - start;
            if (!ConfigLoadPatch.HasRun) { Log.LogError("SMOKE TEST FAILED: Config.Load timeout"); yield break; }
            Log.LogInfo(
                "SMOKE TEST OK | unity=" + Application.unityVersion
                + " | bepInExPlugins=" + Chainloader.PluginInfos.Count
                + " | harmonyPatch(Manager.Config.Load)=" + (ConfigLoadPatch.HasRun ? "已触发" : "未触发")
                + " | kkapi=" + GetLoadedPluginVersion("marco.kkapi")
                + " | extsave=" + GetLoadedPluginVersion("com.bepis.bepinex.extendedsave")
                + " | sideloader=" + GetLoadedPluginVersion("com.bepis.bepinex.sideloader")
                + " | waited=" + waited.ToString("0.0") + "s"
                + " | configEntry=" + _logEnvironment.Value);
        }

        /// <summary>查询某个 BepInEx 插件（KKAPI / ExtensibleSaveFormat / Sideloader 等）是否已加载及其版本。</summary>
        private static string GetLoadedPluginVersion(string guid)
        {
            BepInEx.PluginInfo info;
            if (!Chainloader.PluginInfos.TryGetValue(guid, out info) || info == null || info.Metadata == null)
            {
                return "未加载";
            }
            return info.Metadata.Version.ToString();
        }

        private void OnDestroy()
        {
            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }

            if (Instance == this)
            {
                Instance = null;
            }
        }
    }
}
