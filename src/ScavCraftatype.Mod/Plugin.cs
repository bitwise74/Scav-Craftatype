using BepInEx;
using BepInEx.Logging;
using CUCoreLib.Helpers;
using UnityEngine;

namespace ScavCraftatype
{
    [BepInPlugin(ModGuid, ModName, ModVersion)]
    [BepInDependency("net.cucorelib", BepInDependency.DependencyFlags.HardDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string ModGuid = "com.scavcraftatype.mod";
        public const string ModName = "Scav Craftatype";
        public const string ModVersion = "0.1.0";

        internal static new ManualLogSource Logger;
        internal static ScavCraftatypeUI UI;
        private ScavCraftatypeUI ui;

        private void Awake()
        {
            Logger = base.Logger;
            ui = new ScavCraftatypeUI(this);
            UI = ui;
            Logger.LogInfo("Scav Craftatype loaded. Press F6 in a run.");
        }

        private void Update()
        {
            if (!Input.GetKeyDown(KeyCode.F6)) return;
            Logger.LogInfo("F6 pressed.");
            if (CUCoreUI.IsTyping && !ui.IsOpen) return;
            ui.Toggle();
        }
    }
}
