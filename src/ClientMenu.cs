using System.Text.RegularExpressions;
using UnityEngine;

namespace NowOverlayer
{
    // The ADOFAIOverlayer client menu (Ctrl+Shift+M by default, or from the quick menu / the UMM window), laid out like
    // a game-client mod menu: one compact window in the middle of the screen. Header: icon, wordmark, version, close.
    // Left: the pages, then the preview buttons and actions. Right: the page itself (the same pages as the UMM
    // window). The game around the window stays visible (dimmed) so the overlay behind works as a live preview.
    // Readability first: the window is nearly opaque, text is bright, rows are tight but not cramped.
    //
    // Motion: the window pops in (fade + a small rise), switching pages slides the new one in from the side.
    public class ClientMenu : MonoBehaviour
    {
        private static bool _active;
        private static ClientMenu _self;

        // the component (Update, OnGUI) is enabled only while the menu is up
        public static bool Active
        {
            get => _active;
            private set
            {
                _active = value;
                if (_self) _self.enabled = value;
            }
        }

        private void Awake()
        {
            _self = this;
            enabled = _active;
        }

        public const int ReplayPage = 9; // index into Pages

        private const float MaxW = 1080f, MaxH = 720f, HeadH = 58f, SideW = 214f, Gap = 14f;

        private static int _page, _prevPage;
        private static float _openAt, _closeAt = -1f, _pageAt = -10f;
        private static Vector2 _scroll;
        private GUIStyle _brand, _brandShadow, _nav, _navOn, _title, _sub, _caption, _small, _close, _primary, _ghost;
        private static string _wordPlain;
        private static float _navY = -1f;     // the sliding page highlight (eases toward the picked page)
        private static GUIStyle _navSel, _navBg;

        public static void Open(int page)
        {
            _page = Mathf.Clamp(page, 0, Settings.Pages.Length - 1);
            _scroll = Vector2.zero;
            if (Active && _closeAt < 0f) return;
            Active = true;
            _openAt = Time.unscaledTime;
            _closeAt = -1f;
            _pageAt = -10f;
            EditorScene.Enter();
        }

        public static void Close()
        {
            if (!Active || _closeAt >= 0f) return;
            _closeAt = Time.unscaledTime;
        }

        // Gone at once, no fade, and the level stays frozen: the screen editor takes over from here.
        public static void Dismiss()
        {
            if (!Active) return;
            Active = false;
            _closeAt = -1f;
            Settings.StopCapture();
            Main.Settings.Save(Main.Mod);
        }

        public static void Toggle()
        {
            if (Active && _closeAt < 0f) Close();
            else Open(_page);
        }

        private void Update()
        {
            if (!Active) return;
            Overlay.Instance?.ShowPreview(0.25f); // keep the overlay drawn behind the menu as the preview
            if (_closeAt >= 0f && Time.unscaledTime - _closeAt > 0.22f)
            {
                Active = false;
                _closeAt = -1f;
                Settings.StopCapture();
                EditorScene.Leave();
                Main.Settings.Save(Main.Mod);
            }
        }

        private void OnGUI()
        {
            if (!Active) return;
            Ui.Init();
            InitStyles();
            GUI.depth = -2500;
            float s = Brand.UiScale, sw = Screen.width / s, sh = Screen.height / s;
            Matrix4x4 oldM = GUI.matrix;
            Color oldC = GUI.color;

            float now = Time.unscaledTime, t = now - _openAt;
            float leave = _closeAt < 0f ? 0f : Brand.OutCubic((now - _closeAt) / 0.2f);
            float a = Brand.OutCubic(t / 0.22f) * (1f - leave);
            float rise = 14f * (1f - Brand.Spring(t, 1.8f, 9f)) + 10f * leave;

            // the window grows from 97% as it fades in (and shrinks a touch on the way out), around its center
            float pop = Mathf.Lerp(0.97f, 1f, Brand.OutCubic(t / 0.3f)) - 0.015f * leave;
            var c0 = new Vector3(sw / 2f, sh / 2f, 0f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f)) * Matrix4x4.Translate(c0) * Matrix4x4.Scale(new Vector3(pop, pop, 1f)) * Matrix4x4.Translate(-c0);
            GUI.color = new Color(1f, 1f, 1f, a);
            Brand.Fill(new Rect(0f, 0f, sw, sh), new Color(0f, 0f, 0f, 0.42f));

