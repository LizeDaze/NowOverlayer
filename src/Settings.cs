using System.Collections.Generic;
using UnityEngine;
using UnityModManagerNet;

namespace NowOverlayer
{
    public partial class Settings : UnityModManager.ModSettings
    {
        // Left empty here: XmlSerializer appends to an existing list, so defaults are filled in after Load.
        public List<ElementConfig> Elements = new List<ElementConfig>();
        public float Size = 0.8f;
        public AnimType Anim = AnimType.DropDown;
        public float AnimDuration = 1.13f;
        public float AnimStagger = 0f;

        public bool Magnet = true;
        public bool MagnetScreen = true;
        public bool MagnetElements = true;
        public bool MagnetSpacing = true;
        public float MagnetRange = 8f;   // screen px
        public float MagnetMargin = 16f; // reference px from the screen edge

        public bool ResultOnDeath = true;
        public float ResultSeconds = 6f; // 0 = until the next attempt
        public float ResultScale = 1f;
        public float FailCardDelay;           // seconds after a death before the card flies in

        public bool BoostPriority = true;     // game process at AboveNormal priority (Performance.cs)
        public bool HideUmmOnStart;           // no longer used (UMM opens at launch as UMM itself decides)
        public float ClientScale = 1f;        // size of the quick menu (QuickMenu.cs)
        public Hotkey HkQuick = new Hotkey(KeyCode.N, true, false, true); // quick menu (QuickMenu.cs)
        public Hotkey HkMenu = new Hotkey(KeyCode.M, true, true); // client menu (ClientMenu.cs)

        public bool ReplayRecord = true;      // record every attempt (saved on death / clear)
        public bool ReplayWeb = true;         // with the web page items' frames
        public bool ReplayCam = true;         // with the webcam items' pictures (ReplayAv.cs)
        public bool ReplayMic;                // with the microphone (ReplayAv.cs)
        public string ReplayMicDevice = "";   // "" = Windows' default microphone
        public float ReplayMicVolume = 1f;
        public float ReplayMicGain = 1f;      // recording boost (1 = as the microphone gives it)
        public float ReplayMicOffset;         // seconds the microphone hears late; replays play it this much earlier (MicSync)
        public bool Replay60;                 // webcam / chat kept at up to 60 frames a second instead of 30
        public int ExportHeight = 1080;       // replay videos (ReplayExport.cs): 2160, 1440, 1080 or 720
        public int ExportFps = 60;            // 120, 60 or 30
        public bool ExportFade = true;        // fade in and out
        public bool ExportCam = true;         // with the recorded webcam
        public bool ExportMic = true;         // with the recorded microphone
        public int ReplayKeep = 30;           // newest replays kept (pinned ones not counted)

        public string FontPath = "";

        public int ThemeMode;               // Theme.Off / Numbers / Words / All
        public string ThemeColor = "FF4757";
        public bool GuideDismissed;
        public bool FontAll = true;         // picking an overlay font also clears every item's own font
        public bool SimpleMode = true;      // UMM window shows the one-page 간편 설정 instead of every tab

        public List<Preset> Presets = new List<Preset>();
        public string ActivePreset = "";

        public bool CaptureOnClear = true;
        public bool CaptureOnDeath;
        public bool CaptureOnlyRecords;
        public float CaptureDelay = 0.8f;
        public string CaptureFolder = "";

        public bool DiscordEnabled;
        public string DiscordAppId = "";
        public string DiscordDetails = "{Artist} - {Title}";
        public string DiscordState = "{Progress} · XAcc {XAcc}";
        public string DiscordIdle = Loc.T("메뉴에서 쉬는 중");
        public string DiscordImage = "";

        public bool ObsEnabled;
        public string ObsHost = "127.0.0.1";
        public int ObsPort = 4455;
        public string ObsPassword = "";
        // scene switches / replay-buffer saves only: the mod no longer starts or stops OBS recordings
        public ObsAction ObsOnStart = new ObsAction();
        public ObsAction ObsOnClear = new ObsAction();
        public ObsAction ObsOnDeath = new ObsAction();

        public Hotkey HkToggle = new Hotkey(KeyCode.O, true, true);
        public Hotkey HkEditor = new Hotkey(KeyCode.N, true, true);
        public Hotkey HkNextPreset = new Hotkey(KeyCode.RightArrow, true, true);
        public Hotkey HkPrevPreset = new Hotkey(KeyCode.LeftArrow, true, true);
        public Hotkey HkCloseResult = new Hotkey();
        public Hotkey HkReplayIntro = new Hotkey();
        public bool PresetCtrl = true, PresetShift = true, PresetAlt;
        public bool OverlayHidden;
        public bool AutoUpdate = true;        // fetch new releases from GitHub at startup (applied to the running game, HotSwap)
        public bool HideGameTitle = true;    // the game's own big level caption in custom levels
        public bool DiscordReplaceGame = true; // stop the game's own Discord presence while ours is on

