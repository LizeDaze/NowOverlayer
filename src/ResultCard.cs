using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace NowOverlayer
{
    // Result screens in a "liquid glass" look. Right before one appears the screen is grabbed (without the overlay),
    // shrunk and blurred; every glass panel shows the part of that blur that lies behind it, slightly magnified like
    // a lens, under a faint white tint, a top sheen, a thin bright rim and a light sweep.
    //   Clear: a glass slab over the right side (diagonal edge) with song, judgement counts, X-Accuracy and rank.
    //   Death: a small glass card that flies in from the right edge and settles near it.
    // The clear board plays ResultSfx.Clear when it starts to move; the death card is silent.
    public class ResultCard
    {
        public class Data
        {
            public bool Cleared;
            public string Title;
            public float Progress, XAcc, Acc, Best, Time;
            public int MaxCombo;
            public int[] Hits;
            public bool FullRun, NewBestProgress, NewBestXAcc, FirstClear;
            public float MapBestXAcc;
        }

        private const float DW = 1920f, DH = 1080f; // design space, scaled to the screen

        private static readonly Color White = Color.white;
        private static readonly Color Soft = new Color(1f, 1f, 1f, 0.62f);

        // Count colors per row (XPerfect, Perfect, E.Perfect, L.Perfect, Overload, Early!, Late!, Too early, Too late,
        // Miss), the same as the overlay's 판정 개수 item.
        private static string RowColor(int i)
        {
            switch (i)
            {
                case 0:
                case 1: return Snapshot.PerfectColor;
                case 2:
                case 3: return Snapshot.LittleColor;
                case 5:
                case 6: return Snapshot.VeryColor;
                case 7:
                case 8: return Snapshot.TooColor;
                default: return Snapshot.JudgementBase;
            }
        }

        private static bool Korean => RDString.language == SystemLanguage.Korean;

        private readonly Overlay _o;
        private readonly Board _board;
        private readonly MiniCard _mini;

        public ResultCard(Transform parent, Overlay o)
        {
            _o = o;
            LoadFonts(o);
            _mini = new MiniCard(parent, this);
            _board = new Board(parent, this);
        }

        // delay: seconds before the result starts to appear
        public void Show(Data d, float seconds, float delay = 0f)
        {
            Hide();
            if (d.Cleared) _board.Show(d, seconds, delay);
            else _mini.Show(d, seconds, delay);
        }

        public void Hide()
        {
            _board.Hide();
            _mini.Hide();
        }

        public void Destroy()
        {
            UnityEngine.Object.Destroy(_board.Root.gameObject);
            UnityEngine.Object.Destroy(_mini.Root.gameObject);
        }

        public void Tick()
        {
            _board.Tick();
            _mini.Tick();
        }

        // ---- screen grab -> small blurred texture ----

        private static Texture2D _blur;
        private int _grabGen;

        // Grabs the screen without the overlay, then calls back with the blur (null if the grab failed).
        private void Grab(Action<Texture2D> done)
        {
            int gen = ++_grabGen;
            _o.StartCoroutine(_o.GrabScreen(tex =>
            {
                Texture2D blur = null;
                try
                {
                    if (tex) blur = Blur(tex);
                }
                catch (Exception e)
                {
                    Main.LogError("Result blur failed", e);
                }
                if (tex) UnityEngine.Object.Destroy(tex);
                if (gen == _grabGen) done(blur);
            }));
        }

        // Halves the image on the GPU three times (1/8), reads it back and box-blurs it a few times.
        private static Texture2D Blur(Texture2D src)
        {
            int w = Mathf.Max(8, src.width / 8), h = Mathf.Max(8, src.height / 8);
            RenderTexture a = RenderTexture.GetTemporary(src.width / 2, src.height / 2, 0);
            RenderTexture b = RenderTexture.GetTemporary(src.width / 4, src.height / 4, 0);
            RenderTexture c = RenderTexture.GetTemporary(w, h, 0);
            a.filterMode = b.filterMode = c.filterMode = FilterMode.Bilinear;
            Graphics.Blit(src, a);
            Graphics.Blit(a, b);
            Graphics.Blit(b, c);
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = c;
            if (!_blur || _blur.width != w || _blur.height != h)
            {
                if (_blur) UnityEngine.Object.Destroy(_blur);
                _blur = new Texture2D(w, h, TextureFormat.RGB24, false)
                    { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            }
            _blur.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(a);
            RenderTexture.ReleaseTemporary(b);
            RenderTexture.ReleaseTemporary(c);

            Color32[] px = _blur.GetPixels32();
            var tmp = new Color32[px.Length];
            for (int pass = 0; pass < 3; pass++)
            {
                BoxBlur(px, tmp, w, h, 3, true);
                BoxBlur(tmp, px, w, h, 3, false);
            }
            // a touch more color, like light through glass
            for (int i = 0; i < px.Length; i++)
            {
                Color32 p = px[i];
                int l = (p.r * 3 + p.g * 6 + p.b) / 10;
                px[i] = new Color32(Sat(p.r, l), Sat(p.g, l), Sat(p.b, l), 255);
            }
            _blur.SetPixels32(px);
            _blur.Apply();
            return _blur;
        }

        private static byte Sat(byte v, int l) => (byte)Mathf.Clamp(l + (v - l) * 13 / 10, 0, 255);

        private static void BoxBlur(Color32[] src, Color32[] dst, int w, int h, int r, bool horizontal)
        {
            int n = r * 2 + 1;
            for (int line = 0, lines = horizontal ? h : w; line < lines; line++)
            {
                int len = horizontal ? w : h;
                int sr = 0, sg = 0, sb = 0;
                for (int k = -r; k <= r; k++)
                {
                    Color32 p = src[Idx(line, Mathf.Clamp(k, 0, len - 1), w, horizontal)];
                    sr += p.r;
                    sg += p.g;
                    sb += p.b;
                }
                for (int i = 0; i < len; i++)
                {
                    dst[Idx(line, i, w, horizontal)] = new Color32((byte)(sr / n), (byte)(sg / n), (byte)(sb / n), 255);
                    Color32 add = src[Idx(line, Mathf.Min(i + r + 1, len - 1), w, horizontal)];
                    Color32 sub = src[Idx(line, Mathf.Max(i - r, 0), w, horizontal)];
                    sr += add.r - sub.r;
                    sg += add.g - sub.g;
                    sb += add.b - sub.b;
                }
            }
        }

        private static int Idx(int line, int i, int w, bool horizontal) => horizontal ? line * w + i : i * w + line;

        // ---- sound ----

        private static AudioClip _clearClip;
        private AudioSource _audio;

        private void PlayClear()
        {
            if (!Main.Settings.ResultSound) return;
            try
            {
                AudioClip clip = _clearClip ? _clearClip : _clearClip = Clip("NowResultClear", ResultSfx.Clear());
                if (!_audio)
                {
                    _audio = _o.gameObject.AddComponent<AudioSource>();
                    _audio.playOnAwake = false;
                    _audio.spatialBlend = 0f;
                    _audio.ignoreListenerPause = true;
                }
                _audio.PlayOneShot(clip, Main.Settings.ResultSoundVolume);
            }
            catch (Exception e)
            {
                Main.LogError("Result sound failed", e);
            }
        }

        // Called through reflection: AudioClip.Create / SetData also have Span overloads (netstandard 2.1) that this
        // net48 project cannot even resolve against.
        private static AudioClip Clip(string name, float[] data)
        {
            var create = typeof(AudioClip).GetMethod("Create", new[] { typeof(string), typeof(int), typeof(int), typeof(int), typeof(bool) });
            var setData = typeof(AudioClip).GetMethod("SetData", new[] { typeof(float[]), typeof(int) });
            var c = (AudioClip)create.Invoke(null, new object[] { name, data.Length, 1, ResultSfx.Rate, false });
            setData.Invoke(c, new object[] { data, 0 });
            return c;
        }

        // ---- fonts ----

        private static TMP_FontAsset _font;
        private static Material _glowMat;

        private static void LoadFonts(Overlay o)
        {
            if (_font) return;
            string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            _font = Create(Path.Combine(Settings.FontFolder, "Gmarket Sans Medium.ttf"))
                    ?? Create(Path.Combine(fonts, "malgunbd.ttf")) ?? o.Font;
            _glowMat = Glow(_font);
        }

        private static TMP_FontAsset Create(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                TMP_FontAsset f = TMP_FontAsset.CreateFontAsset(path, 0, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024);
                if (f) f.fallbackFontAssetTable = new List<TMP_FontAsset> { RDConstants.data.koreanFontTMPro, RDConstants.data.japaneseFontTMPro, RDConstants.data.chineseFontTMPro };
                return f;
            }
            catch (Exception e)
            {
                Main.LogError("Result font failed: " + path, e);
                return null;
            }
        }

        // Soft colored glow under the rank letter; its color is set per result.
        private static Material Glow(TMP_FontAsset f)
        {
            try
            {
                var m = new Material(f.material);
                var mobileSdf = typeof(ShaderUtilities).GetProperty("ShaderRef_MobileSDF")?.GetValue(null) as Shader;
                if (mobileSdf) m.shader = mobileSdf;
                m.EnableKeyword(ShaderUtilities.Keyword_Underlay);
                m.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(1f, 1f, 1f, 0.5f));
                m.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0f);
                m.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, 0f);
                m.SetFloat(ShaderUtilities.ID_UnderlayDilate, 0.7f);
                m.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 1f);
                return m;
            }
            catch (Exception e)
            {
                Main.LogError("Result glow failed", e);
                return null;
            }
        }

        // ---- sprites ----

        private static Sprite _rim, _sheen, _shine, _edgeSheen;

        // 1.5px white rounded outline, 9-sliced like Sprites.Round.
        private static Sprite Rim
        {
            get
            {
                if (_rim) return _rim;
                const int r = 24, size = r * 2 + 2;
                var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float cx = Mathf.Clamp(x + 0.5f, r + 1f, size - r - 1f), cy = Mathf.Clamp(y + 0.5f, r + 1f, size - r - 1f);
                    float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy)) - r;
                    float a = Mathf.Clamp01(0.5f - d) * Mathf.Clamp01(d + 2f);
                    t.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
                t.Apply();
                _rim = Sprite.Create(t, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(r, r, r, r));
                return _rim;
            }
        }

        // White at the top fading to nothing at the bottom.
        private static Sprite Sheen => _sheen ? _sheen : _sheen = Gradient(1, 64, (x, y) => Mathf.Pow(y, 2.2f));

        // White at the left fading to nothing on the right (inner sheen along the slab's edge).
        private static Sprite EdgeSheen => _edgeSheen ? _edgeSheen : _edgeSheen = Gradient(64, 1, (x, y) => (1f - x) * (1f - x));

        // A soft vertical bar of light (for the sweep).
        private static Sprite Shine => _shine ? _shine : _shine = Gradient(64, 1, (x, y) => Mathf.Exp(-Mathf.Pow((x - 0.5f) * 4.5f, 2f)));

        private static Sprite Gradient(int w, int h, Func<float, float, float> alpha)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false)
                { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                t.SetPixel(x, y, new Color(1f, 1f, 1f, alpha(w > 1 ? x / (w - 1f) : 0f, h > 1 ? y / (h - 1f) : 0f)));
            t.Apply();
            return Sprite.Create(t, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
        }

        // ---- building blocks ----

        private static Image Box(RectTransform parent, string name, Color c, float radius = 10f, Sprite sprite = null)
        {
            RectTransform rt = ElementView.NewRect(name, parent);
            Image img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite ? sprite : Sprites.Round;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 24f / Mathf.Max(1f, radius); // the sprite's corner is 24px
            img.color = c;
            img.raycastTarget = false;
            return img;
        }

        private static TextMeshProUGUI Text(RectTransform parent, string name, float size, TextAlignmentOptions align, Color color, bool bold = false)
        {
            RectTransform rt = ElementView.NewRect(name, parent);
            TextMeshProUGUI t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.font = _font;
            t.fontSize = size;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            t.richText = true;
            t.color = color;
            if (bold) t.fontStyle = FontStyles.Bold;
            return t;
        }

        // Put rt's (pivotX, pivotY) corner at (x, y) in parent coordinates (origin = parent center).
        private static void Place(RectTransform rt, float x, float y, float pivotX, float pivotY, float w = -1f, float h = -1f)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(pivotX, pivotY);
            if (w >= 0f) rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, y);
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
        }

        // A frosted glass panel. Content goes into Root (above the glass); Root is what gets animated.
        private class Glass
        {
            public readonly RectTransform Root;
            public readonly CanvasGroup Group;
            private readonly RectTransform _body, _shine;
            private readonly Image _shineImg, _tint, _frost;
            private readonly RawImage _blur;
            private readonly Vector2 _size;
            public readonly Vector2 Home;
            private static readonly Vector3[] Corners = new Vector3[4];

            public Glass(RectTransform parent, string name, Vector2 center, Vector2 size, float radius)
            {
                _size = size;
                Home = center;
                Root = ElementView.NewRect(name, parent);
                Place(Root, center.x, center.y, 0.5f, 0.5f, size.x, size.y);
                Group = Root.gameObject.AddComponent<CanvasGroup>();

                Image shadow = Box(Root, "Shadow", new Color(0f, 0f, 0f, 0.16f), radius + 30f);
                Place(shadow.rectTransform, 0f, -18f, 0.5f, 0.5f, size.x + 40f, size.y + 40f);

                Image body = Box(Root, "Glass", Color.white, radius);
                _body = body.rectTransform;
                Stretch(_body);
                body.gameObject.AddComponent<Mask>().showMaskGraphic = false;
                _blur = ElementView.NewRect("Blur", _body).gameObject.AddComponent<RawImage>();
                _blur.raycastTarget = false;
                Stretch(_blur.rectTransform);
                _tint = ElementView.NewRect("Tint", _body).gameObject.AddComponent<Image>();
                _tint.raycastTarget = false;
                Stretch(_tint.rectTransform);
                _frost = ElementView.NewRect("Frost", _body).gameObject.AddComponent<Image>();
                _frost.raycastTarget = false;
                _frost.color = new Color(1f, 1f, 1f, 0.04f);
                Stretch(_frost.rectTransform);
                Image sheen = Box(_body, "Sheen", new Color(1f, 1f, 1f, 0.13f), 1f, Sheen);
                sheen.type = Image.Type.Simple;
                Place(sheen.rectTransform, 0f, size.y / 2f, 0.5f, 1f, size.x, Mathf.Min(220f, size.y * 0.55f));
                _shineImg = Box(_body, "Shine", new Color(1f, 1f, 1f, 0f), 1f, Shine);
                _shineImg.type = Image.Type.Simple;
                _shine = _shineImg.rectTransform;
                Place(_shine, -size.x, 0f, 0.5f, 0.5f, 220f, size.y * 2.2f);
                _shine.localRotation = Quaternion.Euler(0f, 0f, -18f);

                Image rim = Box(Root, "Rim", new Color(1f, 1f, 1f, 0.5f), radius, Rim);
                Stretch(rim.rectTransform);
            }

            // Shows the blurred screen behind the panel at the panel opacity setting, magnified a little like a lens.
            public void Refract(Texture tex)
            {
                float alpha = Main.Settings.ResultPanelAlpha;
                _blur.enabled = tex;
                _tint.color = new Color(0.02f, 0.02f, 0.05f, (tex ? 0.22f : 0.6f) * Mathf.Min(1f, alpha * 2f));
                if (!tex) return;
                _blur.texture = tex;
                _blur.color = new Color(1f, 1f, 1f, alpha);
                _body.GetWorldCorners(Corners);
                float sw = Mathf.Max(1f, Screen.width), sh = Mathf.Max(1f, Screen.height);
                var r = new Rect(Corners[0].x / sw, Corners[0].y / sh, (Corners[2].x - Corners[0].x) / sw, (Corners[2].y - Corners[0].y) / sh);
                const float lens = 0.94f;
                _blur.uvRect = new Rect(r.center.x - r.width * lens / 2f, r.center.y - r.height * lens / 2f, r.width * lens, r.height * lens);
            }

            // Rises out of a soft spring: fades in, slides up 46 and grows from 94%.
            public void Appear(float t, float delay)
            {
                float u = t - delay;
                float s = u <= 0f ? 0f : Spring(u, 1.5f, 8f);
                Group.alpha = OutCubic(Mathf.Clamp01(u / 0.32f));
                Root.anchoredPosition = Home + new Vector2(0f, -46f * (1f - s));
                float sc = Mathf.LerpUnclamped(0.94f, 1f, s);
                Root.localScale = new Vector3(sc, sc, 1f);
            }

            // One band of light across the glass.
            public void Sweep(float t, float start)
            {
                float p = (t - start) / 0.85f;
                if (p < 0f || p > 1f)
                {
                    _shineImg.color = new Color(1f, 1f, 1f, 0f);
                    return;
                }
                float e = p < 0.5f ? 4f * p * p * p : 1f - Mathf.Pow(-2f * p + 2f, 3f) / 2f;
                _shine.anchoredPosition = new Vector2(Mathf.Lerp(-_size.x / 2f - 260f, _size.x / 2f + 260f, e), 0f);
                _shineImg.color = new Color(1f, 1f, 1f, 0.2f * Mathf.Sin(p * Mathf.PI));
            }
        }

        // ---- rank ----

        private struct Grade
        {
            public string Letter, Type;
            public Color Top, Bottom;
        }

        private static Grade Rank(Data d, int[] c)
        {
            bool allX = c[1] + c[2] + c[3] + c[4] + c[5] + c[6] + c[7] + c[8] + c[9] == 0;
            bool fullPerfect = c[4] + c[5] + c[6] + c[7] + c[8] + c[9] == 0;
            string type = allX ? "ALL XPERFECT" : fullPerfect ? (Korean ? "완벽한 플레이" : "PURE PERFECT") : (Korean ? "클리어" : "CLEAR");
            float x = d.XAcc * 100f;
            if (allX) return new Grade { Letter = "X", Type = type, Top = Color.white, Bottom = Snapshot.Hex("6FE9FF") };
            if (x >= 99.5f) return new Grade { Letter = "SS", Type = type, Top = Snapshot.Hex("FFF3B0"), Bottom = Snapshot.Hex("FFB300") };
            if (x >= 99f) return new Grade { Letter = "S+", Type = type, Top = Snapshot.Hex("FFE680"), Bottom = Snapshot.Hex("FF9D00") };
            if (x >= 97f) return new Grade { Letter = "S", Type = type, Top = Snapshot.Hex("FFD966"), Bottom = Snapshot.Hex("F08C00") };
            if (x >= 94f) return new Grade { Letter = "A", Type = type, Top = Snapshot.Hex("B6FF9E"), Bottom = Snapshot.Hex("2FCB4F") };
            if (x >= 90f) return new Grade { Letter = "B", Type = type, Top = Snapshot.Hex("A9E4FF"), Bottom = Snapshot.Hex("2F8FE0") };
            if (x >= 80f) return new Grade { Letter = "C", Type = type, Top = Snapshot.Hex("D9C2FF"), Bottom = Snapshot.Hex("8A5CE6") };
            return new Grade { Letter = "D", Type = type, Top = Snapshot.Hex("D0D0DA"), Bottom = Snapshot.Hex("7A7A8A") };
        }

        private static int[] Counts(int[] h) => new[]
        {
            Judge.Get(h, Judge.XPerfect) + Judge.Get(h, Judge.Auto),
            Judge.Get(h, Judge.PerfectMinus) + Judge.Get(h, Judge.PerfectPlus) + Judge.Get(h, Judge.Perfect), // older game: one Perfect
            Judge.Get(h, Judge.EarlyPerfect),
            Judge.Get(h, Judge.LatePerfect),
            Judge.Get(h, Judge.FailOverload),
            Judge.Get(h, Judge.VeryEarly),
            Judge.Get(h, Judge.VeryLate),
            Judge.Get(h, Judge.TooEarly),
            Judge.Get(h, Judge.TooLate),
            Judge.Get(h, Judge.FailMiss)
        };

        private static void SplitTitle(string title, out string song, out string artist)
        {
            title = title ?? "";
            int dash = title.IndexOf(" - ", StringComparison.Ordinal);
            song = dash > 0 ? title.Substring(dash + 3) : (title.Length > 0 ? title : "A Dance of Fire and Ice");
            artist = dash > 0 ? title.Substring(0, dash) : "";
        }

        // ---- clear: glass slab over the right side of the screen ----

        // The slab's left edge is a diagonal from (1395, 0) to (1040, 1080) on a 1920x1080 screen. Right of it the
        // screen is frosted at Settings.ResultPanelAlpha; left of it the game stays clear. Texts sit in a column on
        // the slab: song, the judgement counts in three lines, X-Accuracy, rank.
        private class Board
        {
            private const float EdgeTopX = 435f, EdgeBottomX = 80f; // design x of the edge at the top / bottom
            private const float SlabSize = 3200f, ColX = 390f, ColW = 540f, MidX = 610f;

            public readonly RectTransform Root;
            private readonly ResultCard _owner;
            private readonly Canvas _canvas;
            private readonly CanvasGroup _group;
            private readonly RectTransform _space, _slab, _slabBlur;
            private readonly RawImage _blurImg;
            private readonly Image _tint, _frost;
            private readonly float _angle;
            private readonly TextMeshProUGUI _title, _accLabel, _acc, _rankLabel, _rank;
            private readonly TextMeshProUGUI[] _lines = new TextMeshProUGUI[3];
            private readonly List<Item> _items = new List<Item>();
            private readonly RectTransform _rankRt;

            private class Item
            {
                public RectTransform Rt;
                public CanvasGroup Group;
                public Vector2 Home;
                public float At;
                public bool Centered; // kept in the middle of the glass that is visible at its height
            }

            private Texture2D _shot;
            private bool _full, _waiting, _grabbing;
            private float _startAt, _shownAt, _until, _seconds, _acc01;
            private readonly int[] _counts = new int[10];

            public Board(Transform parent, ResultCard owner)
            {
                _owner = owner;
                Root = ElementView.NewRect("Result", parent);
                Stretch(Root);
                _canvas = Root.gameObject.AddComponent<Canvas>();
                _group = Root.gameObject.AddComponent<CanvasGroup>();
                _group.blocksRaycasts = false;

                // 1920x1080 design space, scaled to fit the screen
                _space = ElementView.NewRect("Space", Root);
                Place(_space, 0f, 0f, 0.5f, 0.5f, DW, DH);

                // the slab: a huge rect turned so its left side runs along the diagonal, masking a screen-fixed blur
                _angle = Mathf.Atan2(EdgeTopX - EdgeBottomX, DH) * Mathf.Rad2Deg;
                Image slab = Box(_space, "Slab", Color.white, 1f);
                slab.type = Image.Type.Simple;
                slab.sprite = null;
                _slab = slab.rectTransform;
                Place(_slab, (EdgeTopX + EdgeBottomX) / 2f, 0f, 0f, 0.5f, SlabSize, SlabSize);
                _slab.localRotation = Quaternion.Euler(0f, 0f, -_angle);
                slab.gameObject.AddComponent<Mask>().showMaskGraphic = false;
                _blurImg = ElementView.NewRect("Blur", _slab).gameObject.AddComponent<RawImage>();
                _blurImg.raycastTarget = false;
                _slabBlur = _blurImg.rectTransform;
                _slabBlur.localRotation = Quaternion.Euler(0f, 0f, _angle);
                _tint = Box(_slab, "Tint", new Color(0.02f, 0.02f, 0.05f, 0.22f), 1f);
                _tint.type = Image.Type.Simple;
                _tint.sprite = null;
                Stretch(_tint.rectTransform);
                _frost = Box(_slab, "Frost", new Color(1f, 1f, 1f, 0.04f), 1f);
                _frost.type = Image.Type.Simple;
                _frost.sprite = null;
                Stretch(_frost.rectTransform);
                // liquid glass edge: a soft sheen fading inward and a thin bright rim on the boundary
                Image sheen = Box(_slab, "EdgeSheen", new Color(1f, 1f, 1f, 0.12f), 1f, EdgeSheen);
                sheen.type = Image.Type.Simple;
                Place(sheen.rectTransform, -SlabSize / 2f, 0f, 0f, 0.5f, 160f, SlabSize);
                Image rim = Box(_slab, "Rim", new Color(1f, 1f, 1f, 0.55f), 1f);
                rim.type = Image.Type.Simple;
                rim.sprite = null;
                Place(rim.rectTransform, -SlabSize / 2f, 0f, 0f, 0.5f, 2.5f, SlabSize);

                // texts, top to bottom
                _title = Text(_space, "Title", 46f, TextAlignmentOptions.Top, White, true);
                Place(_title.rectTransform, MidX, 306f, 0.5f, 1f, ColW, 60f);
                _title.overflowMode = TextOverflowModes.Ellipsis;
                Add(_title.rectTransform, 0.22f, true);
                for (int i = 0; i < 3; i++)
                {
                    _lines[i] = Text(_space, "Line" + i, 34f, TextAlignmentOptions.TopLeft, Soft);
                    Place(_lines[i].rectTransform, ColX, 172f - i * 44f, 0f, 1f, ColW, 44f);
                    Add(_lines[i].rectTransform, 0.32f + i * 0.07f);
                }
                _accLabel = Text(_space, "AccLabel", 24f, TextAlignmentOptions.Center, Soft);
                Place(_accLabel.rectTransform, MidX, 18f, 0.5f, 0.5f, ColW, 32f);
                Add(_accLabel.rectTransform, 0.55f, true);
                _acc = Text(_space, "Acc", 96f, TextAlignmentOptions.Center, White, true);
                Place(_acc.rectTransform, MidX, -48f, 0.5f, 0.5f, ColW, 104f);
                Add(_acc.rectTransform, 0.58f, true);
                _rankLabel = Text(_space, "RankLabel", 24f, TextAlignmentOptions.Center, Soft);
                Place(_rankLabel.rectTransform, MidX, -196f, 0.5f, 0.5f, ColW, 32f);
                Add(_rankLabel.rectTransform, 0.64f, true);
                _rank = Text(_space, "Rank", 150f, TextAlignmentOptions.Center, Color.white, true);
                _rankRt = _rank.rectTransform;
                Place(_rankRt, MidX, -300f, 0.5f, 0.5f, ColW, 170f);
                if (_glowMat) _rank.fontSharedMaterial = _glowMat;

                Root.gameObject.SetActive(false);
            }

            private void Add(RectTransform rt, float at, bool centered = false)
            {
                _items.Add(new Item { Rt = rt, Group = rt.gameObject.AddComponent<CanvasGroup>(), Home = rt.anchoredPosition, At = at, Centered = centered });
            }

            // The glass visible at heights top..top-h: from the diagonal edge to the screen's right side (design units),
            // inset by a margin. Wider screens get a wider area, so texts stay in its middle on any aspect ratio.
            private static void GlassSpan(float top, float halfScreenW, out float center, out float width)
            {
                const float margin = 44f;
                float edge = EdgeBottomX + (EdgeTopX - EdgeBottomX) * Mathf.Clamp01((top + DH / 2f) / DH);
                float left = edge + margin, right = Mathf.Max(left + 200f, halfScreenW - margin);
                center = (left + right) / 2f;
                width = right - left;
            }

            public void Show(Data d, float seconds, float delay)
            {
                int[] counts = Counts(d.Hits);
                Grade g = Rank(d, counts);
                bool ko = Korean;
                _full = Main.Settings.ReplaceGameResult;

                string title = d.Title ?? "";
                int dash = title.IndexOf(" - ", StringComparison.Ordinal);
                _title.text = dash > 0 ? title.Substring(dash + 3) : title; // no title: left empty
                Array.Copy(counts, _counts, 10);
                _accLabel.text = ko ? "절대정확도" : "X-Accuracy";
                _rankLabel.text = ko ? "등급" : "Rank";
                _acc01 = d.XAcc;
                _rank.text = g.Letter;
                _rank.fontSize = g.Letter.Length > 1 ? 130f : 150f;
                _rank.enableVertexGradient = true;
                _rank.colorGradient = new VertexGradient(g.Top, g.Top, g.Bottom, g.Bottom);
                if (_glowMat) _glowMat.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(g.Bottom.r, g.Bottom.g, g.Bottom.b, 0.6f));
                SetLines(1f);

                _shot = null;
                _waiting = true;
                _grabbing = false;
                _startAt = UnityEngine.Time.unscaledTime + delay;
                _seconds = seconds;
                Root.gameObject.SetActive(true);
                Root.SetAsLastSibling();
                // over the rest of the overlay and, replacing the game's result, over the game's own UI
                _canvas.overrideSorting = true;
                _canvas.sortingOrder = _full ? 30000 : 200;
                _group.alpha = 0f;
            }

            // The game's order: 빠름 정확 느림 / 너무 빠름 빠름! 느림! / 과부하 놓침 (정확 = XPerfect + Perfect).
            private void SetLines(float k)
            {
                bool ko = Korean;
                int[] c = _counts;
                string N(int v, int row) => "<color=#" + RowColor(row) + "><b>" + Mathf.RoundToInt(v * k).ToString("N0") + "</b></color>";
                const string gap = "    ";
                _lines[0].text = (ko ? "빠름 " : "E.Perfect ") + N(c[2], 2) + gap + (ko ? "정확 " : "Perfect ") + N(c[0] + c[1], 1) + gap + (ko ? "느림 " : "L.Perfect ") + N(c[3], 3);
                _lines[1].text = (ko ? "너무빠름 " : "Too Early ") + N(c[7], 7) + gap + (ko ? "빠름! " : "Early! ") + N(c[5], 5) + gap + (ko ? "느림! " : "Late! ") + N(c[6], 6);
                _lines[2].text = (ko ? "과부하 " : "Overload ") + N(c[4], 4) + gap + (ko ? "놓침 " : "Miss ") + N(c[9] + c[8], 9);
            }

            public void Hide()
            {
                _waiting = _grabbing = false;
                Root.gameObject.SetActive(false);
            }

            public void Tick()
            {
                if (!Root.gameObject.activeSelf) return;
                float now = UnityEngine.Time.unscaledTime;
                if (_waiting)
                {
                    _group.alpha = 0f;
                    if (now < _startAt || _grabbing) return;
                    _grabbing = true;
                    _owner.Grab(tex =>
                    {
                        if (!Root.gameObject.activeSelf) return;
                        _shot = tex;
                        _waiting = _grabbing = false;
                        _shownAt = UnityEngine.Time.unscaledTime;
                        _until = _seconds > 0f ? _shownAt + _seconds : float.MaxValue;
                        _owner.PlayClear();
                    });
                    return;
                }

                float t = now - _shownAt;
                Rect screen = Root.rect;
                float scale = Mathf.Min(screen.width / DW, screen.height / DH);
                _space.localScale = new Vector3(scale, scale, 1f);
                float fadeOut = Mathf.Clamp01((_until - now) / 0.35f);
                bool hidden = _full && (OverlayEditor.Active || OverlayEditor.Opening || (scrController.instance && scrController.instance.paused));
                _group.alpha = hidden ? 0f : fadeOut;

                // the glass slides in from the right edge and frosts over (Toss-like ease-out)
                float e = OutQuint(Mathf.Clamp01(t / 0.6f));
                float alpha = Main.Settings.ResultPanelAlpha;
                var pivot = new Vector2((EdgeTopX + EdgeBottomX) / 2f + (1f - e) * 700f, 0f);
                _slab.anchoredPosition = pivot;
                // keep the blur fixed to the screen while the slab moves: undo the slab's turn and offset
                Vector2 local = Quaternion.Euler(0f, 0f, _angle) * -pivot;
                _slabBlur.anchoredPosition = local - new Vector2(SlabSize / 2f, 0f);
                _slabBlur.sizeDelta = screen.size / Mathf.Max(0.0001f, scale);
                _blurImg.enabled = _shot;
                _blurImg.texture = _shot;
                _blurImg.color = new Color(1f, 1f, 1f, alpha * e);
                _tint.color = new Color(0.02f, 0.02f, 0.05f, (_shot ? 0.22f : 0.6f) * e * Mathf.Min(1f, alpha * 2f));
                _frost.color = new Color(1f, 1f, 1f, 0.04f * e);

                // texts drop in from a little above, one after another
                float halfW = screen.width / Mathf.Max(0.0001f, scale) / 2f, cx, cw;
                foreach (Item it in _items)
                {
                    if (it.Centered)
                    {
                        Vector2 size = it.Rt.sizeDelta;
                        GlassSpan(it.Home.y + size.y * (1f - it.Rt.pivot.y), halfW, out cx, out cw);
                        it.Home = new Vector2(cx, it.Home.y);
                        it.Rt.sizeDelta = new Vector2(cw, size.y);
                    }
                    float u = Mathf.Clamp01((t - it.At) / 0.55f);
                    it.Group.alpha = OutCubic(Mathf.Clamp01(u / 0.6f));
                    it.Rt.anchoredPosition = it.Home + new Vector2(0f, 26f * (1f - OutQuint(u)));
                }
                float k = OutExpo(Mathf.Clamp01((t - 0.32f) / 1f));
                SetLines(k);
                _acc.text = Pct(_acc01 * OutExpo(Mathf.Clamp01((t - 0.58f) / 1f)));

                // the rank pops on the sound's chord, then floats a little
                float r = Mathf.Clamp01((t - (ResultSfx.ClearHit - 0.06f)) / 0.4f);
                float rs = Mathf.LerpUnclamped(1.35f, 1f, OutBack(r));
                _rankRt.localScale = new Vector3(rs, rs, 1f);
                _rank.alpha = Mathf.Clamp01(r * 3f);
                float floatY = t > 1.3f ? Mathf.Sin((t - 1.3f) * 1.8f) * 5f : 0f;
                GlassSpan(-300f + 85f, halfW, out cx, out cw);
                _rankRt.anchoredPosition = new Vector2(cx, -300f + floatY);

                if (now >= _until) Hide();
            }
        }

        // ---- death: small card flying in to the right edge ----

        private class MiniCard
        {
            private const float MW = 600f, MH = 300f, MarginRight = 28f;
            private const float ScreenY = 0.2f; // card center above the screen center, as a share of the height
            private const float LandAt = 0.32f;  // when the card reaches its spot and the F pops in

            private static readonly string[] ShortKo = { "X 정확", "정확", "빠름", "느림", "과부하", "빠름!", "느림!", "너무빠름", "너무느림", "놓침" };
            private static readonly string[] ShortEn = { "XPerf", "Perfect", "E.Perf", "L.Perf", "Overload", "Early!", "Late!", "T.Early", "T.Late", "Miss" };

            public readonly RectTransform Root;
            private readonly ResultCard _owner;
            private readonly Glass _glass;
            private readonly RectTransform _letterRt;
            private readonly TextMeshProUGUI _type, _title, _heroLabel, _hero, _statLabels, _statValues;
            private readonly RectTransform _fill, _best;
            private readonly TextMeshProUGUI[] _counts = new TextMeshProUGUI[10], _labels = new TextMeshProUGUI[10];
            private readonly Image[] _dots = new Image[10];
            private readonly CanvasGroup[] _cells = new CanvasGroup[10];
            private readonly int[] _targets = new int[10];
            private readonly float _trackW;
            private Texture2D _shot;
            private bool _waiting, _grabbing;
            private float _progress, _startAt, _shownAt, _until, _seconds;

            public MiniCard(Transform parent, ResultCard owner)
            {
                _owner = owner;
                Root = ElementView.NewRect("ResultMini", parent);
                Place(Root, 0f, 0f, 0.5f, 0.5f, MW, MH);
                _glass = new Glass(Root, "Glass", Vector2.zero, new Vector2(MW, MH), 36f);
                RectTransform g = _glass.Root;

                Color top = Snapshot.Hex("FF8A95"), bottom = Snapshot.Hex("E0294A");
                TextMeshProUGUI letter = Text(g, "Letter", 150f, TextAlignmentOptions.Center, Color.white, true);
                _letterRt = letter.rectTransform;
                Place(_letterRt, -215f, 22f, 0.5f, 0.5f, 150f, 190f);
                letter.text = "F";
                letter.enableVertexGradient = true;
                letter.colorGradient = new VertexGradient(top, top, bottom, bottom);
                _type = Text(g, "Type", 22f, TextAlignmentOptions.Center, Color.Lerp(top, Color.white, 0.3f), true);
                Place(_type.rectTransform, -215f, -88f, 0.5f, 0.5f, 150f, 32f);
                Image divider = Box(g, "Divider", new Color(1f, 1f, 1f, 0.1f), 1f);
                Place(divider.rectTransform, -135f, 0f, 0.5f, 0.5f, 1.5f, 230f);

                float x0 = -110f, right = MW / 2f - 28f, w = right - x0;
                _title = Text(g, "Title", 26f, TextAlignmentOptions.TopLeft, White, true);
                Place(_title.rectTransform, x0, 128f, 0f, 1f, w, 36f);
                _title.overflowMode = TextOverflowModes.Ellipsis;
                _heroLabel = Text(g, "HeroLabel", 18f, TextAlignmentOptions.TopLeft, Soft);
                Place(_heroLabel.rectTransform, x0, 86f, 0f, 1f, 200f, 24f);
                _hero = Text(g, "Hero", 54f, TextAlignmentOptions.TopLeft, White, true);
                Place(_hero.rectTransform, x0 - 2f, 64f, 0f, 1f, 210f, 62f);
                _statLabels = Text(g, "StatLabels", 17f, TextAlignmentOptions.TopLeft, Soft);
                Place(_statLabels.rectTransform, right - 172f, 84f, 0f, 1f, 100f, 74f);
                _statLabels.lineSpacing = 10f;
                _statValues = Text(g, "StatValues", 17f, TextAlignmentOptions.TopRight, White, true);
                Place(_statValues.rectTransform, right, 84f, 1f, 1f, 90f, 74f);
                _statValues.lineSpacing = 10f;

                _trackW = w;
                Image track = Box(g, "Track", new Color(1f, 1f, 1f, 0.14f), 3f);
                Place(track.rectTransform, x0, -2f, 0f, 0.5f, w, 6f);
                Image fill = Box(track.rectTransform, "Fill", bottom, 3f);
                _fill = fill.rectTransform;
                Place(_fill, -w / 2f, 0f, 0f, 0.5f, 0f, 6f);
                Image best = Box(track.rectTransform, "Best", new Color(1f, 1f, 1f, 0.9f), 2f);
                _best = best.rectTransform;
                Place(_best, 0f, 0f, 0.5f, 0.5f, 3f, 16f);

                // 5 columns x 2 rows: count over a colored dot and its name
                float cw = w / 5f, rh = 62f, gy = -16f;
                for (int i = 0; i < 10; i++)
                {
                    RectTransform cell = ElementView.NewRect("Cell" + i, g);
                    Place(cell, x0 + i % 5 * cw, gy - i / 5 * rh, 0f, 1f, cw, rh);
                    _cells[i] = cell.gameObject.AddComponent<CanvasGroup>();
                    _counts[i] = Text(cell, "Count", 24f, TextAlignmentOptions.TopLeft, White, true);
                    Place(_counts[i].rectTransform, -cw / 2f, rh / 2f - 4f, 0f, 1f, cw, 30f);
                    _dots[i] = Box(cell, "Dot", Color.white, 4f);
                    Place(_dots[i].rectTransform, -cw / 2f, rh / 2f - 44f, 0f, 0.5f, 7f, 7f);
                    _labels[i] = Text(cell, "Label", 14f, TextAlignmentOptions.MidlineLeft, Soft);
                    Place(_labels[i].rectTransform, -cw / 2f + 11f, rh / 2f - 44f, 0f, 0.5f, cw - 11f, 20f);
                }
                Root.gameObject.SetActive(false);
            }

            // delay: seconds before the card starts to fly in
            public void Show(Data d, float seconds, float delay)
            {
                bool ko = Korean;
                string song, artist;
                SplitTitle(d.Title, out song, out artist);
                _title.text = song;
                _type.text = ko ? "실패" : "Failed";
                _heroLabel.text = ko ? "진행도" : "Progress";
                _statLabels.text = ko ? "최고\n절대정확도\n콤보" : "Best\nX-Acc\nCombo";
                _statValues.text = Pct(d.Best) + "\n" + Pct(d.XAcc) + "\n" + d.MaxCombo.ToString("N0");
                _progress = Mathf.Clamp01(d.Progress);
                _best.gameObject.SetActive(d.Best > 0f && d.Best < 1f);
                _best.anchoredPosition = new Vector2(-_trackW / 2f + _trackW * Mathf.Clamp01(d.Best), 0f);
                int[] counts = Counts(d.Hits);
                string[] names = ko ? ShortKo : ShortEn;
                for (int i = 0; i < 10; i++)
                {
                    _targets[i] = counts[i];
                    _labels[i].text = names[i];
                    _cells[i].alpha = counts[i] == 0 ? 0.5f : 1f;
                    Color col = Snapshot.Hex(RowColor(i));
                    _dots[i].color = col;
                    _counts[i].color = col;
                }
                _seconds = seconds;
                _shot = null;
                _waiting = true;
                _grabbing = false;
                _startAt = UnityEngine.Time.unscaledTime + delay;
                Root.gameObject.SetActive(true);
                Root.SetAsLastSibling();
                _glass.Group.alpha = 0f;
            }

            public void Hide()
            {
                _waiting = _grabbing = false;
                Root.gameObject.SetActive(false);
            }

            public void Tick()
            {
                if (!Root.gameObject.activeSelf) return;
                if (_waiting)
                {
                    _glass.Group.alpha = 0f;
                    if (UnityEngine.Time.unscaledTime < _startAt || _grabbing) return;
                    _grabbing = true;
                    _owner.Grab(tex =>
                    {
                        if (!Root.gameObject.activeSelf) return;
                        _shot = tex;
                        _waiting = _grabbing = false;
                        _shownAt = UnityEngine.Time.unscaledTime;
                        _until = _seconds > 0f ? _shownAt + _seconds : float.MaxValue;
                    });
                    return;
                }
                float now = UnityEngine.Time.unscaledTime, t = now - _shownAt;
                Rect screen = ((RectTransform)Root.parent).rect;
                float sc = Mathf.Min(screen.width / DW, screen.height / DH) * Main.Settings.ResultScale;
                float target = screen.width / 2f - MarginRight - MW / 2f * sc;
                float start = screen.width / 2f + MW / 2f * sc;

                // glides in from the right edge, overshoots a little to the left and springs back
                float p = OutQuint(Mathf.Clamp01(t / 0.42f));
                float settle = Mathf.Max(0f, t - 0.24f);
                float wobble = Mathf.Sin(settle * 12f) * Mathf.Exp(-settle * 6.5f);
                float fadeOut = Mathf.Clamp01((_until - now) / 0.35f);
                float x = Mathf.Lerp(start, target, p) - wobble * 34f + (1f - fadeOut) * 50f;
                Root.anchoredPosition = new Vector2(x, screen.height * ScreenY);
                float stretch = 1f - p;
                Root.localScale = new Vector3(sc * (1f + 0.12f * stretch + 0.03f * wobble), sc * (1f - 0.06f * stretch - 0.03f * wobble), 1f);
                _glass.Group.alpha = Mathf.Clamp01(t / 0.1f) * fadeOut * (OverlayEditor.Active || OverlayEditor.Opening ? 0f : 1f);
                _glass.Refract(_shot);
                _glass.Sweep(t, 0.5f);

                // F pops in as the card lands
                float stamp = Mathf.Clamp01((t - (LandAt - 0.08f)) / 0.32f);
                float ls = Mathf.LerpUnclamped(1.6f, 1f, OutBack(stamp));
                _letterRt.localScale = new Vector3(ls, ls, 1f);

                float c = OutExpo(Mathf.Clamp01((t - 0.2f) / 0.9f));
                _hero.text = Pct(_progress * c);
                _fill.sizeDelta = new Vector2(_trackW * _progress * c, 6f);
                for (int i = 0; i < 10; i++) _counts[i].text = Mathf.RoundToInt(_targets[i] * c).ToString("N0");

                if (now >= _until) Hide();
            }
        }

        // ---- easing ----

        // Damped spring from 0 to 1: passes 1, comes back, settles.
        private static float Spring(float t, float hz, float damping) =>
            1f - Mathf.Exp(-damping * t) * Mathf.Cos(2f * Mathf.PI * hz * t);

        private static float OutCubic(float t) => 1f - Mathf.Pow(1f - t, 3f);

        private static float OutQuint(float t) => 1f - Mathf.Pow(1f - t, 5f);

        private static float OutExpo(float t) => t >= 1f ? 1f : 1f - Mathf.Pow(2f, -10f * t);

        private static float OutBack(float t)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
        }

        private static string Pct(float v) => (Math.Round(v * 100f, 2)).ToString("0.00") + "%";
    }
}
