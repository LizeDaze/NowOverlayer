using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NowOverlayer
{
    // Base for the client screens (QuickMenu): a canvas of their own above everything, with text in
    // Gmarket Sans (TMP; IMGUI cannot draw a font loaded from a file), liquid-glass buttons and cards (Glass), the screen
    // grabbed, blurred and greyed as the backdrop, and the shared motion (fade, slow zoom, buttons rising one by one,
    // hover lift). Buttons are hit-tested by hand, so no EventSystem is needed. Size follows Settings.ClientScale.
    public abstract class ClientScreen : MonoBehaviour
    {
        protected const float Corner = 14f;   // liquid-glass rounding
        private const float BaseScale = 1.25f; // everything a quarter bigger than the 1080p layout

        protected static readonly Color AccentA = Ui.Hex("FF4757"), AccentB = Ui.Hex("FF2E9A");

        protected class Button
        {
            public RectTransform Rt;
            public Image Bg;
            public TextMeshProUGUI Label;
            public Action Act;
            public bool Accent;
            public Vector2 Home;
            public float Delay, Hover;
            public CanvasGroup Group;
        }

        protected RectTransform Root;
        private Canvas _canvas;
        private CanvasScaler _scaler;
        private CanvasGroup _group;
        private RawImage _backdrop;
        private Texture2D _shot;
        protected readonly List<Button> Buttons = new List<Button>();
        protected float OpenAt, CloseAt = -1f;
        private Action _then;
        private bool _waitingShot;

        // the canvas is its own object, so it does not go with the overlay by itself
        protected virtual void OnDestroy()
        {
            if (Root) Destroy(Root.gameObject);
            if (_shot) Destroy(_shot);
        }

        public bool IsOpen => Root && Root.gameObject.activeSelf;

        protected bool Closing => CloseAt >= 0f;

        protected float T => Time.unscaledTime - OpenAt;

        // false: the game stays visible behind the dim instead of a blurred grey copy of it.
        protected virtual bool GrabBackdrop => true;

        protected virtual float DimAlpha => 0.38f;

        // false: the blurred backdrop keeps its colours (liquid glass over the game) instead of going grey.
        protected virtual bool BackdropGrey => true;

        protected virtual float BackdropBrightness => 0.6f;

        // false: the game stays sharp behind; the blurred copy is shown only inside the glass (frosted glass panels)
        protected virtual bool ShowBackdrop => true;

        private readonly List<RawImage> _frosts = new List<RawImage>();

        // ---- building ----

        protected void BuildCanvas(string name, int order)
        {
            var go = new GameObject("ADOFAIOverlayer." + name);
            DontDestroyOnLoad(go);
            _canvas = go.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = order;
            _scaler = go.AddComponent<CanvasScaler>();
            _scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            _scaler.matchWidthOrHeight = 1f;
            _group = go.AddComponent<CanvasGroup>();
            _group.blocksRaycasts = false;
            Root = (RectTransform)go.transform;
            _backdrop = ElementView.NewRect("Backdrop", Root).gameObject.AddComponent<RawImage>();
            _backdrop.raycastTarget = false;
            Stretch(_backdrop.rectTransform);
            Image dim = Rect(Root, "Dim", new Color(0f, 0f, 0f, DimAlpha), false);
            Stretch(dim.rectTransform);
            go.SetActive(false);
        }

        protected static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        // Anchored at (ax, ay) of the screen, placed at pos from there, sized w x h, pivot in the middle.
        protected static RectTransform Place(RectTransform rt, float ax, float ay, Vector2 pos, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(ax, ay);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        protected static Image Rect(RectTransform parent, string name, Color c, bool rounded = true)
        {
            Image img = ElementView.NewRect(name, parent).gameObject.AddComponent<Image>();
            if (rounded)
            {
                img.sprite = Sprites.Round;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 24f / Corner;
            }
            img.color = c;
            img.raycastTarget = false;
            return img;
        }

        protected TextMeshProUGUI Text(RectTransform parent, string name, string text, float size, Color c, TextAlignmentOptions align, bool bold = false)
        {
            TextMeshProUGUI t = ElementView.NewRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            t.font = ResultCard.UiFont(Overlay.Instance);
            t.fontSize = size;
            t.color = c;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.richText = true;
            t.raycastTarget = false;
            t.fontStyle = FontStyles.Normal; // Gmarket Sans Medium only: no fake bold
            t.text = text;
            return t;
        }

        protected Button AddButton(RectTransform parent, string label, float ax, float ay, Vector2 pos, float w, float h, float delay, Action act,
            bool accent = false, float fontSize = 20f)
        {
            RectTransform rt = Place(ElementView.NewRect("Button", parent), ax, ay, pos, w, h);
            var b = new Button { Rt = rt, Act = act, Accent = accent, Home = pos, Delay = delay, Group = rt.gameObject.AddComponent<CanvasGroup>() };
            b.Bg = Glass(rt, accent);
            b.Label = Text(rt, "Label", label, fontSize, accent ? Color.white : new Color(1f, 1f, 1f, 0.92f), TextAlignmentOptions.Center, true);
            Stretch(b.Label.rectTransform);
            Buttons.Add(b);
            return b;
        }

        // Glass: a soft shadow, a body that masks (rounded), inside it the blurred game (Frost, kept lined up with the
        // screen so it reads as frosted glass over what's behind) under a light white tint, a sheen fading down from the
        // top edge, and a thin bright rim. The accent kind is the gradient instead. Returns the tint (the accent body),
        // whose colour the hover animates.
        protected static Image Glass(RectTransform rt, bool accent = false)
        {
            Image shadow = Rect(rt, "Shadow", new Color(0f, 0f, 0f, 0.22f));
            shadow.pixelsPerUnitMultiplier = 24f / (Corner + 10f);
            Stretch(shadow.rectTransform);
            shadow.rectTransform.offsetMin = new Vector2(-6f, -12f);
            shadow.rectTransform.offsetMax = new Vector2(6f, 2f);
            Image body = Rect(rt, "Glass", accent ? Color.white : new Color(1f, 1f, 1f, 0.03f));
            if (accent) body.sprite = AccentSprite;
            Stretch(body.rectTransform);
            body.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            Image tint = body;
            if (!accent)
            {
                RawImage frost = ElementView.NewRect("Frost", body.rectTransform).gameObject.AddComponent<RawImage>();
                frost.raycastTarget = false;
                frost.gameObject.SetActive(false);
                tint = Rect(body.rectTransform, "Tint", new Color(1f, 1f, 1f, 0.1f), false);
                Stretch(tint.rectTransform);
            }
            RawImage sheen = ElementView.NewRect("Sheen", body.rectTransform).gameObject.AddComponent<RawImage>();
            sheen.texture = SheenTex;
            sheen.color = new Color(1f, 1f, 1f, accent ? 0.28f : 0.16f);
            sheen.raycastTarget = false;
            RectTransform sr = sheen.rectTransform;
            sr.anchorMin = new Vector2(0f, 0.45f);
            sr.anchorMax = Vector2.one;
            sr.offsetMin = sr.offsetMax = Vector2.zero;
            Image rim = Rect(rt, "Rim", new Color(1f, 1f, 1f, accent ? 0.45f : 0.3f));
            rim.sprite = RimSprite;
            Stretch(rim.rectTransform);
            return tint;
        }

        private static Texture2D _sheen;
        private static Sprite _rim, _accent;

        // White at the top fading to nothing at the bottom.
        private static Texture2D SheenTex
        {
            get
            {
                if (_sheen) return _sheen;
                _sheen = new Texture2D(1, 32, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < 32; y++) _sheen.SetPixel(0, y, new Color(1f, 1f, 1f, Mathf.Pow(y / 31f, 2f)));
                _sheen.Apply();
                return _sheen;
            }
        }

        // 1.5px rounded outline at the same corner as the glass; 9-sliced.
        private static Sprite RimSprite
        {
            get
            {
                if (_rim) return _rim;
                const int r = 14, n = r * 2 + 2;
                var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float cx = Mathf.Clamp(x + 0.5f, r + 1f, n - r - 1f), cy = Mathf.Clamp(y + 0.5f, r + 1f, n - r - 1f);
                    float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy)) - r;
                    // brighter along the top half, like light catching the upper edge
                    float light = Mathf.Lerp(0.55f, 1f, y / (n - 1f));
                    t.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - d) * Mathf.Clamp01(d + 2f) * light));
                }
                t.Apply();
                _rim = Sprite.Create(t, new UnityEngine.Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(r + 1, r + 1, r + 1, r + 1));
                return _rim;
            }
        }

        // Rounded rectangle with a red to pink gradient left to right; 9-sliced so the middle stretches.
        private static Sprite AccentSprite
        {
            get
            {
                if (_accent) return _accent;
                const int r = 14, w = 64, h = r * 2 + 2;
                var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float cx = Mathf.Clamp(x + 0.5f, r, w - r), cy = Mathf.Clamp(y + 0.5f, r, h - r);
                    float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy)) - r;
                    Color c = Color.Lerp(AccentA, AccentB, x / (w - 1f));
                    t.SetPixel(x, y, new Color(c.r, c.g, c.b, Mathf.Clamp01(0.5f - d)));
                }
                t.Apply();
                _accent = Sprite.Create(t, new UnityEngine.Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(r, r, r, r));
                return _accent;
            }
        }

        // ---- opening / closing ----

        // Grabs the screen for the backdrop first (with this screen still hidden), then shows.
        protected void OpenScreen()
        {
            if (IsOpen && !Closing) return;
            CloseAt = -1f;
            _then = null;
            _waitingShot = true;
            Root.gameObject.SetActive(true);
            _group.alpha = 0f;
            Overlay o = Overlay.Instance;
            _backdrop.enabled = GrabBackdrop;
            if (!o || !GrabBackdrop)
            {
                ShotReady(null);
                return;
            }
            o.StartCoroutine(o.GrabScreen(tex =>
            {
                Texture2D bg = null;
                try
                {
                    if (tex) bg = ResultCard.BackdropOf(tex, BackdropBrightness, BackdropGrey);
                }
                catch (Exception e)
                {
                    Main.LogError("Client screen backdrop failed", e);
                }
                if (tex) Destroy(tex);
                ShotReady(bg);
            }));
        }

        private void ShotReady(Texture2D bg)
        {
            if (_shot) Destroy(_shot);
            _shot = bg;
            _backdrop.texture = bg;
            _backdrop.color = bg ? Color.white : new Color(0.05f, 0.05f, 0.07f, 1f);
            if (!GrabBackdrop || !ShowBackdrop) _backdrop.enabled = false;
            _frosts.Clear();
            foreach (RawImage f in Root.GetComponentsInChildren<RawImage>(true))
            {
                if (f.name != "Frost") continue;
                f.texture = bg;
                f.gameObject.SetActive(bg);
                if (bg) _frosts.Add(f);
            }
            AlignFrost();
            _waitingShot = false;
            OpenAt = Time.unscaledTime;
        }

        protected void CloseScreen(Action then = null)
        {
            if (!IsOpen || Closing) return;
            CloseAt = Time.unscaledTime;
            _then = then;
        }

        protected void HideNow()
        {
            if (Root) Root.gameObject.SetActive(false);
            CloseAt = -1f;
        }

        protected abstract void Animate(float t, float alpha);

        // Each frost image covers exactly the screen, wherever its glass is, so the glass shows what's behind it.
        private void AlignFrost()
        {
            var centre = new Vector3(Screen.width / 2f, Screen.height / 2f, 0f);
            foreach (RawImage f in _frosts)
            {
                RectTransform r = f.rectTransform, p = (RectTransform)r.parent;
                Vector3 ls = p.lossyScale;
                if (ls.x <= 0f || ls.y <= 0f) continue;
                r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
                r.sizeDelta = new Vector2(Screen.width / ls.x, Screen.height / ls.y);
                r.rotation = Quaternion.identity;
                r.position = centre;
            }
        }

        protected virtual void Update()
        {
            if (!IsOpen) return;
            float scale = Mathf.Clamp(Main.Settings.ClientScale, 0.6f, 1.6f);
            _scaler.referenceResolution = new Vector2(1920f / (scale * BaseScale), 1080f / (scale * BaseScale));
            if (_waitingShot)
            {
                _group.alpha = 0f;
                return;
            }
            float now = Time.unscaledTime, t = now - OpenAt;
            float leave = Closing ? Brand.OutCubic((now - CloseAt) / 0.3f) : 0f;
            _group.alpha = Brand.OutCubic(t / 0.4f) * (1f - leave);
            float zoom = 1.04f + 0.03f * Mathf.Sin(now * 0.08f) - 0.04f * (1f - Brand.OutCubic(t / 1.2f)) + 0.03f * leave;
            _backdrop.rectTransform.localScale = new Vector3(zoom, zoom, 1f);

            Vector2 mouse = Input.mousePosition;
            bool click = Input.GetMouseButtonDown(0);
            Button hit = null;
            foreach (Button b in Buttons)
            {
                if (!b.Rt.gameObject.activeInHierarchy) continue;
                float u = t - b.Delay;
                b.Group.alpha = Mathf.Clamp01(u * 4f);
                bool over = !Closing && RectTransformUtility.RectangleContainsScreenPoint(b.Rt, mouse, null);
                b.Hover = Mathf.MoveTowards(b.Hover, over ? 1f : 0f, Time.unscaledDeltaTime * 8f);
                float e = Brand.OutCubic(b.Hover);
                b.Rt.anchoredPosition = b.Home + new Vector2(0f, -22f * (1f - Brand.Spring(u, 1.7f, 8.5f)) + 3f * e);
                b.Bg.color = b.Accent ? Color.Lerp(new Color(0.9f, 0.9f, 0.9f), Color.white, e) : new Color(1f, 1f, 1f, 0.1f + 0.08f * e);
                if (over && click && u > 0.1f) hit = b;
            }
            Animate(t, _group.alpha);
            if (_frosts.Count > 0) AlignFrost();
            if (hit != null) hit.Act?.Invoke();

            if (Closing && now - CloseAt > 0.32f)
            {
                HideNow();
                AsyncInputManager.ClearKeys(); // the click / key that closed it must not become a hit
                Action then = _then;
                _then = null;
                try
                {
                    then?.Invoke();
                }
                catch (Exception e)
                {
                    Main.LogError("Client screen action failed", e);
                }
            }
        }

        // ---- the app icon in uGUI (same drawing as Brand.DrawIcon) ----

        protected class Icon
        {
            private readonly RectTransform _ice, _iceGlow;
            private readonly float _orbit;

            public Icon(RectTransform parent, float ax, float ay, Vector2 pos, float size)
            {
                RectTransform root = Place(ElementView.NewRect("Icon", parent), ax, ay, pos, size, size);
                RawImage tile = ElementView.NewRect("Tile", root).gameObject.AddComponent<RawImage>();
                tile.texture = Brand.IconTile;
                tile.raycastTarget = false;
                Stretch(tile.rectTransform);
                _orbit = size * 0.27f;
                float planet = size * 0.17f;
                RawImage ring = ElementView.NewRect("Orbit", root).gameObject.AddComponent<RawImage>();
                ring.texture = Brand.Orbit;
                ring.raycastTarget = false;
                Place(ring.rectTransform, 0.5f, 0.5f, Vector2.zero, _orbit * 2f, _orbit * 2f);
                Glow(root, Vector2.zero, planet * 3f, new Color(1f, 0.27f, 0.22f, 0.45f));
                _iceGlow = Glow(root, Vector2.zero, planet * 2.8f, new Color(0.25f, 0.58f, 1f, 0.45f));
                Disc(root, Vector2.zero, planet, new Color(1f, 0.27f, 0.22f));
                _ice = Disc(root, Vector2.zero, planet * 0.92f, new Color(0.25f, 0.58f, 1f));
            }

            private static RectTransform Glow(RectTransform p, Vector2 pos, float s, Color c)
            {
                RawImage g = ElementView.NewRect("Glow", p).gameObject.AddComponent<RawImage>();
                g.texture = Brand.Glow;
                g.color = c;
                g.raycastTarget = false;
                return Place(g.rectTransform, 0.5f, 0.5f, pos, s, s);
            }

            private static RectTransform Disc(RectTransform p, Vector2 pos, float s, Color c)
            {
                Image d = ElementView.NewRect("Planet", p).gameObject.AddComponent<Image>();
                d.sprite = Sprites.Circle;
                d.color = c;
                d.raycastTarget = false;
                return Place(d.rectTransform, 0.5f, 0.5f, pos, s, s);
            }

            public void Tick(float t)
            {
                float a = t * Mathf.PI * 1.2f;
                var p = new Vector2(Mathf.Cos(a) * _orbit, Mathf.Sin(a) * _orbit);
                _ice.anchoredPosition = p;
                _iceGlow.anchoredPosition = p;
            }
        }

        // The mod window (UMM, Ctrl+F10).
        protected static void OpenModWindow()
        {
            try
            {
                UnityModManagerNet.UnityModManager.UI.Instance?.ToggleWindow(true);
            }
            catch (Exception e)
            {
                Main.LogError("Opening the mod window failed", e);
            }
        }
    }
}
