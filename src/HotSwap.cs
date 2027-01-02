using System;
using System.Collections;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace NowOverlayer
{
    // Loads a downloaded update into the running game through UMM's own mod reload: this version is switched off,
    // the new dll is loaded and switched on. Runs on an object of its own, because the overlay goes away on the way.
    // If the new version does not start, the previous files are put back and loaded again, and that update waits for
    // a game restart instead.
    public class HotSwap : MonoBehaviour
    {
        // handed from one loaded copy of the mod to the next
        private const string DoneKey = "NowOverlayer.Updated", BadKey = "NowOverlayer.BadUpdate";

        // UMM's own reload is internal
        private static readonly System.Reflection.MethodInfo ReloadMethod =
            AccessTools.Method(typeof(UnityModManagerNet.UnityModManager.ModEntry), "Reload", Type.EmptyTypes);

        private static byte[] _dll, _info;
        private static bool _running;
        private string _tag;

        private static string DllPath => Path.Combine(Main.Mod.Path, "NowOverlayer.dll");
        private static string InfoPath => Path.Combine(Main.Mod.Path, "Info.json");

        // the files of the running version, kept before an update overwrites them
        public static void Remember()
        {
            if (_dll != null) return; // a second download: the files on disk are no longer the running version
            _dll = File.ReadAllBytes(DllPath);
            _info = File.ReadAllBytes(InfoPath);
        }

        public static bool Can(string tag) =>
            _dll != null && ReloadMethod != null && Main.Mod.CanReload && (string)AppDomain.CurrentDomain.GetData(BadKey) != tag;

        // nothing would be interrupted: no level being played, no screen of ours open, nothing recorded or replayed
        public static bool Idle => Overlay.Instance && !Overlay.Instance.Playing && !EditorScene.Blocking &&
                                   !Replay.Recording && !Replay.Playing && !ReplayExport.Active && !Updater.Busy;

        // the version this copy was just updated to (once), for the "done" card
        public static string TakeDone()
        {
            var tag = (string)AppDomain.CurrentDomain.GetData(DoneKey);
            AppDomain.CurrentDomain.SetData(DoneKey, null);
            return tag;
        }

        public static void Begin(string tag)
        {
            if (_running) return;
            _running = true;
            var go = new GameObject("NowOverlayer.HotSwap");
            DontDestroyOnLoad(go);
            var h = go.AddComponent<HotSwap>();
            h._tag = tag;
            h.StartCoroutine(h.Run());
        }

        private IEnumerator Run()
        {
            var mod = Main.Mod;
            Main.Log("Applying update v" + _tag);
            Main.Settings.Save(mod);
            mod.Active = false;
            if (mod.Active)
            {
                // UMM would not switch it off: leave this version running, the update waits for a restart
                AppDomain.CurrentDomain.SetData(BadKey, _tag);
                _running = false;
                Destroy(gameObject);
                yield break;
            }
            // destroyed objects, the camera, the microphone and the chat window process are let go first
            float until = Time.unscaledTime + 0.3f;
            yield return null;
            while (Time.unscaledTime < until) yield return null;

            string old = mod.Info.Version;
            AppDomain.CurrentDomain.SetData(DoneKey, _tag);
            SetVersion(mod, _tag);
            Load(mod);
            if (!mod.Active)
            {
                mod.Logger.Error("Update v" + _tag + " did not start; going back to v" + old);
                AppDomain.CurrentDomain.SetData(DoneKey, null);
                AppDomain.CurrentDomain.SetData(BadKey, _tag);
                new Harmony(mod.Info.Id).UnpatchAll(mod.Info.Id); // whatever the failed one had set up
                GameObject left = GameObject.Find("NowOverlayer");
                if (left) Destroy(left);
                yield return null;
                try
                {
                    Updater.Replace(DllPath, _dll);
                    Updater.Replace(InfoPath, _info);
                }
                catch (Exception e)
                {
                    mod.Logger.Error("Restoring the previous version failed\n" + e);
                }
                SetVersion(mod, old);
                Load(mod);
            }
            Destroy(gameObject);
        }

        private static void Load(UnityModManagerNet.UnityModManager.ModEntry mod)
        {
            try
            {
                if (mod.Started) ReloadMethod.Invoke(mod, null);
                else mod.Load(); // the last try got no further than reading the file
            }
            catch (Exception e)
            {
                mod.Logger.Error("Reload failed\n" + e);
            }
        }

        private static void SetVersion(UnityModManagerNet.UnityModManager.ModEntry mod, string v)
        {
            mod.Info.Version = v; // UMM's list and the next update check read it
            try
            {
                AccessTools.Field(mod.GetType(), "Version")?.SetValue(mod, new Version(v));
            }
            catch (Exception)
            {
                // display only
            }
        }
    }
}
