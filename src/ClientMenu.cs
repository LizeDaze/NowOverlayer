using UnityEngine;

namespace NowOverlayer
{
    // The ADOFAIOverlayer client menu (Ctrl+Shift+M by default, or from the main menu card / the UMM window): a
    // full-screen menu in the style of game clients. Left: our icon and the pages; middle: the page itself (the
    // same pages as the UMM window); right: kept see-through so the real overlay shows there as a live preview, with
    // buttons to play the result screens and effects. The level is paused and the game takes no input while it is open.
    //
    // Motion: the panels spring in from the left (iOS-style), the page fades up, and switching pages slides the new one
    // in from the side.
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

        private const float RailW = 250f, PageW = 780f, Pad = 34f;

        private static int _page, _prevPage;
        private static float _openAt, _closeAt = -1f, _pageAt = -10f;
        private static Vector2 _scroll;
        private GUIStyle _brand, _nav, _navOn, _title, _sub, _caption;

        // glassmorphism: the game behind, blurred in colour, shown only inside the panel (the rest stays sharp)
        private static Texture2D _frost;
        private static bool _grabbing;

        public static void Open(int page)
        {
            _page = Mathf.Clamp(page, 0, Settings.Pages.Length - 1);
            _scroll = Vector2.zero;
            if (Active && _closeAt < 0f) return;
            Active = true;
            _openAt = Time.unscaledTime;
            _closeAt = -1f;
            _pageAt = -10f;
            GrabFrost();
            EditorScene.Enter();
        }

        private static void GrabFrost()
        {
            Overlay o = Overlay.Instance;
            if (!o || _grabbing) return;
            _grabbing = true;
            o.StartCoroutine(o.GrabScreen(tex =>
            {
                _grabbing = false;
                try
                {
                    if (tex && Active)
                    {
                        if (_frost) Destroy(_frost);
                        _frost = ResultCard.BackdropOf(tex, 0.8f, false);
                    }
                }
                catch (System.Exception e)
                {
                    Main.LogError("Settings menu backdrop failed", e);
                }
                if (tex) Destroy(tex);
            }));
        }

