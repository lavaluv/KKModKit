using System;
using System.Collections;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace KKModKit.HotPatch
{
    /// <summary>
    /// 热补丁入口（约定）：由 TestHarness 在运行中的沙盒里通过 Assembly.Load(byte[]) 加载。
    /// - Start(Harmony harmony, GameObject host)：安装补丁/添加组件；harmony 会在卸载时自动 UnpatchSelf
    /// - Stop()：可选，卸载前清理
    /// 需要协程/Update 时在 host 上 AddComponent 一个 MonoBehaviour（卸载时会被自动 Destroy）。
    /// </summary>
    public static class Entry
    {
        internal static Harmony PatchHarmony;
        internal static int Hits;

        internal static void Log(string msg)
        {
            try { File.AppendAllText(Path.Combine(Paths.GameRootPath, "__NAME__.log"), msg + "\n"); } catch { }
        }

        public static void Start(Harmony harmony, GameObject host)
        {
            PatchHarmony = harmony;
            Hits = 0;

            // 示例 Harmony 补丁：统计 HSceneProc.Update 调用次数（确认热补丁生效）
            var target = AccessTools.Method(typeof(HSceneProc), "Update");
            if (target != null)
            {
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(Entry).GetMethod(nameof(UpdatePostfix), BindingFlags.Static | BindingFlags.NonPublic)));
            }

            host.AddComponent<HotProbeBehaviour>();
            Log("START");
        }

        private static void UpdatePostfix()
        {
            Hits++;
        }

        public static void Stop()
        {
            Log("STOP hits=" + Hits);
        }
    }

    public class HotProbeBehaviour : MonoBehaviour
    {
        private IEnumerator Start()
        {
            Entry.Log("BEHAVIOUR START");
            while (true)
            {
                var proc = UnityEngine.Object.FindObjectOfType<HSceneProc>();
                if (proc != null && proc.flags != null)
                {
                    Entry.Log("IN_H state=" + proc.flags.nowAnimStateName + " mode=" + proc.flags.mode + " frame=" + Time.frameCount + " hits=" + Entry.Hits);
                    yield return new WaitForSeconds(0.5f);
                }
                else
                {
                    yield return new WaitForSeconds(0.2f);
                }
            }
        }

        private void OnDestroy()
        {
            Entry.Log("BEHAVIOUR DESTROYED");
        }
    }
}