            float w = Mathf.Min(MaxW, sw - 40f), h = Mathf.Min(MaxH, sh - 40f);
            var win = new Rect((sw - w) / 2f, (sh - h) / 2f + rise, w, h);

            // window: soft shadow, nearly opaque glass body, hairline rim
            GUI.color = new Color(0f, 0f, 0f, 0.5f * a);
            GUI.Box(new Rect(win.x - 18f, win.y - 10f, win.width + 36f, win.height + 36f), GUIContent.none, Ui.Glow);
            GUI.color = new Color(1f, 1f, 1f, a);
            GUI.Box(win, GUIContent.none, Ui.Window);
            Brand.Fill(new Rect(win.x + 8f, win.y + 8f, win.width - 16f, win.height - 16f), new Color(0.055f, 0.055f, 0.075f, 1f));
            Brand.GlowAt(new Vector2(win.x + 90f, win.y + 20f), 240f, new Color(1f, 0.28f, 0.34f, 0.1f));

            // header
            Brand.DrawIcon(new Rect(win.x + 18f, win.y + 11f, 36f, 36f), now);
            var wm = new Rect(win.x + 64f, win.y + 10f, 360f, 24f);
            GUI.Label(new Rect(wm.x + 1.5f, wm.y + 2f, wm.width, wm.height), _wordPlain, _brandShadow);
            GUI.Label(new Rect(wm.x + 0.5f, wm.y + 1f, wm.width, wm.height), _wordPlain, _brandShadow);
            GUI.Label(wm, Brand.Wordmark, _brand);
            GUI.Label(new Rect(wm.x, wm.y + 24f, 200f, 18f), "v" + Main.Mod.Info.Version, _caption);
            if (GUI.Button(new Rect(win.xMax - 48f, win.y + 13f, 32f, 32f), "✕", _close)) Close();
            Brand.Fill(new Rect(win.x + 1f, win.y + HeadH, win.width - 2f, 1f), new Color(1f, 1f, 1f, 0.09f));

            // sidebar: pages
            float sx = win.x + 12f, sy = win.y + HeadH + 12f, bw = SideW - 24f;
            string[] pages = Settings.Pages;
            // the highlight slides to the picked page instead of jumping
            float navTarget = sy + _page * 34f;
            if (_navY < 0f || t < 0.02f) _navY = navTarget;
            else if (Event.current.type == EventType.Repaint) _navY = Mathf.Lerp(_navY, navTarget, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 16f));
            GUI.Box(new Rect(sx, _navY, bw, 31f), GUIContent.none, _navBg);
            Brand.Fill(new Rect(sx, _navY + 8f, 3f, 15f), Ui.Accent);
            Color navC = GUI.color;
            for (int i = 0; i < pages.Length; i++)
            {
                // on open the pages drop in one after another
                float k = Brand.OutCubic((t - 0.04f - i * 0.022f) / 0.24f);
                GUI.color = new Color(navC.r, navC.g, navC.b, navC.a * k);
                var r = new Rect(sx + 10f * (1f - k), sy + i * 34f, bw, 31f);
                if (GUI.Button(r, pages[i], i == _page ? _navSel : _nav) && i != _page)
                {
                    _prevPage = _page;
                    _page = i;
                    _pageAt = now;
                    _scroll = Vector2.zero;
                    Settings.StopCapture();
                }
            }
            GUI.color = navC;