        public int LayoutVersion;
        private const int CurrentLayout = 9;

        private static int _tab;

        public override void Save(UnityModManager.ModEntry modEntry) => Save(this, modEntry);

        public static Settings Load(UnityModManager.ModEntry mod)
        {
            var s = Load<Settings>(mod);
            if (s.Elements == null || s.Elements.Count == 0) s.Elements = ElementConfig.Defaults();
            if (s.LayoutVersion < 2) s.TightenStatusLines();
            // 1.39: the quick menu moved to Ctrl+Alt+N, so 1.38's move of the screen editor to Ctrl+Shift+E is undone
            if (s.LayoutVersion == 5)
            {
                if (s.HkEditor != null && s.HkEditor.Key == KeyCode.E && s.HkEditor.Ctrl && s.HkEditor.Shift && !s.HkEditor.Alt)
                    s.HkEditor = new Hotkey(KeyCode.N, true, true);
                if (s.HkQuick != null && s.HkQuick.Key == KeyCode.N && s.HkQuick.Ctrl && s.HkQuick.Shift && !s.HkQuick.Alt)
                    s.HkQuick = new Hotkey(KeyCode.N, true, false, true);
            }
            // 1.46: the settings window opens with Ctrl+Alt+N (the mod's name says so), whatever the key was before
            if (s.LayoutVersion < 7) s.HkQuick = new Hotkey(KeyCode.N, true, false, true);
            if (s.LayoutVersion < 8) QuickMenu.RestoreUmmOnStart(); // older versions switched UMM's own "show on start" off
            // 1.48: song titles follow the level's color; one the user already colored keeps that color
            if (s.LayoutVersion < 9)
                foreach (ElementConfig c in s.Elements)
                    if (c.Type == ElementType.SongInfo && !string.Equals(c.Color, "FFFFFF", System.StringComparison.OrdinalIgnoreCase)) c.LevelColor = false;
            s.LayoutVersion = CurrentLayout;
            return s;
        }

        // Layout 2: the top-left status lines (Progress, XAccuracy, music time, TimingScale) step 28 instead of 35,
        // stacked under the first one and aligned to its X.
        private void TightenStatusLines()
        {
            var lines = Elements.FindAll(c =>
                (c.Type == ElementType.Progress || c.Type == ElementType.XAccuracy ||
                 c.Type == ElementType.MusicTime || c.Type == ElementType.TimingScale) &&
                c.AnchorX == 0f && c.AnchorY == 1f);
            if (lines.Count < 2) return;
            lines.Sort((a, b) => b.Y.CompareTo(a.Y));
            float x = lines[0].X, y = lines[0].Y;
            foreach (ElementConfig c in lines)
            {
                c.X = x;
                c.Y = y;
                y -= ElementConfig.LineStep;
            }
        }

        // UMM window (Ctrl+F10).
        // The UMM window's page for this mod: no settings here, only where they are.
        public void DrawUmmNotice()
        {
            GUILayout.Label(Loc.T("설정은 게임 화면에서 ") + HkQuick.Label() + Loc.T(" 를 눌러 열어요."));
        }