        public static void Close()
        {
            if (!Active || _closeAt >= 0f) return;
            _closeAt = Time.unscaledTime;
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
            if (_closeAt >= 0f && Time.unscaledTime - _closeAt > 0.3f)
            {
                Active = false;
                _closeAt = -1f;
                Settings.StopCapture();
                EditorScene.Leave();
                if (_frost) Destroy(_frost);
                _frost = null;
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
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            Color oldC = GUI.color;

            float now = Time.unscaledTime, t = now - _openAt;
            float leave = _closeAt < 0f ? 0f : Brand.OutCubic((now - _closeAt) / 0.28f);
            float a = Brand.OutCubic(t / 0.3f) * (1f - leave);
            float slide = -(RailW + PageW) * (1f - Brand.Spring(t, 1.4f, 8.5f)) - 80f * leave;
            GUI.color = new Color(1f, 1f, 1f, a);

            // backdrop: frosted glass behind the panels (the game blurred, darkened enough to read on), the game left
            // sharp with only a light dim over the preview side
            float panelW = RailW + PageW + Pad;
            var panel = new Rect(slide, 0f, panelW, sh);
            Brand.Fill(new Rect(0f, 0f, sw, sh), new Color(0f, 0f, 0f, 0.1f));
            if (_frost)
                GUI.DrawTextureWithTexCoords(panel, _frost, new Rect(slide / sw, 0f, panelW / sw, 1f));
            Brand.Fill(panel, _frost ? new Color(0.03f, 0.03f, 0.045f, 0.58f) : new Color(0.035f, 0.035f, 0.05f, 0.92f));
            Brand.Fill(panel, new Color(1f, 1f, 1f, 0.035f));
            Brand.Fill(new Rect(slide, 0f, panelW, 1f), new Color(1f, 1f, 1f, 0.18f));
            Brand.Fill(new Rect(slide + panelW - 1f, 0f, 1f, sh), new Color(1f, 1f, 1f, 0.22f));
            Brand.Fill(new Rect(slide + RailW - 6f, 24f, 1f, sh - 48f), new Color(1f, 1f, 1f, 0.08f));
            Brand.GlowAt(new Vector2(slide + 120f, 60f), 260f, new Color(1f, 0.28f, 0.34f, 0.16f));
            Brand.GlowAt(new Vector2(slide + panelW - 160f, sh - 80f), 300f, new Color(0.3f, 0.5f, 1f, 0.08f));

            // rail: logo, name, pages, actions
            float rx = slide + 24f;
            Brand.DrawIcon(new Rect(rx, 30f, 64f, 64f), now);
            GUI.Label(new Rect(rx, 104f, RailW - 48f, 30f), Brand.Wordmark, _brand);
            GUI.Label(new Rect(rx, 132f, RailW - 48f, 20f), "v" + Main.Mod.Info.Version, _caption);
            string[] pages = Settings.Pages;
            for (int i = 0; i < pages.Length; i++)
            {
                float u = t - 0.08f - i * 0.025f;
                float dx = -30f * (1f - Brand.Spring(u, 1.8f, 9f));
                Color c = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, a * Mathf.Clamp01(u * 5f));
                if (GUI.Button(new Rect(rx + dx, 180f + i * 44f, RailW - 48f, 38f), pages[i], i == _page ? _navOn : _nav) && i != _page)
                {
                    _prevPage = _page;
                    _page = i;
                    _pageAt = now;
                    _scroll = Vector2.zero;
                    Settings.StopCapture();
                }
                GUI.color = c;
            }
            if (GUI.Button(new Rect(rx, sh - 182f, RailW - 48f, 38f), Loc.T("모드 창 (UMM)"), Ui.Secondary))
            {
                Close();
                UnityModManagerNet.UnityModManager.UI.Instance?.ToggleWindow(true);
            }
            if (GUI.Button(new Rect(rx, sh - 132f, RailW - 48f, 44f), Loc.T("화면 편집"), Ui.Primary))
            {
                Close();
                OverlayEditor.Open();
            }
            if (GUI.Button(new Rect(rx, sh - 80f, RailW - 48f, 38f), Loc.T("닫기  (Esc)"), Ui.Ghost)) Close();

            // page: title + the same page as the UMM window, sliding in when switched
            float pu = Brand.OutCubic((now - _pageAt) / 0.32f);
            float px = slide + RailW + Pad + (1f - pu) * (_page > _prevPage ? 40f : -40f);
            float pageIn = Brand.OutCubic((t - 0.12f) / 0.35f);
            Color pc = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, a * pageIn * Mathf.Lerp(0.3f, 1f, pu));
            GUI.Label(new Rect(px, 34f + 14f * (1f - pageIn), PageW - Pad, 50f), pages[_page], _title);
            GUI.Label(new Rect(px, 86f, PageW - Pad, 24f), Settings.PageSubs[_page], _sub);
            Ui.FlowWidth = PageW - Pad - 90f;
            GUILayout.BeginArea(new Rect(px, 124f, PageW - Pad, sh - 150f));
            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            GUILayout.BeginVertical(GUILayout.Width(PageW - Pad - 24f));
            bool changed = Main.Settings.DrawPage(_page - 1);
            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            if (changed) Overlay.Instance?.ApplySettings();
            GUI.color = pc;

            // preview side
            float vx = slide + panelW + 40f, vw = sw - (slide + panelW) - 80f;
            if (vw > 260f)
            {
                GUI.Label(new Rect(vx, 34f, vw, 30f), Loc.T("실시간 미리보기"), _brand);
                GUI.Label(new Rect(vx, 64f, vw, 22f), Loc.T("바꾼 설정이 뒤쪽 화면에 바로 보여요"), _caption);
                string[] demos = { Loc.T("클리어 결과"), Loc.T("실패 결과"), Loc.T("등장 애니메이션"), Loc.T("콤보 효과") };
                float bw = Mathf.Min(170f, (vw - 30f) / 2f);
                for (int i = 0; i < demos.Length; i++)
                {
                    var r = new Rect(vx + (i % 2) * (bw + 10f), 98f + (i / 2) * 46f, bw, 38f);
                    if (!GUI.Button(r, demos[i], Ui.Secondary)) continue;
                    Overlay o = Overlay.Instance;
                    if (!o) continue;
                    if (i == 0) o.PreviewResult(true);
                    else if (i == 1) o.PreviewResult(false);
                    else if (i == 2) o.PlayIntro();
                    else o.PreviewMilestone();
                }
            }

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
            if (_brand != null) return;
            _brand = new GUIStyle(Ui.Brand) { richText = true, fontSize = 18 };
            _caption = new GUIStyle(Ui.Sub) { fontSize = 13 };
            _nav = new GUIStyle(Ui.RailItem) { alignment = TextAnchor.MiddleLeft, fontSize = 16 };
            _navOn = new GUIStyle(Ui.RailOn) { alignment = TextAnchor.MiddleLeft, fontSize = 16 };
            _title = new GUIStyle(Ui.PageTitle) { fontSize = 34 };
            _sub = new GUIStyle(Ui.PageSub) { fontSize = 15 };
        }
    }
}
