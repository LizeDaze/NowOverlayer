using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityModManagerNet;

namespace NowOverlayer
{
    // What the editor does to the game around it: the level in progress is frozen (same steps as the game's own
    // pause, without its menu) and the game reads no input at all. The board shows a still of the screen with the other
    // mods' HUDs (key viewers and the like) on it, but without any mod window; the live HUDs are hidden behind it, so
    // they don't show twice.
    public static class EditorScene
    {
        // Open: freeze, then the editor grabs the screen (other mods still on it), then HideModsLater.
        public static void Enter()
        {
            AsyncInputManager.ClearKeys();
            try
            {
                Freeze();
            }
            catch (Exception e)
            {
                Main.LogError("Pause for editor failed", e);
            }
        }

        // While the editor is open: hide again every second, for HUDs that a mod creates or turns back on later.
        public static System.Collections.IEnumerator HideModsLater()
        {
            while (OverlayEditor.Active || OverlayEditor.Opening)
            {
                try
                {
                    if (!OverlayEditor.Opening) HideMods();
                }
                catch (Exception e)
                {
                    Main.LogError("Hide other mods failed", e);
                    yield break;
                }
                float until = Time.unscaledTime + 1f;
                while (Time.unscaledTime < until)
                {
                    if (OverlayEditor.Active) CloseUmm();
                    yield return null;
                }
            }
        }

        public static void Leave()
        {
            ShowMods();
            // keys pressed while editing would be replayed as hits; the closing key (Esc) is still down this frame
            AsyncInputManager.ClearKeys();
            _releaseFrame = Time.frameCount + 2;
            try
            {
                Unfreeze();
            }
            catch (Exception e)
            {
                Main.LogError("Resume after editor failed", e);
            }
        }

        // ---- input: the game takes nothing while the editor is open (Patches.EditorInput) ----

        private static int _releaseFrame = -1;

        public static bool Blocking => OverlayEditor.Active || OverlayEditor.Opening || ClientMenu.Active || QuickMenu.Active || MicSync.Open ||
                                       Time.frameCount <= _releaseFrame;

        // ---- pause ----

        private static bool _frozen;

        // scrController.TogglePauseGame without pauseMenu.Show
        private static void Freeze()
        {
            scrController ctrl = scrController.instance;
            if (_frozen || !ctrl || ctrl.paused || !Overlay.Instance || !Overlay.Instance.Playing) return;
            States s = ctrl.currentState;
            if (s != States.Countdown && s != States.Checkpoint && s != States.PlayerControl) return;
            ctrl.paused = true;
            ctrl.audioPaused = true;
            ctrl.enabled = false;
            Time.timeScale = 0f;
            Video("Pause");
            _frozen = true;
        }

        // Hand the paused level back as the game's normal pause: its menu comes up and Resume undoes everything.
        // The level editor's play mode has no pause menu, so there it is resumed right away.
        private static void Unfreeze()
        {
            if (!_frozen) return;
            _frozen = false;
            scrController ctrl = scrController.instance;
            if (!ctrl || !ctrl.paused) return;
            if ((!ADOBase.isLevelEditor || ADOBase.isScnGame) && ctrl.pauseMenu)
            {
                ctrl.pauseMenu.Show(PauseMenu.Submenu.Main, false);
                return;
            }
            ctrl.paused = false;
            ctrl.audioPaused = false;
            ctrl.enabled = true;
            Time.timeScale = 1f;
            Video("Play");
            AsyncInputUtils.UpdateOffsetTime(1L);
        }

        // the background video (VideoPlayer lives in a module this project does not reference)
        private static void Video(string method)
        {
            scrVfxPlus vfx = scrVfxPlus.instance;
            object player = vfx ? VideoField?.GetValue(vfx) : null;
            if (!(player is Behaviour b) || !b || !b.isActiveAndEnabled) return;
            player.GetType().GetMethod(method, Type.EmptyTypes)?.Invoke(player, null);
        }

        private static readonly FieldInfo VideoField = typeof(scrVfxPlus).GetField("videoBG");

        // ---- other mods ----

        // UMM's own window never shows over the editor.
        public static void CloseUmm()
        {
            try
            {
                UnityModManager.UI ui = UnityModManager.UI.Instance;
                if (ui && ui.Opened) ui.ToggleWindow(false);
            }
            catch (Exception e)
            {
                Main.LogError("Close UMM window failed", e);
            }
        }

        private static readonly List<Canvas> HiddenCanvases = new List<Canvas>();
        private static readonly List<Behaviour> HiddenDrawers = new List<Behaviour>();

        public static void HideMods()
        {
            int before = HiddenCanvases.Count + HiddenDrawers.Count;
            var mods = new HashSet<Assembly>();
            foreach (UnityModManager.ModEntry m in UnityModManager.modEntries)
            {
                if (m.Active && m.Assembly != null && m != Main.Mod) mods.Add(m.Assembly);
            }
            mods.Remove(typeof(EditorScene).Assembly);

            Transform ours = Overlay.Instance ? Overlay.Instance.transform.root : null;
            // uGUI: a top canvas whose object tree holds a component of another mod, or any screen canvas kept
            // across scenes (DontDestroyOnLoad): that is where mods put their HUDs (key viewers and the like), even
            // when the canvas object itself carries none of their components
            foreach (Canvas c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {
                if (!c.enabled || !c.isRootCanvas || c.transform.root == ours || Ours(c.transform.root)) continue;
                bool hide = c.renderMode == RenderMode.ScreenSpaceOverlay && c.gameObject.scene.name == "DontDestroyOnLoad";
                if (!hide && mods.Count > 0)
                {
                    foreach (MonoBehaviour mb in c.transform.root.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (mb && mods.Contains(mb.GetType().Assembly))
                        {
                            hide = true;
                            break;
                        }
                    }
                }
                if (!hide) continue;
                c.enabled = false;
                HiddenCanvases.Add(c);
            }
            // IMGUI: another mod's behaviour that draws in OnGUI
            foreach (MonoBehaviour mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (!mb.enabled || !mods.Contains(mb.GetType().Assembly) || !DrawsGui(mb.GetType())) continue;
                if (ours && mb.transform.root == ours) continue;
                mb.enabled = false;
                HiddenDrawers.Add(mb);
            }
            if (HiddenCanvases.Count + HiddenDrawers.Count > before)
                Main.Log("Editor: hid " + HiddenCanvases.Count + " canvases, " + HiddenDrawers.Count + " GUI drawers of other mods");
        }

        public static void ShowMods()
        {
            foreach (Canvas c in HiddenCanvases)
            {
                try
                {
                    if (c) c.enabled = true;
                }
                catch (Exception e)
                {
                    Main.LogError("Show canvas failed", e);
                }
            }
            foreach (Behaviour b in HiddenDrawers)
            {
                try
                {
                    if (b) b.enabled = true;
                }
                catch (Exception e)
                {
                    Main.LogError("Show GUI drawer failed", e);
                }
            }
            HiddenCanvases.Clear();
            HiddenDrawers.Clear();
        }

        // our own screens (quick menu, notices) manage their canvases themselves
        private static bool Ours(Transform root)
        {
            foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb && mb.GetType().Assembly == typeof(EditorScene).Assembly) return true;
            }
            return false;
        }

        private static readonly Dictionary<Type, bool> GuiTypes = new Dictionary<Type, bool>();

        private static bool DrawsGui(Type t)
        {
            if (GuiTypes.TryGetValue(t, out bool yes)) return yes;
            yes = t.GetMethod("OnGUI", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) != null;
            GuiTypes[t] = yes;
            return yes;
        }
    }
}