        public void Draw()
        {
            Ui.Init();
            bool changed = false;
            // narrower than 800 on small screens so the UMM window never runs off the edge
            float winW = Mathf.Clamp(Screen.width - 120f, 600f, 800f), contentW = winW - 178f;
            Ui.FlowWidth = contentW - 50f - 40f; // content and card padding
            GUILayout.BeginVertical(Ui.Window, GUILayout.Width(winW));
            GUILayout.BeginHorizontal();

            // side rail: wordmark, numbered pages, edit button at the bottom
            GUILayout.BeginVertical(Ui.Rail, GUILayout.Width(178), GUILayout.ExpandHeight(true));
            GUILayout.Label(Brand.Wordmark, Ui.Brand);
            GUILayout.Label("v" + Main.Mod.Info.Version, _verStyle ?? (_verStyle = new GUIStyle(Ui.Sub) { margin = new RectOffset(6, 0, 0, 0) }));
            GUILayout.Space(18);
            if (SimpleMode)
            {
                int one = 0;
                Ui.RailNav(ref one, SimpleTabName);
            }
            else Ui.RailNav(ref _tab, TabNames);
            if (SimpleMode || _tab != 6)
            {
                _capture = -1;
                Hotkeys.Capturing = false;
            }
            GUILayout.FlexibleSpace();
            GUILayout.Space(16);
            if (GUILayout.Button(Loc.T("클라이언트 메뉴"), Ui.Secondary, GUILayout.Height(38))) ClientMenu.Open(SimpleMode ? 0 : _tab + 1);
            GUILayout.Label(HkQuick.Label(), _hintStyle ?? (_hintStyle = new GUIStyle(Ui.Sub) { alignment = TextAnchor.MiddleCenter }));
            GUILayout.Space(6);
            if (GUILayout.Button(Loc.T("화면 편집"), Ui.Primary, GUILayout.Height(42))) OverlayEditor.Open();
            GUILayout.Label(HkEditor.Label(), _hintStyle ?? (_hintStyle = new GUIStyle(Ui.Sub) { alignment = TextAnchor.MiddleCenter }));
            GUILayout.Space(8);
            if (GUILayout.Button(SimpleMode ? Loc.T("자세한 설정 보기") : Loc.T("간편 설정으로"), Ui.Ghost, GUILayout.Height(32)))
            {
                SimpleMode = !SimpleMode;
                Save(Main.Mod);
            }
            GUILayout.EndVertical();

            // content: big page title + one-line description, then the page
            GUILayout.BeginVertical(_contentStyle ?? (_contentStyle = new GUIStyle { padding = new RectOffset(26, 24, 22, 18) }), GUILayout.Width(contentW), GUILayout.MaxWidth(contentW));
            GUILayout.Label(SimpleMode ? SimpleTabName[0] : TabNames[_tab], Ui.PageTitle);
            GUILayout.Label(SimpleMode ? Loc.T("다섯 가지만 정하면 끝나요. 더 많은 설정은 왼쪽 아래 [자세한 설정 보기]에 있어요.") : TabSubs[_tab], Ui.PageSub);

            changed |= DrawPage(SimpleMode ? -1 : _tab);

            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            DrawStatusBar();
            GUILayout.EndVertical();

            if (changed) Overlay.Instance?.ApplySettings();
        }

        private static string[] SimpleTabName => new[] { Loc.T("간편 설정") };
        private const string SimpleSub = "다섯 가지만 정하면 끝나요";

        // One settings page (-1 = 간편 설정, else a TabNames index); shared by the UMM window and the client menu.
        public bool DrawPage(int tab)
        {
            switch (tab)
            {
                case -1: return DrawSimple();
                case 0: return DrawGeneral();
                case 1: return DrawTheme();
                case 2: return DrawFonts();
                case 3: return DrawAnimation(Mathf.Clamp((int)((Ui.FlowWidth + 8f) / 176f), 1, 3), 168f);
                case 4: return DrawEffects();
                case 5:
                    DrawPresets();
                    return false;
                case 6: return DrawHotkeys();
                case 7: return DrawObs();
                case 8: return DrawReplays();
            }
            return false;
        }

        // The client menu's pages: 간편 설정 first, then every tab.
        // built on first use: TabNames / TabSubs are declared further down and would still be null here
        private static string[] _pages, _pageSubs;
        public static string[] Pages => _pages ?? (_pages = Concat(SimpleTabName, TabNames));
        public static string[] PageSubs => _pageSubs ?? (_pageSubs = Concat(new[] { SimpleSub }, TabSubs));

        private static string[] Concat(string[] a, string[] b)
        {
            var r = new string[a.Length + b.Length];
            a.CopyTo(r, 0);
            b.CopyTo(r, a.Length);
            return r;
        }

        public static void StopCapture()
        {
            _capture = -1;
            Hotkeys.Capturing = false;
        }

        private static string[] TabNames => new[] { Loc.T("일반"), Loc.T("색 테마"), Loc.T("글꼴"), Loc.T("애니메이션"), Loc.T("효과"), Loc.T("프리셋"), Loc.T("단축키"), Loc.T("연동"), Loc.T("리플레이") };

        private static readonly string[] TabSubs =
        {
            Loc.T("무엇을 화면에 띄울지 켜고 끄는 곳이에요"),
            Loc.T("오버레이 전체 색을 한 번에 바꾸고, 콤보 모양을 골라요"),
            Loc.T("오버레이의 모든 글자를 한 글꼴로 바꿔요"),
            Loc.T("레벨을 시작할 때 오버레이가 나타나는 모습이에요"),
            Loc.T("콤보 축하 효과 · 결과 화면 · 자동 캡처"),
            Loc.T("지금 배치를 저장해 두고 언제든 다시 불러와요"),
            Loc.T("자주 쓰는 기능을 키 하나로 실행해요"),
            Loc.T("디스코드 상태 표시 · OBS 장면 전환과 녹화"),
            Loc.T("지난 판을 그대로 다시 보고, 그때 채팅창도 같이 봐요")
        };

