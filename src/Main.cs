using System;
using HarmonyLib;
using UnityModManagerNet;

namespace NowOverlayer
{
    [EnableReloading] // UMM may load a new dll while the game runs (HotSwap)
    public static class Main
    {
        public static UnityModManager.ModEntry Mod;
        public static Settings Settings;
        private static Harmony _harmony;

        public static bool Load(UnityModManager.ModEntry mod)
        {
            Mod = mod;
            Settings = Settings.Load(mod);
            Performance.Apply();
            Licenses.Write();
            mod.OnToggle = OnToggle;
            // settings live in the game (Ctrl+Alt+N, ClientMenu); the UMM page only says so
            mod.Info.DisplayName = "ADOFAIOverlayer [ " + (Settings.HkQuick != null ? Settings.HkQuick.Label() : "Ctrl + Alt + N").ToUpperInvariant() + " ]";
            mod.OnGUI = m => Settings.DrawUmmNotice();
            mod.OnSaveGUI = m => Settings.Save(m);
            mod.OnUnload = m => true; // OnToggle(false) already took everything down
            return true;
        }

        private static bool OnToggle(UnityModManager.ModEntry mod, bool on)
        {
            if (on)
            {
                PlayCount.Load();
                Stats.Load();
                Overlay.Create();
                Updater.CleanUp();
                Updater.Check(false);
                _harmony = new Harmony(mod.Info.Id);
                Patches.Apply(_harmony);
                Loc.Patch(_harmony);
            }
            else
            {
                _harmony?.UnpatchAll(mod.Info.Id);
                _harmony = null;
                Obs.Disconnect();
                Discord.Close();
                Overlay.DestroyInstance();
                Replay.StopMic();
                PlayCount.Save();
            }
            return true;
        }

        public static void Log(string msg) => Mod?.Logger.Log(msg);

        public static void LogError(string msg, Exception e) => Mod?.Logger.Error(msg + "\n" + e);
    }
}
