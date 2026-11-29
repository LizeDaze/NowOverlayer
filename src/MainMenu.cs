using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace NowOverlayer
{
    // A full-screen menu in place of the game's main menu (scnLevelSelect), laid out like a game client's title
    // screen: the main menu itself as a blurred grey backdrop, our icon and name in the middle, a column of buttons
    // (official levels by world, custom levels, the editor, and an accent "continue"), small buttons top right
    // (calibration, replays, settings, screen edit, the mod window), recent replays bottom right, quit at the bottom.
    // "원래 메인 화면" puts the game's own main menu back until the next visit. The game takes no input while it is up
    // (EditorScene.Blocking).
    public class MainMenu : ClientScreen
    {
        public static bool Active => _instance && _instance.IsOpen;

        private static MainMenu _instance;
        private const float SettleTime = 1f; // the main menu is still fading in from black right after the scene loads

        // Layout from the user's UI Studio design (1920x1080 studio pixels / 1.25 = canvas units, from the centre).
        private static readonly Vector2 HeadPos = new Vector2(-35.2f, 161.6f);
        private const float HeadScale = 1.52f;
        private static readonly float[] ColumnY = { 54.4f, -17.6f, -89.6f, -163.2f }; // official, custom, editor, continue

        private float _openWhen = -1f;
        private bool _dismissed;
        private Icon _icon;
        private RectTransform _head, _column, _list, _listItems;
        private TextMeshProUGUI _listTitle, _continueLabel;
        private readonly List<Button> _listButtons = new List<Button>();
        private string _world; // null: the world list
        private float _listAt = -10f;

        private void Awake()
        {
            _instance = this;
            BuildCanvas("MainMenu", 30000);
            BuildLayout();
        }

        private void BuildLayout()
        {
            _head = Place(ElementView.NewRect("Head", Root), 0.5f, 0.5f, HeadPos, 700f, 90f);
            _head.localScale = Vector3.one * HeadScale;
            _icon = new Icon(_head, 0.5f, 0.5f, new Vector2(-250f, 0f), 80f);
            TextMeshProUGUI name = Text(_head, "Name", "<color=#FF4757>ADOFAI</color>OVERLAYER", 46f, Color.white, TextAlignmentOptions.MidlineLeft, true);
            Place(name.rectTransform, 0.5f, 0.5f, new Vector2(70f, 0f), 560f, 70f);

            _column = Stretched("Column");
            string[] labels = { "공식 레벨", "커스텀 레벨", "레벨 에디터" };
            Action[] acts = { () => ShowList(null), () => Travel(Portal.CustomLevelsScene), () => Travel(Portal.EditorScene) };
            for (int i = 0; i < labels.Length; i++)
                AddButton(_column, labels[i], 0.5f, 0.5f, new Vector2(0f, ColumnY[i]), 420f, 57.6f, 0.15f + i * 0.06f, acts[i]);
            _continueLabel = AddButton(_column, "계속하기", 0.5f, 0.5f, new Vector2(0f, ColumnY[3]), 420f, 57.6f, 0.33f,
                () => Travel(Portal.LastLevelPlayed), true).Label;

            // top right
            string[] tops = { "보정", "리플레이", "오버레이 설정", "화면 편집", "모드 창" };
            Action[] topActs =
            {
                () => Travel(Portal.CalibrationScene), () => CloseScreen(() => ClientMenu.Open(ClientMenu.ReplayPage)),
                () => CloseScreen(() => ClientMenu.Open(0)), () => CloseScreen(OverlayEditor.Open), () => CloseScreen(OpenModWindow)
            };
            float x = -24f;
            for (int i = tops.Length - 1; i >= 0; i--)
            {
                float w = 34f + tops[i].Length * 15f;
                AddButton(Root, tops[i], 1f, 1f, new Vector2(x - w / 2f, -44f), w, 40f, 0.3f + i * 0.04f, topActs[i], false, 15f);
                x -= w + 10f;
            }

            // bottom
            Button quit = AddButton(Root, "게임 종료", 0.5f, 0f, new Vector2(0f, 96f), 220f, 46f, 0.45f, () => CloseScreen(Application.Quit), false, 17f);
            quit.Label.color = AccentA;
            AddButton(Root, "원래 메인 화면  (Esc)", 0.5f, 0.5f, new Vector2(0f, -280f), 220f, 44.8f, 0.5f, Dismiss, false, 15.8f);
            TextMeshProUGUI version = Text(Root, "Version", Brand.Name + " " + Main.Mod.Info.Version + "  ·  Enter 계속하기", 12.6f,
                new Color(1f, 1f, 1f, 0.6f), TextAlignmentOptions.Center);
            Place(version.rectTransform, 0.5f, 0.5f, new Vector2(0f, -386.4f), 600f, 22.4f);

            // the official level list (hidden until opened)
            _list = Stretched("List");
            Glass(Place(ElementView.NewRect("Panel", _list), 0.5f, 0.5f, new Vector2(0f, -40f), 720f, 520f));
            AddButton(_list, "‹  뒤로", 0.5f, 0.5f, new Vector2(-280f, 180f), 120f, 40f, 0f, Back, false, 15f);
            _listTitle = Text(_list, "Title", "", 20f, Color.white, TextAlignmentOptions.MidlineLeft, true);
            Place(_listTitle.rectTransform, 0.5f, 0.5f, new Vector2(60f, 180f), 440f, 40f);
            _listItems = Place(ElementView.NewRect("Items", _list), 0.5f, 0.5f, new Vector2(0f, -60f), 680f, 400f);
            _list.gameObject.SetActive(false);

            BuildRecent();
        }

        private RectTransform Stretched(string name)
        {
            RectTransform r = ElementView.NewRect(name, Root);
            Stretch(r);
            return r;
        }

        // ---- recent replays (bottom right) ----

        private const float RecentW = 291.2f;
        private static readonly bool ShowRecent = false; // hidden in the user's UI Studio design
        private RectTransform _recent;
        private readonly List<Button> _recentButtons = new List<Button>();

        private void BuildRecent()
        {
            _recent = Place(ElementView.NewRect("Recent", Root), 0.5f, 0.5f, new Vector2(615.2f, -280f), RecentW, 234.4f);
            RectTransform card = ElementView.NewRect("Card", _recent);
            Stretch(card);
            Glass(card);
            TextMeshProUGUI title = Text(_recent, "Title", "최근 리플레이", 16f, Color.white, TextAlignmentOptions.MidlineLeft, true);
            Place(title.rectTransform, 0.5f, 1f, new Vector2(0f, -26f), RecentW - 28f, 28f);
        }

        private void FillRecent()
        {
            foreach (Button b in _recentButtons)
            {
                Buttons.Remove(b);
                Destroy(b.Rt.gameObject);
            }
            _recentButtons.Clear();
            _recent.gameObject.SetActive(false);
            if (!ShowRecent) return;
            List<Replay.Info> list = Replay.List(true);
            _recent.gameObject.SetActive(list.Count > 0);
            for (int i = 0; i < Mathf.Min(3, list.Count); i++)
            {
                Replay.Info r = list[i];
                Button b = AddButton(_recent, Replay.Label(r), 0.5f, 1f, new Vector2(0f, -70f - i * 50f), RecentW - 24f, 42f, 0.55f + i * 0.05f, () =>
                {
                    string err = Replay.Arm(r);
                    Overlay.Instance?.ShowToast(err ?? "레벨을 시작하면 재생돼요 · " + r.Title);
                }, false, 13f);
                b.Label.alignment = TextAlignmentOptions.MidlineLeft;
                b.Label.margin = new Vector4(12f, 0f, 12f, 0f);
                b.Label.overflowMode = TextOverflowModes.Ellipsis;
                b.Label.fontStyle = FontStyles.Normal;
                _recentButtons.Add(b);
            }
        }

        // ---- official levels ----

        private void ShowList(string world)
        {
            _world = world;
            _listAt = Time.unscaledTime;
            foreach (Button b in _listButtons)
            {
                Buttons.Remove(b);
                Destroy(b.Rt.gameObject);
            }
            _listButtons.Clear();
            List<string> items = world == null ? new List<string>(Worlds()) : Levels(world);
            _listTitle.text = world == null ? "공식 레벨 · 월드를 골라요" : "월드 " + world;
            const int cols = 6;
            for (int i = 0; i < items.Count; i++)
            {
                string item = items[i];
                var pos = new Vector2(-280f + (i % cols) * 112f, 170f - (i / cols) * 64f);
                Action act = world == null ? (Action)(() => ShowList(item)) : () => CloseScreen(() => scrController.instance?.EnterLevel(item));
                _listButtons.Add(AddButton(_listItems, item, 0.5f, 0.5f, pos, 100f, 54f, T + 0.02f * i, act, false, 18f));
            }
            _column.gameObject.SetActive(false);
            _list.gameObject.SetActive(true);
        }

        private void Back()
        {
            if (_world != null)
            {
                ShowList(null);
                return;
            }
            _list.gameObject.SetActive(false);
            _column.gameObject.SetActive(true);
            _listAt = Time.unscaledTime;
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

        // ---- lifecycle ----

        private void OnEnable() => SceneManager.activeSceneChanged += OnScene;

        private void OnDisable() => SceneManager.activeSceneChanged -= OnScene;

        private void OnScene(Scene from, Scene to)
        {
            _dismissed = false;
            HideNow();
            _openWhen = to.name == "scnLevelSelect" ? Time.unscaledTime + SettleTime : -1f;
        }

        private void Open()
        {
            if (!Main.Settings.StartScreen || _dismissed) return;
            _openWhen = float.MaxValue; // until the next scene change
            string last = Persistence.savedCurrentLevel;
            _continueLabel.text = "계속하기" + (string.IsNullOrEmpty(last) ? "" : "   ·   " + last);
            _list.gameObject.SetActive(false);
            _column.gameObject.SetActive(true);
            FillRecent();
            OpenScreen();
        }

        private void Travel(Portal p) => CloseScreen(() => scrController.instance?.PortalTravelAction(p));

        private void Dismiss() => CloseScreen(() => _dismissed = true);

        protected override void Update()
        {
            QuietUmm();
            bool inMenu = SceneManager.GetActiveScene().name == "scnLevelSelect";
            if (_openWhen < 0f && inMenu && !IsOpen) _openWhen = Time.unscaledTime + SettleTime;
            if (!IsOpen && _openWhen >= 0f && Time.unscaledTime >= _openWhen && inMenu && !_dismissed && !ClientMenu.Active && !OverlayEditor.Active)
                Open();
            base.Update();
            if (!IsOpen || Closing) return;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (_list.gameObject.activeSelf) Back();
                else Dismiss();
            }
            else if (Input.GetKeyDown(KeyCode.Return) && _column.gameObject.activeSelf) Travel(Portal.LastLevelPlayed);
        }

        protected override void Animate(float t, float alpha)
        {
            _icon.Tick(Time.unscaledTime);
            _head.anchoredPosition = HeadPos + new Vector2(0f, -30f * (1f - Brand.Spring(t - 0.05f, 1.5f, 8f)));
            float lu = Brand.OutCubic((Time.unscaledTime - _listAt) / 0.3f);
            _list.anchoredPosition = new Vector2(30f * (1f - lu), 0f);
            _column.anchoredPosition = new Vector2(-30f * (1f - lu), 0f);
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
    }
}