            // sidebar bottom: preview buttons, then actions
            float by = win.yMax - 12f;
            by -= 34f;
            if (GUI.Button(new Rect(sx, by, bw, 34f), Loc.T("화면 편집"), _primary)) OverlayEditor.Open(); // closes this window first
            by -= 34f;
            if (GUI.Button(new Rect(sx, by - 4f, bw, 30f), Loc.T("모드 창 (UMM)"), _ghost))
            {
                Close();
                UnityModManagerNet.UnityModManager.UI.Instance?.ToggleWindow(true);
            }
            string[] demos = { Loc.T("실패 카드"), Loc.T("등장") };
            float hw = (bw - 6f) / 2f;
            by -= 14f + 30f;
            for (int i = 0; i < demos.Length; i++)
            {
                var r = new Rect(sx + (i % 2) * (hw + 6f), by + (i / 2) * 30f, hw, 26f);
                if (!GUI.Button(r, demos[i], _small)) continue;
                Overlay o = Overlay.Instance;
                if (!o) continue;
                if (i == 0) o.PreviewResult(false);
                else o.PlayIntro();
            }
            GUI.Label(new Rect(sx + 4f, by - 22f, bw, 18f), Loc.T("실시간 미리보기"), _caption);
            Brand.Fill(new Rect(win.x + SideW, win.y + HeadH + 12f, 1f, win.height - HeadH - 24f), new Color(1f, 1f, 1f, 0.07f));

            // page: title + the same page as the UMM window, sliding in when switched
            float pu = Brand.OutCubic((now - _pageAt) / 0.26f);
            float cx = win.x + SideW + Gap + 6f, cw = win.xMax - cx - Gap;
            float px = cx + (1f - pu) * (_page > _prevPage ? 26f : -26f);
            Color pc = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, a * Mathf.Lerp(0.2f, 1f, pu));
            GUI.Label(new Rect(px, win.y + HeadH + 10f, cw, 30f), pages[_page], _title);
            GUI.Label(new Rect(px, win.y + HeadH + 40f, cw, 20f), Settings.PageSubs[_page], _sub);
            float top = win.y + HeadH + 68f;
            Ui.FlowWidth = cw - 60f;
            GUILayout.BeginArea(new Rect(px, top, cw, win.yMax - top - 10f));
            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            GUILayout.BeginVertical(GUILayout.Width(cw - 22f));
            bool changed = Main.Settings.DrawPage(_page - 1);
            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            if (changed) Overlay.Instance?.ApplySettings();
            GUI.color = pc;

            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && !Hotkeys.Capturing)
            {
                Close();
                e.Use();
            }

            GUI.color = oldC;
            GUI.matrix = oldM;
        }

        private void InitStyles()
        {
            if (_brand != null && _brand.font == Ui.Brand.font) return;
            _wordPlain = Regex.Replace(Brand.Wordmark, "<[^>]+>", "");
            _brand = new GUIStyle(Ui.Brand) { richText = true, fontSize = 21, fontStyle = FontStyle.Normal, margin = new RectOffset() };
            _brandShadow = new GUIStyle(_brand) { richText = false };
            _brandShadow.normal.textColor = new Color(0f, 0f, 0f, 0.55f);
            _caption = new GUIStyle(Ui.Sub) { fontSize = 12, wordWrap = false };
            _nav = new GUIStyle(Ui.RailItem) { alignment = TextAnchor.MiddleLeft, fontSize = 15, padding = new RectOffset(14, 8, 0, 0) };
            _nav.normal.textColor = new Color(0.78f, 0.78f, 0.84f);
            _navOn = new GUIStyle(Ui.RailOn) { alignment = TextAnchor.MiddleLeft, fontSize = 15, padding = new RectOffset(14, 8, 0, 0) };
            _navBg = new GUIStyle { border = _navOn.border };
            _navBg.normal.background = _navOn.normal.background;
            _navSel = new GUIStyle(_nav);
            _navSel.normal.textColor = _navSel.hover.textColor = Color.white;
            _navSel.normal.background = _navSel.hover.background = null;
            _title = new GUIStyle(Ui.PageTitle) { fontSize = 25, margin = new RectOffset() };
            _sub = new GUIStyle(Ui.PageSub) { fontSize = 13, wordWrap = false, margin = new RectOffset() };
            _small = new GUIStyle(Ui.Ghost) { fontSize = 13, padding = new RectOffset(), margin = new RectOffset() };
            _primary = new GUIStyle(Ui.Primary) { fontSize = 15, padding = new RectOffset(), margin = new RectOffset() };
            _ghost = new GUIStyle(Ui.Ghost) { fontSize = 14, padding = new RectOffset(), margin = new RectOffset() };
            _close = new GUIStyle(Ui.Ghost) { fontSize = 15, padding = new RectOffset(), margin = new RectOffset() };
        }
    }
}
