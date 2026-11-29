using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NowOverlayer
{
    // The ADOFAIOverlayer start screen, once per launch when the game reaches its main menu.
    // Motion: the game's logo zooms in from far like a film intro and a light sweeps across it, the name rises one
    // letter at a time in a wave, then the menu buttons spring up one after another. Leaving slides everything up and
    // fades it out. The game takes no input while it is up (EditorScene.Blocking).
    public class StartScreen : MonoBehaviour
    {
        public static bool Active { get; private set; }

        private static bool _shownThisLaunch;
        private float _openAt, _closeAt = -1f;
        private Action _then;
        private GUIStyle _title, _letter, _letterRed, _sub, _button, _buttonFirst, _hint;

        private static readonly string[] Buttons = { "게임 시작", "오버레이 설정", "리플레이", "화면 편집" };

        private void OnEnable() => SceneManager.activeSceneChanged += OnScene;

        private void OnDisable() => SceneManager.activeSceneChanged -= OnScene;

        private void OnScene(Scene from, Scene to)
        {
            if (_shownThisLaunch || !Main.Settings.StartScreen || to.name != "scnLevelSelect") return;
            _shownThisLaunch = true;
            Open();
        }

        public void Open()
        {
            Active = true;
            _openAt = Time.unscaledTime + 0.15f;
            _closeAt = -1f;
            _then = null;
        }

        private void Close(Action then)
        {
            if (_closeAt >= 0f) return;
            _closeAt = Time.unscaledTime;
            _then = then;
        }

        private void Update()
        {
            if (!Active || _closeAt < 0f || Time.unscaledTime - _closeAt < 0.45f) return;
            Active = false;
            AsyncInputManager.ClearKeys(); // the key that closed it must not become a hit
            Action then = _then;
            _then = null;
            then?.Invoke();
        }

        private void OnGUI()
        {
            if (!Active) return;
            Ui.Init();
            InitStyles();
            GUI.depth = -3000;
            float s = Brand.UiScale, sw = Screen.width / s, sh = Screen.height / s;
            Matrix4x4 oldM = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            Color oldC = GUI.color;

            float now = Time.unscaledTime, t = now - _openAt;
            float leave = _closeAt < 0f ? 0f : Brand.OutCubic((now - _closeAt) / 0.4f);
            float a = Brand.OutCubic(t / 0.5f) * (1f - leave);
            float lift = -40f * leave;
            GUI.color = new Color(1f, 1f, 1f, a);

            // backdrop: dark, with fire and ice glows drifting slowly
            Brand.Fill(new Rect(0f, 0f, sw, sh), new Color(0.02f, 0.02f, 0.04f, 0.86f));
            Brand.GlowAt(new Vector2(sw * 0.28f + Mathf.Sin(now * 0.25f) * 60f, sh * 0.35f + Mathf.Cos(now * 0.2f) * 40f), sh * 0.55f, new Color(1f, 0.33f, 0.2f, 0.22f));
            Brand.GlowAt(new Vector2(sw * 0.72f + Mathf.Cos(now * 0.22f) * 60f, sh * 0.62f + Mathf.Sin(now * 0.27f) * 40f), sh * 0.55f, new Color(0.25f, 0.6f, 1f, 0.2f));

            // logo: film-intro zoom from far, then a sweep of light
            float z = Brand.OutExpo(t / 1.1f);
            float logoW = 760f * Mathf.Lerp(1.9f, 1f, z), logoH = 300f * Mathf.Lerp(1.9f, 1f, z);
            var logo = new Rect(sw / 2f - logoW / 2f, sh * 0.30f - logoH / 2f + lift, logoW, logoH);
            Color lc = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, a * Mathf.Clamp01(t / 0.45f));
            if (!Brand.DrawLogo(logo)) GUI.Label(logo, "A DANCE OF\nFIRE AND ICE", _title);
            GUI.color = lc;
            float sweep = (t - 1.05f) / 0.9f;
            if (sweep > 0f && sweep < 1f)
            {
                GUI.BeginGroup(logo);
                float x = Mathf.Lerp(-200f, logo.width + 200f, Brand.OutCubic(sweep));
                Brand.GlowAt(new Vector2(x, logo.height / 2f), logo.height * 0.7f, new Color(1f, 1f, 1f, 0.35f * Mathf.Sin(sweep * Mathf.PI)));
                GUI.EndGroup();
            }

            // name: letters rise in a wave
            string name = "ADOFAI OVERLAYER";
            float total = 0f;
            var widths = new float[name.Length];
            for (int i = 0; i < name.Length; i++) total += widths[i] = _letter.CalcSize(new GUIContent(name[i].ToString())).x + 6f;
            float x0 = sw / 2f - total / 2f, ny = sh * 0.30f + 175f + lift;
            for (int i = 0; i < name.Length; i++)
            {
                float u = (t - 0.55f - i * 0.035f) / 0.5f;
                GUI.color = new Color(1f, 1f, 1f, a * Mathf.Clamp01(u * 2f));
                float dy = 26f * (1f - Brand.OutBack(u));
                GUI.Label(new Rect(x0, ny + dy, widths[i] + 4f, 60f), name[i].ToString(), i < 6 ? _letterRed : _letter);
                x0 += widths[i];
            }
            GUI.color = new Color(1f, 1f, 1f, a * Mathf.Clamp01((t - 1.2f) / 0.4f));
            GUI.Label(new Rect(0f, ny + 58f, sw, 24f), "v" + Main.Mod.Info.Version + "  ·  overlay · replays · chat for A Dance of Fire and Ice", _sub);

            // menu: buttons spring up one by one
            float bw = 360f, bh = 54f, by = sh * 0.30f + 290f + lift;
            for (int i = 0; i < Buttons.Length; i++)
            {
                float u = t - 1.0f - i * 0.07f;
                float sp = Brand.Spring(u, 1.7f, 8f);
                GUI.color = new Color(1f, 1f, 1f, a * Mathf.Clamp01(u * 4f));
                var r = new Rect(sw / 2f - bw / 2f, by + i * (bh + 12f) + 34f * (1f - sp), bw, bh);
                if (GUI.Button(r, Buttons[i], i == 0 ? _buttonFirst : _button) && _closeAt < 0f) Pick(i);
            }
            GUI.color = new Color(1f, 1f, 1f, a * 0.6f * Mathf.Clamp01((t - 1.6f) / 0.4f));
            GUI.Label(new Rect(0f, sh - 54f, sw, 24f), "Enter · Space  게임 시작     설정의 [일반] 탭에서 이 화면을 끌 수 있어요", _hint);

            Event e = Event.current;
            if (e.type == EventType.KeyDown && _closeAt < 0f && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.Space || e.keyCode == KeyCode.Escape))
            {
                Pick(0);
                e.Use();
            }

            GUI.color = oldC;
            GUI.matrix = oldM;
        }

        private void Pick(int i)
        {
            switch (i)
            {
                case 0: Close(null); break;
                case 1: Close(() => ClientMenu.Open(0)); break;
                case 2: Close(() => ClientMenu.Open(ClientMenu.ReplayPage)); break;
                case 3: Close(OverlayEditor.Open); break;
            }
        }

        private void InitStyles()
        {
            if (_title != null) return;
            _title = new GUIStyle(Ui.PageTitle) { fontSize = 64, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _letter = new GUIStyle(Ui.PageTitle) { fontSize = 44, alignment = TextAnchor.UpperLeft, wordWrap = false, richText = true };
            _letter.normal.textColor = Color.white;
            _letterRed = new GUIStyle(_letter);
            _letterRed.normal.textColor = Ui.Hex("FF4757");
            _sub = new GUIStyle(Ui.Sub) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
            _hint = new GUIStyle(_sub) { fontSize = 14 };
            _button = new GUIStyle(Ui.Secondary) { fontSize = 20, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            _buttonFirst = new GUIStyle(Ui.Primary) { fontSize = 20, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        }
    }
}
