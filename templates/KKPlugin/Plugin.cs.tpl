using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace __NAMESPACE__
{
    [BepInPlugin(Guid, Name, Version)]
    // __KKAPI_DEPENDENCY__
    [BepInProcess("Koikatu.exe")]
    [BepInProcess("CharaStudio.exe")]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "__GUID__";
        public const string Name = "__NAME__";
        public const string Version = "1.0.0";

        internal static Plugin Instance { get; private set; }
        internal static ManualLogSource Log { get; private set; }

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            Log.LogInfo(Name + " v" + Version + " 已加载。");

            _harmony = new Harmony(Guid);

            // 示例：挂接 Harmony 补丁（按需修改/删除）
            // 目标方法可在 .reference\decompiled\Assembly-CSharp\ 里查找
            // var target = AccessTools.Method(typeof(SomeGameClass), "SomeMethod");
            // _harmony.Patch(target, postfix: new HarmonyMethod(typeof(Plugin), nameof(OnSomeMethodPostfix)));
        }

        // private static void OnSomeMethodPostfix()
        // {
        //     Log.LogInfo("补丁已触发");
        // }

        private void OnDestroy()
        {
            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }
            if (Instance == this) Instance = null;
        }
    }
}
