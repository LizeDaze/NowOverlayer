using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NowOverlayer
{
    // A compact menu that stands in for the game's main menu (scnLevelSelect): one card on the left with our icon and
    // the places the main menu leads to (continue, official levels by world, custom levels, the editor,
    // calibration), plus replays, the client menu and quitting. "기본 메인 화면" puts the game's own main menu back
    // until the next visit. The game takes no input while the card is up (EditorScene.Blocking).
    //
    // Motion: the card springs in from the left, its rows rise one after another, the icon's ice planet keeps circling,
    // and opening the level list slides it in from the side.
    public class MainMenu : MonoBehaviour
    {
        public static bool Active { get; private set; }

        private const float CardW = 400f, RowH = 46f, Gap = 8f;

        private float _openAt, _closeAt = -1f, _viewAt = -10f;
        private Action _then;
        private bool _dismissed; // "기본 메인 화면" for this visit
        private int _view;       // 0 menu, 1 worlds, 2 levels of _world
        private string _world;
        private Vector2 _scroll;
        private GUIStyle _name, _small, _row, _rowMain, _rowSub, _chip, _chipOn;

        private void OnEnable() => SceneManager.activeSceneChanged += OnScene;

        private void OnDisable() => SceneManager.activeSceneChanged -= OnScene;

        private void OnScene(Scene from, Scene to)
        {
            _dismissed = false;
            if (to.name == "scnLevelSelect") Open();
            else Active = false;
        }

        private void Open()
        {
            if (!Main.Settings.StartScreen || _dismissed) return;
            Active = true;
            _openAt = Time.unscaledTime + 0.1f;
            _closeAt = -1f;
            _then = null;
            _view = 0;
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
            // the mod can load while the main menu is already up
            if (!Active && !_dismissed && _closeAt < 0f && Main.Settings.StartScreen && SceneManager.GetActiveScene().name == "scnLevelSelect" &&
                !ClientMenu.Active && !OverlayEditor.Active)
                Open();
            if (!Active || _closeAt < 0f || Time.unscaledTime - _closeAt < 0.3f) return;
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
            if (!Active || ClientMenu.Active) return;
            Ui.Init();
            InitStyles();
            GUI.depth = -2000;
            float s = Brand.UiScale, sh = Screen.height / s;
            Matrix4x4 oldM = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            Color oldC = GUI.color;

            float now = Time.unscaledTime, t = now - _openAt;
            float leave = _closeAt < 0f ? 0f : Brand.OutCubic((now - _closeAt) / 0.28f);
            float a = Brand.OutCubic(t / 0.3f) * (1f - leave);
            float x = 56f - (CardW + 80f) * (1f - Brand.Spring(t, 1.5f, 8.5f)) - 60f * leave;
            GUI.color = new Color(1f, 1f, 1f, a);

            // a soft dark band behind the card so it reads over any background
            Brand.GlowAt(new Vector2(x + CardW / 2f, sh / 2f), sh * 0.75f, new Color(0f, 0f, 0f, 0.55f));
            float cardH = Mathf.Min(sh - 80f, 640f);
            var card = new Rect(x, (sh - cardH) / 2f, CardW, cardH);
            GUI.Box(card, GUIContent.none, Ui.Card);

            // header: icon, name, version
            Brand.DrawIcon(new Rect(card.x + 24f, card.y + 22f, 56f, 56f), now);
            GUI.Label(new Rect(card.x + 92f, card.y + 26f, CardW - 110f, 28f), Brand.Wordmark, _name);
            GUI.Label(new Rect(card.x + 92f, card.y + 54f, CardW - 110f, 20f), "v" + Main.Mod.Info.Version, _small);

            var body = new Rect(card.x + 20f, card.y + 100f, CardW - 40f, cardH - 120f);
            float vu = Brand.OutCubic((now - _viewAt) / 0.3f);
            body.x += (1f - vu) * 30f;
            Color bc = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, a * Mathf.Lerp(0.2f, 1f, vu));
            if (_view == 0) DrawMenu(body, t);
            else if (_view == 1) DrawWorlds(body);
            else DrawLevels(body);
            GUI.color = bc;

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

        private void DrawMenu(Rect r, float t)
        {
            string last = Persistence.savedCurrentLevel;
            var rows = new List<(string, string, Action)>
            {
                ("계속하기", string.IsNullOrEmpty(last) ? "" : last, () => Travel(Portal.LastLevelPlayed)),
                ("공식 레벨", "월드 고르기  ›", () => SetView(1)),
                ("커스텀 레벨", "", () => Travel(Portal.CustomLevelsScene)),
                ("레벨 에디터", "", () => Travel(Portal.EditorScene)),
                ("보정", "", () => Travel(Portal.CalibrationScene)),
                ("리플레이", "", () => Close(() => ClientMenu.Open(ClientMenu.ReplayPage))),
                ("오버레이 설정", Main.Settings.HkMenu.Label(), () => Close(() => ClientMenu.Open(0))),
                ("기본 메인 화면", "Esc", Dismiss),
                ("게임 종료", "", () => Close(Application.Quit))
            };
            float y = r.y;
            for (int i = 0; i < rows.Count; i++)
            {
                float u = t - 0.12f - i * 0.035f;
                Color c = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, c.a * Mathf.Clamp01(u * 5f));
                var row = new Rect(r.x, y + 16f * (1f - Brand.Spring(u, 1.8f, 9f)), r.width, RowH);
                (string label, string sub, Action act) = rows[i];
                if (GUI.Button(row, label, i == 0 ? _rowMain : _row) && _closeAt < 0f) act();
                if (sub.Length > 0) GUI.Label(new Rect(row.x, row.y, row.width - 16f, row.height), sub, _rowSub);
                GUI.color = c;
                y += RowH + Gap;
                if (i == 1 || i == 4 || i == 6) y += 6f; // groups: play · make · overlay · leave
            }
        }

        private void DrawWorlds(Rect r)
        {
            if (GUI.Button(new Rect(r.x, r.y, 90f, 32f), "‹  뒤로", _chip)) SetView(0);
            GUI.Label(new Rect(r.x + 100f, r.y + 4f, r.width - 100f, 24f), "공식 레벨 · 월드", _small);
            string[] worlds = Worlds();
            const float cw = 80f, ch = 44f, g = 8f;
            int cols = Mathf.Max(1, (int)((r.width + g) / (cw + g)));
            var view = new Rect(r.x, r.y + 44f, r.width, r.height - 44f);
            int rows = (worlds.Length + cols - 1) / cols;
            _scroll = GUI.BeginScrollView(view, _scroll, new Rect(0f, 0f, r.width - 16f, rows * (ch + g)));
            for (int i = 0; i < worlds.Length; i++)
            {
                var b = new Rect((i % cols) * (cw + g), (i / cols) * (ch + g), cw, ch);
                if (GUI.Button(b, worlds[i], _chipOn))
                {
                    _world = worlds[i];
                    SetView(2);
                }
            }
            GUI.EndScrollView();
        }

        private void DrawLevels(Rect r)
        {
            if (GUI.Button(new Rect(r.x, r.y, 90f, 32f), "‹  월드", _chip)) SetView(1);
            GUI.Label(new Rect(r.x + 100f, r.y + 4f, r.width - 100f, 24f), "월드 " + _world, _small);
            List<string> levels = Levels(_world);
            const float cw = 80f, ch = 44f, g = 8f;
            int cols = Mathf.Max(1, (int)((r.width + g) / (cw + g)));
            for (int i = 0; i < levels.Count; i++)
            {
                var b = new Rect(r.x + (i % cols) * (cw + g), r.y + 44f + (i / cols) * (ch + g), cw, ch);
                string lv = levels[i];
                if (GUI.Button(b, lv, _chipOn) && _closeAt < 0f) Close(() => scrController.instance?.EnterLevel(lv));
            }
            if (levels.Count == 0) GUI.Label(new Rect(r.x, r.y + 48f, r.width, 40f), "이 월드는 지금 플레이할 수 없어요 (DLC 등)", _small);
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
            _view = v;
            _viewAt = Time.unscaledTime;
            _scroll = Vector2.zero;
        }

        private void Travel(Portal p) => Close(() => scrController.instance?.PortalTravelAction(p));

        private void Dismiss() => Close(() => _dismissed = true);

        private void InitStyles()
        {
            if (_name != null) return;
            _name = new GUIStyle(Ui.Brand) { richText = true, fontSize = 20 };
            _small = new GUIStyle(Ui.Sub) { fontSize = 13 };
            _row = new GUIStyle(Ui.Row) { fontSize = 17, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(18, 18, 0, 0) };
            _rowMain = new GUIStyle(Ui.Primary) { fontSize = 17, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(18, 18, 0, 0), fontStyle = FontStyle.Bold };
            _rowSub = new GUIStyle(Ui.Sub) { fontSize = 13, alignment = TextAnchor.MiddleRight };
            _chip = new GUIStyle(Ui.Ghost) { fontSize = 14, alignment = TextAnchor.MiddleCenter };
            _chipOn = new GUIStyle(Ui.Secondary) { fontSize = 16, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        }
    }
}
