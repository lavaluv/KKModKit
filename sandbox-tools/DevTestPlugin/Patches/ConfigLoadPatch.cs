using System;
using HarmonyLib;

namespace KKModKit.DevTestPlugin.Patches
{
    /// <summary>
    /// Harmony 示例：在游戏启动时 Manager.Config.Load() 执行完后打一条日志。
    /// Manager.Config 是全局配置单例（见 .reference\decompiled\Assembly-CSharp\Manager\Config.cs）。
    /// </summary>
    internal static class ConfigLoadPatch
    {
        internal static bool HasRun { get; private set; }

        internal static void Apply(Harmony harmony)
        {
            // 注意：游戏程序集里有一个全局命名空间 Config，会遮蔽 Manager.Config，所以写全名
            var target = AccessTools.Method(typeof(global::Manager.Config), "Load");
            if (target == null)
            {
                throw new MissingMethodException("Manager.Config", "Load");
            }

            harmony.Patch(target, postfix: new HarmonyMethod(typeof(ConfigLoadPatch), "Postfix"));
            DevTestPlugin.Log.LogInfo("Harmony 补丁已挂接: Manager.Config.Load (postfix)");
        }

        private static void Postfix()
        {
            HasRun = true;
            DevTestPlugin.Log.LogInfo("Harmony 补丁触发: Manager.Config.Load 已执行完毕。");
        }
    }
}
