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
        private TextMeshProUGUI _tip, _over;
        private TextMeshProUGUI[] _stamps;
        private RectTransform _underline;
        private Vector2 _wordPos;
        private bool _placed;
        private Button _edit, _settings, _mods;

        private const float HeadY = 92f, Row = -92f;

        public static bool Active => _instance && _instance.IsOpen;

        protected override bool GrabBackdrop => false;

        protected override float DimAlpha => 0.62f;

        public static void Toggle()
        {
            if (!_instance) return;
            if (_instance.IsOpen && !_instance.Closing) _instance.CloseScreen();
            else _instance.OpenScreen();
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
            _settings = AddButton(Root, "설정", 0.5f, 0.5f, new Vector2(0f, Row), 310f, 82f, 0.08f, () => CloseScreen(() => ClientMenu.Open(0)), false, 28f);
            _settings.Label.characterSpacing = 4f;
            _mods = AddButton(Root, "", 0.5f, 0.5f, new Vector2(206f, Row), 82f, 82f, 0.16f, () => CloseScreen(OpenModWindow));
            ModsGlyph(_mods.Rt, 1.35f);

            _tip = Text(Root, "Tip", "", 19f, new Color(1f, 1f, 1f, 0.72f), TextAlignmentOptions.Center);
            Place(_tip.rectTransform, 0.5f, 0.5f, new Vector2(0f, Row - 72f), 360f, 30f);
        }

        // "ADOFAI" heavy and white, "OVERLAYER" lighter and spaced, side by side and centred together, with a short
        // accent bar under ADOFAI. The font has no bold face (and the SDF bold doesn't show), so ADOFAI is stamped a few
        // times a pixel apart. Text can only be measured once the canvas is live, so the row is placed on first show.
        private void Wordmark(RectTransform parent, Vector2 pos)
        {
            _wordPos = pos;
            _stamps = new TextMeshProUGUI[5];
            for (int i = 0; i < _stamps.Length; i++)
            {
                _stamps[i] = Text(parent, "Adofai", "ADOFAI", 46f, Color.white, TextAlignmentOptions.Center);
                _stamps[i].characterSpacing = 1f;
            }
            _over = Text(parent, "Overlayer", "OVERLAYER", 46f, new Color(1f, 1f, 1f, 0.72f), TextAlignmentOptions.Center);
            _over.characterSpacing = 6f;
            _underline = Rect(parent, "Underline", AccentA, false).rectTransform;
        }

        private void PlaceWordmark()
        {
            const float gap = 16f;
            float wa = _stamps[0].GetPreferredValues("ADOFAI").x + 2f, wb = _over.GetPreferredValues("OVERLAYER").x + 2f;
            float left = -(wa + gap + wb) / 2f;
            Vector2 ca = _wordPos + new Vector2(left + wa / 2f, 0f);
            Vector2[] off = { Vector2.zero, new Vector2(1.1f, 0f), new Vector2(-1.1f, 0f), new Vector2(0.55f, 0.6f), new Vector2(-0.55f, -0.6f) };
            for (int i = 0; i < _stamps.Length; i++) Place(_stamps[i].rectTransform, 0.5f, 0.5f, ca + off[i], wa + 8f, 60f);
            Place(_over.rectTransform, 0.5f, 0.5f, _wordPos + new Vector2(left + wa + gap + wb / 2f, 0f), wb + 8f, 60f);
            Place(_underline, 0.5f, 0.5f, ca + new Vector2(0f, -33f), wa * 0.5f, 4f);
        }

        // The app mark, standing still: a dark tile with a diagonal run of four floor tiles, the red planet resting on
        // the middle one and the blue planet on the next, tied by a thin arm, a pink glow behind and a few small stars.
        private static void Logo(RectTransform parent, Vector2 pos, float s)
        {
            RectTransform root = Place(ElementView.NewRect("Logo", parent), 0.5f, 0.5f, pos, s, s);
            Soft(root, Vector2.zero, s * 1.9f, new Color(AccentB.r, AccentB.g, AccentB.b, 0.28f));
            RawImage tile = ElementView.NewRect("Tile", root).gameObject.AddComponent<RawImage>();
            tile.texture = Brand.IconTile;
            tile.raycastTarget = false;
            Stretch(tile.rectTransform);

            Vector2 step = new Vector2(0.2f, 0.2f) * s, start = new Vector2(-0.1f, -0.1f) * s;
            for (int i = -1; i <= 2; i++)
            {
                Image floor = Rect(root, "Floor", new Color(1f, 1f, 1f, i == 0 || i == 1 ? 0.22f : 0.14f));
                floor.pixelsPerUnitMultiplier = 24f / (s * 0.04f);
                Place(floor.rectTransform, 0.5f, 0.5f, start + step * i, s * 0.17f, s * 0.17f);
            }
            Vector2 fire = start, ice = start + step;
            Image arm = Rect(root, "Arm", new Color(1f, 1f, 1f, 0.55f), false);
            Place(arm.rectTransform, 0.5f, 0.5f, (fire + ice) / 2f, step.magnitude, s * 0.022f);
            arm.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            Soft(root, fire, s * 0.62f, new Color(1f, 0.27f, 0.22f, 0.55f));
            Soft(root, ice, s * 0.56f, new Color(0.25f, 0.58f, 1f, 0.55f));
            Disc(root, fire, s * 0.2f, new Color(1f, 0.3f, 0.25f));
            Disc(root, ice, s * 0.17f, new Color(0.3f, 0.62f, 1f));
            Disc(root, new Vector2(-0.27f, 0.25f) * s, s * 0.035f, new Color(1f, 1f, 1f, 0.85f));
            Disc(root, new Vector2(-0.15f, 0.32f) * s, s * 0.022f, new Color(1f, 1f, 1f, 0.6f));
            Disc(root, new Vector2(0.3f, -0.26f) * s, s * 0.026f, new Color(1f, 1f, 1f, 0.5f));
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
            QuietUmm();
            base.Update();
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
            string tip = _edit.Hover > 0.5f ? "화면 편집" : _mods.Hover > 0.5f ? "모드 창 (UMM)" : _settings.Hover > 0.5f ? "오버레이 설정" : "";
            if (_tip.text != tip) _tip.text = tip;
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
