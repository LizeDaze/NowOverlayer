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
        private Button _continue, _restart, _practice, _settings, _calibration, _overlay, _mods, _quit;

        public static bool Active => _instance && _instance.IsOpen;

        // PauseMenu.Show prefix: true when this menu takes the place of the game's.
        public static bool TakeOver(PauseMenu.Submenu submenu)
        {
            if (!_instance || !Main.Settings.ClientPause || submenu != PauseMenu.Submenu.Main) return false;
            try
            {
                _instance.Open();
            }
            catch (Exception e)
            {
                // never leave the game paused with nothing on screen: fall back to its own menu
                Main.LogError("Pause menu failed, using the game's", e);
                _instance.HideNow();
                _wanted = false;
                return false;
            }
            _wanted = true;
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

            _continue = AddButton(Root, "계속하기", 0.5f, 0.5f, Vector2.zero, 420f, 58f, 0.1f, Resume, true);
            _restart = AddButton(Root, "처음부터 다시", 0.5f, 0.5f, Vector2.zero, 420f, 54f, 0.15f, Restart);
            _practice = AddButton(Root, "연습 모드", 0.5f, 0.5f, Vector2.zero, 420f, 54f, 0.2f, Practice);
            _settings = AddButton(Root, "게임 설정", 0.5f, 0.5f, Vector2.zero, 206f, 54f, 0.25f, GameSettings);
            _calibration = AddButton(Root, "보정", 0.5f, 0.5f, Vector2.zero, 206f, 54f, 0.28f, () => Leave(() => ADOBase.GoToCalibration()));
            _overlay = AddButton(Root, "오버레이 설정", 0.5f, 0.5f, Vector2.zero, 206f, 54f, 0.31f, () => CloseScreen(() => ClientMenu.Open(0)));
            _mods = AddButton(Root, "모드 창", 0.5f, 0.5f, Vector2.zero, 206f, 54f, 0.34f, OpenModWindow);
            _quit = AddButton(Root, "레벨 나가기", 0.5f, 0.5f, Vector2.zero, 260f, 50f, 0.4f, Quit, false, 18f);
            _quit.Label.color = AccentA;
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
            bool inLevel = InLevel();
            _title.text = !inLevel || string.IsNullOrEmpty(song) ? "일시정지" : song;
            _info.text = Progress() + (GCS.practiceMode ? "  ·  연습 모드" : "");
            _practice.Label.text = GCS.practiceMode ? "연습 모드 끄기" : "연습 모드";
            // outside a level the game's quit button quits the game
            _quit.Label.text = inLevel ? "레벨 나가기" : "게임 종료";
            Layout(inLevel);
            OpenScreen();
        }

        // In a level (custom, official or editor play) rather than a menu scene.
        private static bool InLevel()
        {
            try
            {
                return ADOBase.lm && ADOBase.lm.listFloors != null && ADOBase.lm.listFloors.Count > 1 &&
                       (ADOBase.isScnGame || ADOBase.isOfficialLevel || ADOBase.isLevelEditor);
            }
            catch (Exception)
            {
                return false;
            }
        }

        // Stacks the buttons that apply here with no gaps: full-width rows, then two pairs, then quit.
        private void Layout(bool inLevel)
        {
            _restart.Rt.gameObject.SetActive(inLevel);
            _practice.Rt.gameObject.SetActive(inLevel && ADOBase.isScnGame);
            float y = 150f;
            foreach (Button b in new[] { _continue, _restart, _practice })
            {
                if (!b.Rt.gameObject.activeSelf) continue;
                b.Home = new Vector2(0f, y);
                y -= 68f;
            }
            y -= 4f;
            _settings.Home = new Vector2(-107f, y);
            _calibration.Home = new Vector2(107f, y);
            y -= 66f;
            _overlay.Home = new Vector2(-107f, y);
            _mods.Home = new Vector2(107f, y);
            _quit.Home = new Vector2(0f, y - 84f);
        }

        // "진행 42.10%" in a level; empty in menus, where the game has no progress to read (it throws there).
        private static string Progress()
        {
            try
            {
                scrController c = scrController.instance;
                if (!c || !ADOBase.lm || ADOBase.lm.listFloors == null || ADOBase.lm.listFloors.Count == 0) return "";
                return "진행 " + Math.Round(c.percentComplete * 100f, 2).ToString("0.00") + "%";
            }
            catch (Exception)
            {
                return "";
            }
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
            if (_wanted && !IsOpen && c && c.paused && !ClientMenu.Active && !OverlayEditor.Active)
            {
                try
                {
                    Open();
                }
                catch (Exception e)
                {
                    Main.LogError("Pause menu failed", e);
                    _wanted = false; // don't retry every frame
                }
            }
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