        private static GUIStyle _verStyle, _hintStyle, _contentStyle;

        // Bottom strip under a hairline: what is live right now.
        private void DrawStatusBar()
        {
            Rect line = GUILayoutUtility.GetRect(1, 1, GUILayout.ExpandWidth(true));
            Ui.DrawRect(line, Ui.CardStroke);
            GUILayout.BeginHorizontal(Ui.StatusBar);
            Ui.StatusDot(OverlayHidden ? Loc.T("오버레이 숨김") : Loc.T("오버레이 켜짐"), OverlayHidden ? Ui.FaintColor : Ui.Good);
            if (!string.IsNullOrEmpty(ActivePreset)) Ui.StatusDot(Loc.T("프리셋 ") + ActivePreset, Ui.AccentText);
            if (ObsEnabled) Ui.StatusDot("OBS " + (Obs.Connected ? Loc.T("연결됨") : Loc.T("끊김")), Obs.Connected ? Ui.Good : Ui.FaintColor);
            if (DiscordEnabled) Ui.StatusDot(Loc.T("디스코드 ") + (Discord.Status.StartsWith("연결됨") ? Loc.T("연결됨") : Loc.T("대기")), Discord.Status.StartsWith("연결됨") ? Ui.Good : Ui.FaintColor);
            GUILayout.FlexibleSpace();
            GUILayout.Label(Loc.T("Ctrl+F10 으로 닫기"), Ui.StatusText);
            GUILayout.EndHorizontal();
        }

        private bool DrawGeneral()
        {
            bool changed = false;
            if (!GuideDismissed)
            {
                Ui.Section(Loc.T("처음이라면 이렇게 해 보세요"));
                GUILayout.Label(Loc.T("1.  아래 [표시 항목]에서 화면에 띄울 것만 켜요."), Ui.Body);
                GUILayout.Label(Loc.T("2.  왼쪽 아래 [화면 편집]을 누르면 게임이 멈추고, 항목을 끌어서 옮기거나 크기를 바꿀 수 있어요. Esc로 나와요."), Ui.Body);
                GUILayout.Label(Loc.T("3.  [색 테마]에서 색을, [글꼴]에서 글꼴을 한 번에 바꿔요."), Ui.Body);
                GUILayout.Label(Loc.T("4.  마음에 들면 [프리셋]에 저장해 두세요. 언제든 되돌릴 수 있어요."), Ui.Body);
                GUILayout.Space(6);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(Loc.T("화면 편집 열기"), Ui.Primary, GUILayout.Height(36))) OverlayEditor.Open();
                if (GUILayout.Button(Loc.T("색 테마로 가기"), Ui.Secondary, GUILayout.Height(36))) _tab = 1;
                if (GUILayout.Button(Loc.T("알겠어요, 닫기"), Ui.Ghost, GUILayout.Height(36)))
                {
                    GuideDismissed = true;
                    Save(Main.Mod);
                }
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
            }

            Ui.Section(Loc.T("표시 항목"));
            GUILayout.Label(Loc.T("켜 둔 항목만 플레이 중에 보여요. 위치 · 색 · 크기는 [화면 편집]에서 바꿔요."), Ui.Sub);
            GUILayout.Space(4);
            foreach (ElementConfig c in Elements)
            {
                string sub = c.Type == ElementType.CustomText ? c.Template : c.Type == ElementType.Web ? c.Url : ElementConfig.Description(c.Type);
                if (sub == ElementConfig.DisplayName(c.Type)) sub = null;
                bool on = Ui.Switch(ElementConfig.DisplayName(c.Type), c.Visible, sub);
                if (on != c.Visible)
                {
                    c.Visible = on;
                    changed = true;
                }
            }
            GUILayout.EndVertical();

            Ui.Section(Loc.T("화면"));
            bool hide = Ui.Switch(Loc.T("플레이 중 오버레이 숨기기"), OverlayHidden, Loc.T("단축키 ") + HkToggle.Label());
            if (hide != OverlayHidden)
            {
                OverlayHidden = hide;
                changed = true;
            }
            bool title = Ui.Switch(Loc.T("게임 기본 곡 제목 숨기기"), HideGameTitle, Loc.T("곡 정보 항목(또는 {Title}·{Artist}가 든 사용자 텍스트)이 켜져 있으면, 게임이 크게 띄우는 \"작곡가 - 곡\"을 숨겨요"));
            if (title != HideGameTitle)
            {
                HideGameTitle = title;
                changed = true;
            }
            Ui.Divider();
            float size = Ui.Slider(Loc.T("모든 항목 배율"), Size, 0.5f, 2f);
            if (Mathf.Abs(size - Size) > 0.001f)
            {
                Size = Mathf.Round(size * 100f) / 100f;
                changed = true;
            }
            GUILayout.EndVertical();

