using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NowOverlayer
{
    // A launcher over the game (Settings.HkQuick, Ctrl+Alt+N by default): our mark and name in the middle, and one
    // row under it — a square "screen edit" button, a wide "settings" button (our settings menu) and a square
    // "mod window" button (UMM). The game stays visible behind a dim; Esc or the hotkey closes it.
    // The game takes no input while it is up (EditorScene.Blocking).
    public class QuickMenu : ClientScreen
    {
        private static QuickMenu _instance;

        private RectTransform _head;
        private TextMeshProUGUI _tip;
        private TextMeshProUGUI[] _stamps;
        private TextMeshProUGUI[] _shadows;
        private Vector2 _wordPos;
        private bool _placed;
        private Button _edit, _settings, _mods;

        private const float HeadY = 92f, Row = -92f;

        public static bool Active => _instance && _instance.IsOpen;

        // glassmorphism: the game stays sharp behind, only the glass is frosted (its blurred copy, in colour)
        protected override bool BackdropGrey => false;

        protected override float BackdropBrightness => 0.72f;

        protected override bool ShowBackdrop => false;

        protected override float DimAlpha => 0.12f;

        public static void Toggle()
        {
            if (!_instance) return;
            if (_instance.IsOpen && !_instance.Closing) _instance.CloseScreen();
            else
            {
                _instance._settings.Label.text = Loc.T("설정"); // the game's language may have changed since Awake
                _instance.OpenScreen();
            }
        }

        private void Awake()
        {
            _instance = this;
            BuildCanvas("QuickMenu", 30000);

            _head = Place(ElementView.NewRect("Head", Root), 0.5f, 0.5f, new Vector2(0f, HeadY), 640f, 280f);
            Logo(_head, new Vector2(0f, 46f), 176f);
            Wordmark(_head, new Vector2(0f, -84f));

            _edit = AddButton(Root, "", 0.5f, 0.5f, new Vector2(-206f, Row), 82f, 82f, 0.12f, () => CloseScreen(OverlayEditor.Open));
            EditGlyph(_edit.Rt, 1.35f);
            _settings = AddButton(Root, Loc.T("설정"), 0.5f, 0.5f, new Vector2(0f, Row), 310f, 82f, 0.08f, () => CloseScreen(() => ClientMenu.Open(0)), false, 28f);
            _settings.Label.characterSpacing = 4f;
            _mods = AddButton(Root, "", 0.5f, 0.5f, new Vector2(206f, Row), 82f, 82f, 0.16f, () => CloseScreen(OpenModWindow));
            ModsGlyph(_mods.Rt, 1.35f);
            foreach (Button b in new[] { _edit, _settings, _mods }) Rounded(b.Rt, 22f);

            _tip = Text(Root, "Tip", "", 19f, new Color(1f, 1f, 1f, 0.72f), TextAlignmentOptions.Center);
            Place(_tip.rectTransform, 0.5f, 0.5f, new Vector2(0f, Row - 72f), 360f, 30f);
        }

        private const string Name = "ADOFAI OVERLAYER";

        // The whole name heavy and white over a soft drop shadow (black copies spread around a point below-right, drawn
        // first so they sit behind). The font has no bold face (and the SDF bold doesn't show), so the name is stamped a
        // few times a pixel apart. Text can only be measured once the canvas is live, so it is placed on first show.
        private void Wordmark(RectTransform parent, Vector2 pos)
        {
            _wordPos = pos;
            _shadows = new TextMeshProUGUI[ShadowOff.Length];
            for (int i = 0; i < _shadows.Length; i++)
            {
                _shadows[i] = Text(parent, "Shadow", Name, 46f, new Color(0f, 0f, 0f, i == 0 ? 0.55f : 0.16f), TextAlignmentOptions.Center);
                _shadows[i].characterSpacing = 3f;
            }
            _stamps = new TextMeshProUGUI[5];
            for (int i = 0; i < _stamps.Length; i++)
            {
                _stamps[i] = Text(parent, "Name", Name, 46f, Color.white, TextAlignmentOptions.Center);
                _stamps[i].characterSpacing = 3f;
            }
        }

        private static readonly Vector2[] ShadowOff =
        {
            new Vector2(2f, -3f), new Vector2(5f, -6f), new Vector2(-1f, -6f), new Vector2(5f, 0f), new Vector2(-1f, 0f),
            new Vector2(2f, -9f), new Vector2(8f, -3f), new Vector2(-4f, -3f), new Vector2(2f, 3f)
        };

        private void PlaceWordmark()
        {
            float w = _stamps[0].GetPreferredValues(Name).x + 10f;
            Vector2[] off = { Vector2.zero, new Vector2(1.1f, 0f), new Vector2(-1.1f, 0f), new Vector2(0.55f, 0.6f), new Vector2(-0.55f, -0.6f) };
            for (int i = 0; i < _stamps.Length; i++) Place(_stamps[i].rectTransform, 0.5f, 0.5f, _wordPos + off[i], w, 60f);
            for (int i = 0; i < _shadows.Length; i++) Place(_shadows[i].rectTransform, 0.5f, 0.5f, _wordPos + ShadowOff[i], w, 60f);
        }

        // Re-rounds a Glass() block to radius r (Glass bakes in the small button corner).
        private static void Rounded(RectTransform rt, float r)
        {
            foreach (Image img in rt.GetComponentsInChildren<Image>(true))
            {
                if (img.name == "Shadow") img.pixelsPerUnitMultiplier = 24f / (r + 10f);
                else if (img.name == "Glass") img.pixelsPerUnitMultiplier = 24f / r;
                else if (img.name == "Rim") img.pixelsPerUnitMultiplier = 15f / r;
            }
        }

        // The app mark as a piece of liquid glass, standing still: red and blue light behind a clear rounded tile (it
        // shows through, tinted), a soft sheen and a diagonal glint across the glass, and on it a diagonal run of glass
        // floor tiles with the red planet on one and the blue planet on the next, tied by a thin arm, each planet glossy.
        private static void Logo(RectTransform parent, Vector2 pos, float s)
        {
            RectTransform root = Place(ElementView.NewRect("Logo", parent), 0.5f, 0.5f, pos, s, s);
            Soft(root, Vector2.zero, s * 2.1f, new Color(AccentB.r, AccentB.g, AccentB.b, 0.22f));

            RectTransform glass = ElementView.NewRect("Lens", root);
            Stretch(glass);
            Image body = Glass(glass);
            Rounded(glass, s * 0.25f);
            body.color = new Color(1f, 1f, 1f, 0.13f);
            // red and blue light caught inside the glass (masked to it)
            Soft(body.rectTransform, new Vector2(-0.2f, -0.18f) * s, s * 1.25f, new Color(1f, 0.25f, 0.2f, 0.45f));
            Soft(body.rectTransform, new Vector2(0.22f, 0.2f) * s, s * 1.15f, new Color(0.2f, 0.5f, 1f, 0.45f));
            Image glint = Rect(body.rectTransform, "Glint", new Color(1f, 1f, 1f, 0.13f), false);
            Place(glint.rectTransform, 0.5f, 0.5f, new Vector2(-0.1f, 0.22f) * s, s * 1.7f, s * 0.13f);
            glint.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 35f);
            Image glint2 = Rect(body.rectTransform, "Glint", new Color(1f, 1f, 1f, 0.08f), false);
            Place(glint2.rectTransform, 0.5f, 0.5f, new Vector2(0.02f, 0.05f) * s, s * 1.7f, s * 0.035f);
            glint2.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 35f);

            Vector2 step = new Vector2(0.2f, 0.2f) * s, start = new Vector2(-0.1f, -0.1f) * s;
            for (int i = -1; i <= 2; i++)
            {
                Image floor = Rect(root, "Floor", new Color(1f, 1f, 1f, i == 0 || i == 1 ? 0.24f : 0.13f));
                floor.pixelsPerUnitMultiplier = 24f / (s * 0.045f);
                Place(floor.rectTransform, 0.5f, 0.5f, start + step * i, s * 0.17f, s * 0.17f);
            }
            Vector2 fire = start, ice = start + step;
            Image arm = Rect(root, "Arm", new Color(1f, 1f, 1f, 0.6f), false);
            Place(arm.rectTransform, 0.5f, 0.5f, (fire + ice) / 2f, step.magnitude, s * 0.022f);
            arm.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            Planet(root, fire, s * 0.2f, new Color(1f, 0.3f, 0.25f));
            Planet(root, ice, s * 0.17f, new Color(0.3f, 0.62f, 1f));
            Disc(root, new Vector2(-0.26f, 0.27f) * s, s * 0.03f, new Color(1f, 1f, 1f, 0.8f));
            Disc(root, new Vector2(0.3f, -0.27f) * s, s * 0.024f, new Color(1f, 1f, 1f, 0.5f));
        }

        // A glossy ball: glow, body, and a small white highlight up and to the left.
        private static void Planet(RectTransform p, Vector2 pos, float size, Color c)
        {
            Soft(p, pos, size * 3f, new Color(c.r, c.g, c.b, 0.55f));
            Disc(p, pos, size, c);
            Disc(p, pos + new Vector2(-0.22f, 0.22f) * size, size * 0.34f, new Color(1f, 1f, 1f, 0.75f));
        }

        private static void Soft(RectTransform p, Vector2 pos, float size, Color c)
        {
            RawImage g = ElementView.NewRect("Glow", p).gameObject.AddComponent<RawImage>();
            g.texture = Brand.Glow;
            g.color = c;
            g.raycastTarget = false;
            Place(g.rectTransform, 0.5f, 0.5f, pos, size, size);
        }

        private static void Disc(RectTransform p, Vector2 pos, float size, Color c)
        {
            Image d = ElementView.NewRect("Dot", p).gameObject.AddComponent<Image>();
            d.sprite = Sprites.Circle;
            d.color = c;
            d.raycastTarget = false;
            Place(d.rectTransform, 0.5f, 0.5f, pos, size, size);
        }

        // A frame with handles at its corners: "edit the screen layout".
        private static void EditGlyph(RectTransform parent, float k)
        {
            var c = new Color(1f, 1f, 1f, 0.9f);
            float w = 26f * k, h = 20f * k, t = 2f * k;
            Bar(parent, new Vector2(0f, h / 2f), w, t, c);
            Bar(parent, new Vector2(0f, -h / 2f), w, t, c);
            Bar(parent, new Vector2(-w / 2f, 0f), t, h, c);
            Bar(parent, new Vector2(w / 2f, 0f), t, h, c);
            foreach (var p in new[] { new Vector2(-1f, 1f), new Vector2(1f, 1f), new Vector2(-1f, -1f), new Vector2(1f, -1f) })
                Bar(parent, new Vector2(p.x * w / 2f, p.y * h / 2f), 7f * k, 7f * k, Color.white);
        }

        // Four tiles: "the mod list".
        private static void ModsGlyph(RectTransform parent, float k)
        {
            var c = new Color(1f, 1f, 1f, 0.9f);
            foreach (var p in new[] { new Vector2(-1f, 1f), new Vector2(1f, 1f), new Vector2(-1f, -1f), new Vector2(1f, -1f) })
            {
                Image tile = Rect(parent, "Tile", c);
                tile.pixelsPerUnitMultiplier = 24f / (3f * k);
                Place(tile.rectTransform, 0.5f, 0.5f, p * 6.5f * k, 10f * k, 10f * k);
            }
        }

        private static void Bar(RectTransform parent, Vector2 pos, float w, float h, Color c)
        {
            Image img = Rect(parent, "Bar", c, false);
            Place(img.rectTransform, 0.5f, 0.5f, pos, w, h);
        }

        protected override void Update()
        {
            base.Update();
            OpenUmmOnce();
            if (IsOpen && !Closing && Input.GetKeyDown(KeyCode.Escape)) CloseScreen();
        }

        protected override void Animate(float t, float alpha)
        {
            if (!_placed)
            {
                _placed = true;
                try
                {
                    PlaceWordmark();
                }
                catch (Exception e)
                {
                    Main.LogError("Wordmark layout failed", e);
                }
            }
            float s = 0.94f + 0.06f * Brand.Spring(t, 1.6f, 8f);
            _head.localScale = new Vector3(s, s, 1f);
            _head.anchoredPosition = new Vector2(0f, HeadY - 18f * (1f - Brand.Spring(t, 1.5f, 8f)));
            string tip = _edit.Hover > 0.5f ? Loc.T("화면 편집") : _mods.Hover > 0.5f ? Loc.T("모드 창 (UMM)") : _settings.Hover > 0.5f ? Loc.T("오버레이 설정") : "";
            if (_tip.text != tip) _tip.text = tip;
        }

        // ---- UMM window at launch ----

        // Versions before 1.46.3 turned UMM's "show on start" off and closed its window at launch. Once: turned back
        // on (from the next launch UMM opens as usual) and the window is opened now.
        public static void RestoreUmmOnStart()
        {
            try
            {
                var prop = typeof(UnityModManagerNet.UnityModManager).GetProperty("Params",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (prop?.GetValue(null, null) is UnityModManagerNet.UnityModManager.Param p && p.ShowOnStart == 0)
                {
                    p.ShowOnStart = 1;
                    p.Save();
                    _openUmm = true;
                }
            }
            catch (Exception e)
            {
                Main.LogError("Restoring the UMM window failed", e);
            }
        }

        private static bool _openUmm;

        private static void OpenUmmOnce()
        {
            if (!_openUmm) return;
            var ui = UnityModManagerNet.UnityModManager.UI.Instance;
            if (ui == null) return;
            _openUmm = false;
            try
            {
                if (!ui.Opened) ui.ToggleWindow(true);
            }
            catch (Exception e)
            {
                Main.LogError("Opening the UMM window failed", e);
            }
        }
    }
}
