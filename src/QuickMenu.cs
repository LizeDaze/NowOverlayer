using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NowOverlayer
{
    // A small launcher over the game (Settings.HkQuick, Ctrl+Shift+N by default): our planet icon and name in the
    // middle, and one row under it — a square "screen edit" button, a wide "settings" button (our settings menu) and a
    // square "mod window" button (UMM). The game stays visible behind a light dim; Esc or the hotkey closes it.
    // The game takes no input while it is up (EditorScene.Blocking).
    public class QuickMenu : ClientScreen
    {
        private static QuickMenu _instance;

        private Icon _icon;
        private RectTransform _head;
        private TextMeshProUGUI _tip;
        private Button _edit, _settings, _mods;

        public static bool Active => _instance && _instance.IsOpen;

        protected override bool GrabBackdrop => false;

        protected override float DimAlpha => 0.35f;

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

            _head = Place(ElementView.NewRect("Head", Root), 0.5f, 0.5f, new Vector2(0f, 60f), 420f, 200f);
            _icon = new Icon(_head, 0.5f, 0.5f, new Vector2(0f, 38f), 124f);
            TextMeshProUGUI name = Text(_head, "Name", "<b>ADOFAI</b> OVERLAYER", 30f, Color.white, TextAlignmentOptions.Center);
            name.characterSpacing = 2f;
            Place(name.rectTransform, 0.5f, 0.5f, new Vector2(0f, -54f), 420f, 40f);

            const float row = -62f;
            _edit = AddButton(Root, "", 0.5f, 0.5f, new Vector2(-160f, row), 62f, 62f, 0.12f, () => CloseScreen(OverlayEditor.Open));
            EditGlyph(_edit.Rt);
            _settings = AddButton(Root, "설정", 0.5f, 0.5f, new Vector2(0f, row), 230f, 62f, 0.08f, () => CloseScreen(() => ClientMenu.Open(0)), false, 21f);
            _settings.Label.fontStyle = FontStyles.Normal;
            _settings.Label.characterSpacing = 2f;
            _mods = AddButton(Root, "", 0.5f, 0.5f, new Vector2(160f, row), 62f, 62f, 0.16f, () => CloseScreen(OpenModWindow));
            ModsGlyph(_mods.Rt);

            _tip = Text(Root, "Tip", "", 15f, new Color(1f, 1f, 1f, 0.7f), TextAlignmentOptions.Center);
            Place(_tip.rectTransform, 0.5f, 0.5f, new Vector2(0f, row - 56f), 300f, 24f);
        }

        // A frame with handles at its corners: "edit the screen layout".
        private static void EditGlyph(RectTransform parent)
        {
            var c = new Color(1f, 1f, 1f, 0.9f);
            const float w = 26f, h = 20f, t = 2f;
            Bar(parent, new Vector2(0f, h / 2f), w, t, c);
            Bar(parent, new Vector2(0f, -h / 2f), w, t, c);
            Bar(parent, new Vector2(-w / 2f, 0f), t, h, c);
            Bar(parent, new Vector2(w / 2f, 0f), t, h, c);
            foreach (var p in new[] { new Vector2(-1f, 1f), new Vector2(1f, 1f), new Vector2(-1f, -1f), new Vector2(1f, -1f) })
                Bar(parent, new Vector2(p.x * w / 2f, p.y * h / 2f), 7f, 7f, Color.white);
        }

        // Four tiles: "the mod list".
        private static void ModsGlyph(RectTransform parent)
        {
            var c = new Color(1f, 1f, 1f, 0.9f);
            foreach (var p in new[] { new Vector2(-1f, 1f), new Vector2(1f, 1f), new Vector2(-1f, -1f), new Vector2(1f, -1f) })
            {
                Image tile = Rect(parent, "Tile", c);
                tile.pixelsPerUnitMultiplier = 24f / 3f;
                Place(tile.rectTransform, 0.5f, 0.5f, p * 6.5f, 10f, 10f);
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
            _icon.Tick(Time.unscaledTime);
            float s = 0.92f + 0.08f * Brand.Spring(t, 1.6f, 8f);
            _head.localScale = new Vector3(s, s, 1f);
            _head.anchoredPosition = new Vector2(0f, 60f - 18f * (1f - Brand.Spring(t, 1.5f, 8f)));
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
