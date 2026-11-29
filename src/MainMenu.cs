using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NowOverlayer
{
    // A full-screen menu in place of the game's main menu (scnLevelSelect), laid out like a game client's title
    // screen: the main menu itself as a blurred grey backdrop, our icon and name in the middle, a column of buttons
    // (official levels by world, custom levels, the editor, and an accent "continue"), small buttons top right
    // (calibration, replays, settings, screen edit), recent replays bottom right, quit and the version at the bottom.
    // "원래 메인 화면" puts the game's own main menu back until the next visit. The game takes no input while it is up
    // (EditorScene.Blocking).
    //
    // Motion: the backdrop fades in and drifts in a slow zoom, the name drops in on a spring, the buttons rise one
    // after another, hovering lifts a button, and the level list slides in from the side.
    public class MainMenu : MonoBehaviour
    {
        public static bool Active { get; private set; }

        private const float ButtonW = 400f, ButtonH = 58f, Gap = 12f;
        private const float SettleTime = 1f; // the main menu is still fading in from black right after the scene loads

        private float _openWhen = -1f; // when the pending open grabs the screen

        private float _openAt, _closeAt = -1f, _viewAt = -10f;
        private Action _then;
        private bool _dismissed;  // "원래 메인 화면" for this visit
        private bool _waitingShot; // grabbing the screen for the backdrop: draw nothing yet
        private Texture2D _backdrop;
        private int _view;        // 0 menu, 1 worlds, 2 levels of _world
        private string _world;
        private Vector2 _scroll;
        private readonly Dictionary<string, float> _hover = new Dictionary<string, float>();
        private GUIStyle _name, _small, _label, _labelAccent, _pill, _pillHover, _accent, _quit, _cardTitle, _cardRow;

        private static readonly Color AccentA = Ui.Hex("FF4757"), AccentB = Ui.Hex("FF2E9A");

        private void OnEnable() => SceneManager.activeSceneChanged += OnScene;

        private void OnDisable() => SceneManager.activeSceneChanged -= OnScene;

        private void OnScene(Scene from, Scene to)
        {
            _dismissed = false;
            Active = false;
            _openWhen = to.name == "scnLevelSelect" ? Time.unscaledTime + SettleTime : -1f;
        }

        private void Open()
        {
            if (!Main.Settings.StartScreen || _dismissed || Active) return;
            _openWhen = float.MaxValue; // until the next scene change
            Active = true;
            _closeAt = -1f;
            _then = null;
            _view = 0;
            _waitingShot = true;
            Overlay o = Overlay.Instance;
            if (!o)
            {
                ShotReady(null);
                return;
            }
            o.StartCoroutine(o.GrabScreen(tex =>
            {
                Texture2D bg = null;
                try
                {
                    if (tex) bg = ResultCard.BackdropOf(tex, 0.55f);
                }
                catch (Exception e)
                {
                    Main.LogError("Main menu backdrop failed", e);
                }
                if (tex) Destroy(tex);
                ShotReady(bg);
            }));
        }

        private void ShotReady(Texture2D bg)
        {
            if (_backdrop) Destroy(_backdrop);
            _backdrop = bg;
            _waitingShot = false;
            _openAt = Time.unscaledTime;
        }

        private void Close(Action then)
        {
            if (_closeAt >= 0f) return;
            _closeAt = Time.unscaledTime;
            _then = then;
        }

        // ---- UMM window at launch ----

        private static bool _ummDone;

        // Once per launch: UMM's own "show on start" is switched off (so it stays shut from the next launch on) and the
        // window it opened this time is closed. Ctrl+F10 still opens it.
        private static void QuietUmm()
        {
            if (_ummDone || !Main.Settings.HideUmmOnStart || Time.realtimeSinceStartup > 30f) return;
            var ui = UnityModManagerNet.UnityModManager.UI.Instance;
            if (ui == null) return;
            _ummDone = true;
            try
            {
                var prop = typeof(UnityModManagerNet.UnityModManager).GetProperty("Params",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (prop?.GetValue(null, null) is UnityModManagerNet.UnityModManager.Param p && p.ShowOnStart != 0)
                {
                    p.ShowOnStart = 0;
                    p.Save();
                }
                if (ui.Opened) ui.ToggleWindow(false);
            }
            catch (Exception e)
            {
                Main.LogError("Closing the UMM window failed", e);
            }
        }

        private void Update()
        {
            QuietUmm();
            // opened a moment after the main menu loads (so the backdrop is not the black fade), or right away when the
            // mod loads while the main menu is already up
            bool inMenu = SceneManager.GetActiveScene().name == "scnLevelSelect";
            if (_openWhen < 0f && inMenu && !Active) _openWhen = Time.unscaledTime + SettleTime;
            if (!Active && _openWhen >= 0f && Time.unscaledTime >= _openWhen && inMenu && !_dismissed && !ClientMenu.Active && !OverlayEditor.Active)
                Open();
            if (!Active || _closeAt < 0f || Time.unscaledTime - _closeAt < 0.35f) return;
            Active = false;
            _closeAt = -1f;
            AsyncInputManager.ClearKeys(); // the key that closed it must not become a hit
            Action then = _then;
            _then = null;
            try
            {
                then?.Invoke();
            }
            catch (Exception e)
            {
                Main.LogError("Main menu action failed", e);
            }
        }

        private void OnGUI()
        {
            if (!Active || _waitingShot || ClientMenu.Active) return;
            Ui.Init();
            InitStyles();
            GUI.depth = -2000;
            float s = Brand.UiScale, sw = Screen.width / s, sh = Screen.height / s;
            Matrix4x4 oldM = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            Color oldC = GUI.color;

            float now = Time.unscaledTime, t = now - _openAt;
            float leave = _closeAt < 0f ? 0f : Brand.OutCubic((now - _closeAt) / 0.32f);
            float a = Brand.OutCubic(t / 0.45f) * (1f - leave);
            GUI.color = new Color(1f, 1f, 1f, a);

            // backdrop: the main menu, blurred and grey, drifting in a slow zoom; darker at the edges
            float zoom = 1.04f + 0.03f * Mathf.Sin(now * 0.08f) - 0.04f * (1f - Brand.OutCubic(t / 1.2f)) + 0.03f * leave;
            var bg = new Rect(sw / 2f - sw * zoom / 2f, sh / 2f - sh * zoom / 2f, sw * zoom, sh * zoom);
            if (_backdrop) GUI.DrawTexture(bg, _backdrop);
            else Brand.Fill(new Rect(0f, 0f, sw, sh), new Color(0.06f, 0.06f, 0.08f, 1f));
            Brand.Fill(new Rect(0f, 0f, sw, sh), new Color(0f, 0f, 0f, 0.35f));
            Brand.GlowAt(new Vector2(sw / 2f, sh * 0.42f), sh * 0.7f, new Color(1f, 0.3f, 0.35f, 0.08f));

            // name: icon + wordmark, dropping in on a spring
            float drop = -30f * (1f - Brand.Spring(t - 0.05f, 1.5f, 8f));
            float headY = sh * 0.24f + drop;
            const float iconS = 76f;
            float nameW = _name.CalcSize(new GUIContent(Brand.Wordmark)).x;
            float headX = sw / 2f - (iconS + 18f + nameW) / 2f;
            Brand.DrawIcon(new Rect(headX, headY, iconS, iconS), now);
            GUI.Label(new Rect(headX + iconS + 18f, headY + 18f, nameW + 10f, 44f), Brand.Wordmark, _name);

            // middle: the button column, or the official level list
            float vu = Brand.OutCubic((now - _viewAt) / 0.3f);
            float colX = sw / 2f - ButtonW / 2f + (1f - vu) * (_view == 0 ? -30f : 30f);
            float colY = headY + iconS + 46f;
            Color mc = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, a * Mathf.Lerp(0.2f, 1f, vu));
            if (_view == 0) DrawColumn(colX, colY, t);
            else DrawLevelList(sw / 2f - 330f + (1f - vu) * 30f, colY, 660f, sh - colY - 150f);
            GUI.color = mc;

            // top right: small buttons
            string[] tops = { "보정", "리플레이", "오버레이 설정", "화면 편집" };
            float tx = sw - 28f;
            for (int i = tops.Length - 1; i >= 0; i--)
            {
                float w = _small.CalcSize(new GUIContent(tops[i])).x + 34f;
                tx -= w;
                var r = new Rect(tx, 26f - 20f * (1f - Brand.Spring(t - 0.3f - i * 0.04f)), w, 40f);
                if (Pill(r, tops[i], "top" + i, _small)) Top(i);
                tx -= 10f;
            }

            // bottom right: recent replays
            DrawRecent(sw - 28f - 330f, sh - 28f - 190f, t);

            // bottom: quit + version, and the way back to the game's own main menu
            var quit = new Rect(sw / 2f - 110f, sh - 118f + 20f * (1f - Brand.Spring(t - 0.45f)), 220f, 46f);
            if (Pill(quit, "게임 종료", "quit", _quit)) Close(Application.Quit);
            GUI.Label(new Rect(0f, sh - 62f, sw, 22f), Brand.Name + " " + Main.Mod.Info.Version + "  ·  Enter 계속하기", _small);
            if (GUI.Button(new Rect(28f, sh - 64f, 190f, 34f), "원래 메인 화면  (Esc)", _small) && _closeAt < 0f) Dismiss();

            Event e = Event.current;
            if (e.type == EventType.KeyDown && _closeAt < 0f)
            {
                if (e.keyCode == KeyCode.Escape)
                {
                    if (_view > 0) SetView(_view - 1);
                    else Dismiss();
                    e.Use();
                }
                else if (e.keyCode == KeyCode.Return && _view == 0)
                {
                    Travel(Portal.LastLevelPlayed);
                    e.Use();
                }
            }

            GUI.color = oldC;
            GUI.matrix = oldM;
        }

        // ---- pieces ----

        private void DrawColumn(float x, float y, float t)
        {
            string last = Persistence.savedCurrentLevel;
            var items = new List<(string label, Action act)>
            {
                ("공식 레벨", () => SetView(1)),
                ("커스텀 레벨", () => Travel(Portal.CustomLevelsScene)),
                ("레벨 에디터", () => Travel(Portal.EditorScene)),
                ("계속하기" + (string.IsNullOrEmpty(last) ? "" : "   ·   " + last), () => Travel(Portal.LastLevelPlayed))
            };
            for (int i = 0; i < items.Count; i++)
            {
                float u = t - 0.15f - i * 0.06f;
                Color c = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, c.a * Mathf.Clamp01(u * 4f));
                var r = new Rect(x, y + i * (ButtonH + Gap) + 24f * (1f - Brand.Spring(u, 1.7f, 8.5f)), ButtonW, ButtonH);
                bool accent = i == items.Count - 1;
                if (Pill(r, items[i].label, "col" + i, accent ? _labelAccent : _label, accent) && _closeAt < 0f) items[i].act();
                GUI.color = c;
            }
        }

        // A rounded translucent button that lifts and brightens while hovered; the accent one is a red-pink gradient.
        private bool Pill(Rect r, string text, string key, GUIStyle textStyle, bool accent = false)
        {
            bool over = r.Contains(Event.current.mousePosition);
            _hover.TryGetValue(key, out float h);
            if (Event.current.type == EventType.Repaint)
            {
                h = Mathf.MoveTowards(h, over ? 1f : 0f, Time.unscaledDeltaTime * 8f);
                _hover[key] = h;
            }
            float e = Brand.OutCubic(h);
            r.y -= 3f * e;
            Color old = GUI.backgroundColor;
            if (accent)
            {
                GUI.backgroundColor = Color.Lerp(new Color(0.92f, 0.92f, 0.92f), Color.white, e);
                GUI.Box(r, GUIContent.none, _accent);
                Brand.GlowAt(r.center, r.width * 0.6f, new Color(AccentA.r, AccentA.g, AccentA.b, 0.12f + 0.12f * e));
            }
            else
            {
                GUI.backgroundColor = new Color(1f, 1f, 1f, 0.07f + 0.07f * e);
                GUI.Box(r, GUIContent.none, _pill);
            }
            GUI.backgroundColor = old;
            GUI.Label(r, text, textStyle);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        private void DrawRecent(float x, float y, float t)
        {
            List<Replay.Info> list = Replay.List();
            if (list.Count == 0) return;
            float u = t - 0.5f;
            Color c = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, c.a * Mathf.Clamp01(u * 3f));
            var card = new Rect(x + 30f * (1f - Brand.Spring(u)), y, 330f, 190f);
            GUI.backgroundColor = new Color(1f, 1f, 1f, 0.07f);
            GUI.Box(card, GUIContent.none, _pill);
            GUI.backgroundColor = Color.white;
            GUI.Label(new Rect(card.x + 18f, card.y + 14f, card.width - 36f, 24f), "최근 리플레이", _cardTitle);
            for (int i = 0; i < Mathf.Min(3, list.Count); i++)
            {
                Replay.Info r = list[i];
                var row = new Rect(card.x + 10f, card.y + 46f + i * 44f, card.width - 20f, 40f);
                if (Pill(row, Replay.Label(r), "rec" + i, _cardRow))
                {
                    string err = Replay.Arm(r);
                    Overlay.Instance?.ShowToast(err ?? "레벨을 시작하면 재생돼요 · " + r.Title);
                }
            }
            GUI.color = c;
        }

        private void DrawLevelList(float x, float y, float w, float h)
        {
            Color old = GUI.backgroundColor;
            GUI.backgroundColor = new Color(1f, 1f, 1f, 0.07f);
            GUI.Box(new Rect(x, y, w, h), GUIContent.none, _pill);
            GUI.backgroundColor = old;
            bool levels = _view == 2;
            if (Pill(new Rect(x + 16f, y + 16f, 110f, 38f), levels ? "‹  월드" : "‹  뒤로", "back", _small)) SetView(_view - 1);
            GUI.Label(new Rect(x + 140f, y + 20f, w - 160f, 30f), levels ? "월드 " + _world : "공식 레벨 · 월드를 골라요", _cardTitle);
            List<string> items = levels ? Levels(_world) : new List<string>(Worlds());
            const float cw = 92f, ch = 54f, g = 10f;
            var view = new Rect(x + 16f, y + 70f, w - 32f, h - 86f);
            int cols = Mathf.Max(1, (int)((view.width - 16f + g) / (cw + g)));
            int rows = (items.Count + cols - 1) / cols;
            _scroll = GUI.BeginScrollView(view, _scroll, new Rect(0f, 0f, view.width - 16f, rows * (ch + g)));
            for (int i = 0; i < items.Count; i++)
            {
                var b = new Rect((i % cols) * (cw + g), (i / cols) * (ch + g), cw, ch);
                string item = items[i];
                if (!Pill(b, item, (levels ? "lv" : "w") + i, _label) || _closeAt >= 0f) continue;
                if (levels) Close(() => scrController.instance?.EnterLevel(item));
                else
                {
                    _world = item;
                    SetView(2);
                }
            }
            GUI.EndScrollView();
            if (items.Count == 0) GUI.Label(new Rect(x + 20f, y + 80f, w - 40f, 30f), "지금 플레이할 수 있는 레벨이 없어요 (DLC 등)", _small);
        }

        private void Top(int i)
        {
            if (_closeAt >= 0f) return;
            switch (i)
            {
                case 0: Travel(Portal.CalibrationScene); break;
                case 1: Close(() => ClientMenu.Open(ClientMenu.ReplayPage)); break;
                case 2: Close(() => ClientMenu.Open(0)); break;
                case 3: Close(OverlayEditor.Open); break;
            }
        }

        // The worlds that can actually be played, in the game's own order.
        private static string[] Worlds()
        {
            var list = new List<string>();
            try
            {
                foreach (string w in WorldData.allWorlds)
                {
                    if (WorldData.dict.TryGetValue(w, out WorldData d) && !d.notRealWorld && !d.doNotBuild && Levels(w).Count > 0) list.Add(w);
                }
            }
            catch (Exception e)
            {
                Main.LogError("World list failed", e);
            }
            return list.ToArray();
        }

        private static List<string> Levels(string world)
        {
            var list = new List<string>();
            if (world == null || !WorldData.dict.TryGetValue(world, out WorldData d)) return list;
            for (int i = 1; i <= d.levelCount; i++) Add(list, world + "-" + i);
            Add(list, world + "-X");
            return list;
        }

        private static void Add(List<string> list, string level)
        {
            try
            {
                if (RDUtils.CheckDLCLevelPlayable(level) && (scrController.IsWorldAndLevelInternalLevel(level) || Application.CanStreamedLevelBeLoaded(level))) list.Add(level);
            }
            catch (Exception)
            {
                // unknown level name: skipped
            }
        }

        private void SetView(int v)
        {
            _view = Mathf.Max(0, v);
            _viewAt = Time.unscaledTime;
            _scroll = Vector2.zero;
        }

        private void Travel(Portal p) => Close(() => scrController.instance?.PortalTravelAction(p));

        private void Dismiss() => Close(() => _dismissed = true);

        private void InitStyles()
        {
            if (_name != null) return;
            _name = new GUIStyle(Ui.Brand) { richText = true, fontSize = 34, alignment = TextAnchor.MiddleLeft };
            _small = new GUIStyle(Ui.Sub) { fontSize = 14, alignment = TextAnchor.MiddleCenter };
            _small.normal.textColor = new Color(1f, 1f, 1f, 0.75f);
            _label = new GUIStyle(Ui.Body) { fontSize = 19, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            _label.normal.textColor = Color.white;
            _labelAccent = new GUIStyle(_label);
            _quit = new GUIStyle(_label) { fontSize = 17 };
            _quit.normal.textColor = AccentA;
            _cardTitle = new GUIStyle(Ui.Body) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _cardTitle.normal.textColor = Color.white;
            _cardRow = new GUIStyle(Ui.Sub) { fontSize = 14, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(12, 12, 0, 0), clipping = TextClipping.Clip };
            _cardRow.normal.textColor = new Color(1f, 1f, 1f, 0.85f);
            _pill = new GUIStyle { normal = { background = Ui.Round(Color.white, 12) }, border = new RectOffset(12, 12, 12, 12) };
            _accent = new GUIStyle { normal = { background = Gradient(AccentA, AccentB, 12) }, border = new RectOffset(12, 12, 12, 12) };
        }

        // Rounded rectangle with a left-to-right gradient; 9-sliced, the middle stretches.
        private static Texture2D Gradient(Color a, Color b, int r)
        {
            int w = r * 2 + 32, h = r * 2 + 2;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float cx = Mathf.Clamp(x + 0.5f, r, w - r), cy = Mathf.Clamp(y + 0.5f, r, h - r);
                float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy)) - r;
                Color c = Color.Lerp(a, b, x / (float)(w - 1));
                t.SetPixel(x, y, new Color(c.r, c.g, c.b, Mathf.Clamp01(0.5f - d)));
            }
            t.Apply();
            return t;
        }
    }
}