            Ui.Section(Loc.T("기록"));
            GUILayout.Label(Loc.T("시도 횟수 · ") + PlayCount.Status, Ui.Sub);
            GUILayout.EndVertical();

            Ui.Section(Loc.T("설정 창"));
            GUILayout.Label(HkQuick.Label() + Loc.T(" 로 열어요 (단축키 탭에서 바꿀 수 있어요)"), Ui.Sub);
            float menuSize = Ui.Slider(Loc.T("메뉴 크기"), ClientScale, 0.7f, 1.4f);
            if (Mathf.Abs(menuSize - ClientScale) > 0.004f)
            {
                ClientScale = Mathf.Round(menuSize * 100f) / 100f;
                Save(Main.Mod);
            }
            GUILayout.EndVertical();

            Ui.Section(Loc.T("성능"));
            bool boost = Ui.Switch(Loc.T("게임 우선순위 높이기"), BoostPriority, Loc.T("다른 프로그램보다 게임에 CPU를 먼저 줘서 프레임이 덜 흔들려요 (보통보다 한 단계 위)"));
            if (boost != BoostPriority)
            {
                BoostPriority = boost;
                Performance.Apply();
                Save(Main.Mod);
            }
            GUILayout.Label(Loc.T("오버레이는 화면 주사율 이상으로 다시 그리지 않고, 안 보이는 채팅창은 1분 뒤 꺼져요."), Ui.Sub);
            GUILayout.EndVertical();

            Ui.Section(Loc.T("업데이트"));
            if (GuideDismissed && GUILayout.Button(Loc.T("처음 안내 다시 보기"), Ui.Ghost)) GuideDismissed = false;
            bool auto = Ui.Switch(Loc.T("자동 업데이트"), AutoUpdate, Loc.T("게임 중에도 2분마다 새 버전을 찾아서, 게임을 끄지 않고 바로 적용해요 (플레이 중이면 레벨에서 나갈 때)"));
            if (auto != AutoUpdate)
            {
                AutoUpdate = auto;
                Save(Main.Mod);
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label(Updater.Status, Ui.Sub);
            GUILayout.FlexibleSpace();
            GUI.enabled = !Updater.Busy;
            if (GUILayout.Button(Loc.T("지금 확인"), Ui.Ghost, GUILayout.Width(90))) Updater.Check(true);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            return changed;
        }

        // Shared by the UMM tab and the in-game editor panel.
        public bool DrawAnimation(int columns, float thumbWidth)
        {
            bool changed = false;
            Ui.Section(Loc.T("등장 방식"));
            GUILayout.Label(Loc.T("플레이를 시작할 때 오버레이가 나타나는 모습이에요. 항목별로 다르게 하려면 화면 편집 → 속성에서 바꿔요."), Ui.Sub);
            GUILayout.Space(8);
            AnimType? picked = NowOverlayer.Anim.Grid(Anim, AnimDuration, columns, thumbWidth);
            if (picked.HasValue && picked.Value != Anim)
            {
                Anim = picked.Value;
                changed = true;
                Overlay.Instance?.PreviewIntro();
            }
            GUILayout.EndVertical();

            Ui.Section(Loc.T("타이밍"));
            float dur = Ui.Slider(Loc.T("길이 (초)"), AnimDuration, 0.15f, 2f);
            if (Mathf.Abs(dur - AnimDuration) > 0.001f)
            {
                AnimDuration = Mathf.Round(dur * 100f) / 100f;
                changed = true;
            }
            float stagger = Ui.Slider(Loc.T("항목 사이 간격 (초)"), AnimStagger, 0f, 0.3f);
            if (Mathf.Abs(stagger - AnimStagger) > 0.001f)
            {
                AnimStagger = Mathf.Round(stagger * 100f) / 100f;
                changed = true;
            }
            GUILayout.Space(6);
            if (GUILayout.Button(Loc.T("▶  게임 화면에서 미리보기"), Ui.Secondary, GUILayout.Height(42)))
            {
                Overlay.Instance?.PreviewIntro();
            }
            GUILayout.EndVertical();
            return changed;
        }
    }
}
