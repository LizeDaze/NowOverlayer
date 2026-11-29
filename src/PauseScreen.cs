using System;
using TMPro;
using UnityEngine;

namespace NowOverlayer
{
    // The pause menu in the client style (Settings.ClientPause): when the game would show its own pause menu
    // (PauseMenu.Show, main page; Patches.GamePause) this comes up instead, over the paused level blurred and grey.
    // The buttons do what the game's own ones do: continue, restart, practice mode (custom levels), the game's settings
    // page, calibration, our settings, the mod window, and leaving the level.
    public class PauseScreen : ClientScreen
    {
        private static PauseScreen _instance;
        private static bool _wanted; // the game is paused with our menu in place of its own

        private Icon _icon;
        private RectTransform _head;
        private TextMeshProUGUI _title, _info;
        private Button _practice;

        public static bool Active => _instance && _instance.IsOpen;

        // PauseMenu.Show prefix: true when this menu takes the place of the game's.
        public static bool TakeOver(PauseMenu.Submenu submenu)
        {
            if (!_instance || !Main.Settings.ClientPause || submenu != PauseMenu.Submenu.Main) return false;
            _wanted = true;
            _instance.Open();
            return true;
        }

        // PauseMenu.Hide postfix: the game unpaused (or left) on its own.
        public static void GameHid()
        {
            _wanted = false;
            if (_instance) _instance.HideNow();
        }

        private void Awake()
        {
            _instance = this;
            BuildCanvas("Pause", 30001);
            _head = Place(ElementView.NewRect("Head", Root), 0.5f, 0.5f, new Vector2(0f, 270f), 760f, 110f);
            _icon = new Icon(_head, 0.5f, 0.5f, new Vector2(-330f, 8f), 64f);
            _title = Text(_head, "Title", "", 34f, Color.white, TextAlignmentOptions.MidlineLeft, true);
            Place(_title.rectTransform, 0.5f, 0.5f, new Vector2(40f, 22f), 680f, 48f);
            _title.overflowMode = TextOverflowModes.Ellipsis;
            _info = Text(_head, "Info", "", 16f, new Color(1f, 1f, 1f, 0.65f), TextAlignmentOptions.MidlineLeft);
            Place(_info.rectTransform, 0.5f, 0.5f, new Vector2(40f, -18f), 680f, 26f);

            AddButton(Root, "계속하기", 0.5f, 0.5f, new Vector2(0f, 150f), 420f, 58f, 0.1f, Resume, true);
            AddButton(Root, "처음부터 다시", 0.5f, 0.5f, new Vector2(0f, 80f), 420f, 54f, 0.15f, Restart);
            _practice = AddButton(Root, "연습 모드", 0.5f, 0.5f, new Vector2(0f, 14f), 420f, 54f, 0.2f, Practice);
            AddButton(Root, "게임 설정", 0.5f, 0.5f, new Vector2(-107f, -52f), 206f, 54f, 0.25f, GameSettings);
            AddButton(Root, "보정", 0.5f, 0.5f, new Vector2(107f, -52f), 206f, 54f, 0.28f, () => Leave(() => ADOBase.GoToCalibration()));
            AddButton(Root, "오버레이 설정", 0.5f, 0.5f, new Vector2(-107f, -118f), 206f, 54f, 0.31f, () => CloseScreen(() => ClientMenu.Open(0)));
            AddButton(Root, "모드 창", 0.5f, 0.5f, new Vector2(107f, -118f), 206f, 54f, 0.34f, OpenModWindow);
            Button quit = AddButton(Root, "레벨 나가기", 0.5f, 0.5f, new Vector2(0f, -200f), 260f, 50f, 0.4f, Quit, false, 18f);
            quit.Label.color = AccentA;
            TextMeshProUGUI hint = Text(Root, "Hint", "Esc  계속하기", 14f, new Color(1f, 1f, 1f, 0.55f), TextAlignmentOptions.Center);
            Place(hint.rectTransform, 0.5f, 0f, new Vector2(0f, 46f), 400f, 24f);
        }

        private void Open()
        {
            string song = "";
            try
            {
                var level = ADOBase.customLevel ? ADOBase.customLevel.levelData : null;
                song = level != null ? Strip(level.artist) + " - " + Strip(level.song) : ADOBase.currentLevel ?? "";
            }
            catch (Exception)
            {
                // no level info here (menus)
            }
            _title.text = string.IsNullOrEmpty(song) ? "일시정지" : song;
            scrController c = scrController.instance;
            _info.text = c ? "진행 " + Math.Round(c.percentComplete * 100f, 2).ToString("0.00") + "%" + (GCS.practiceMode ? "  ·  연습 모드" : "") : "";
            _practice.Rt.gameObject.SetActive(ADOBase.isScnGame);
            _practice.Label.text = GCS.practiceMode ? "연습 모드 끄기" : "연습 모드";
            OpenScreen();
        }

        private static string Strip(string s) => string.IsNullOrEmpty(s) ? "" : System.Text.RegularExpressions.Regex.Replace(s, "<.*?>", "");

        // Closes this menu, unpauses, then runs the action.
        private void Leave(Action then)
        {
            _wanted = false;
            CloseScreen(() =>
            {
                scrController c = scrController.instance;
                if (c && c.paused) c.TogglePauseGame();
                then?.Invoke();
            });
        }

        private void Resume() => Leave(null);

        private void Restart() => Leave(() => scrController.instance?.Restart(true));

        private void Practice() => Leave(() => scrController.instance?.SetPracticeMode(!GCS.practiceMode));

        // The game's own settings page; backing out of it lands on the game's own pause page.
        private void GameSettings()
        {
            _wanted = false;
            CloseScreen(() => scrController.instance?.pauseMenu?.Show(PauseMenu.Submenu.Settings));
        }

        // Same as the game's quit button.
        private void Quit()
        {
            _wanted = false;
            CloseScreen(() =>
            {
                scrController c = scrController.instance;
                if (!c) return;
                if (ADOBase.cls != null) ADOBase.cls.QuitPortal();
                else if (c.gameworld || (c.currFloor && c.currFloor.freeroamGenerated) || c.isPuzzleRoom)
                {
                    c.SaveProgress(save: true);
                    c.QuitToMainMenu();
                }
                else c.QuitToMainMenu();
            });
        }

        protected override void Update()
        {
            // back from our settings or the mod window while still paused: show again
            scrController c = scrController.instance;
            if (_wanted && !IsOpen && c && c.paused && !ClientMenu.Active && !OverlayEditor.Active) Open();
            if (_wanted && c && !c.paused) GameHid();
            base.Update();
            if (IsOpen && !Closing && Input.GetKeyDown(KeyCode.Escape)) Resume();
        }

        protected override void Animate(float t, float alpha)
        {
            _icon.Tick(Time.unscaledTime);
            _head.anchoredPosition = new Vector2(0f, 270f - 26f * (1f - Brand.Spring(t, 1.5f, 8f)));
        }
    }
}
