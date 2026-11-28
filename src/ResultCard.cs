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
    //   Clear: a full-screen board (rank, X-Accuracy, stats, judgement list) over the blurred screen.
    //   Death: a small card that flies in from the left and settles at the right edge.
    // Each plays its sound from ResultSfx when it starts to move.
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
        private const float EmptyRowAlpha = 0.45f;

        private static readonly Color White = Color.white;
        private static readonly Color Soft = new Color(1f, 1f, 1f, 0.62f);

        private static readonly string[] RowColors =
            { "8AF4FF", "60FF4E", "C8F25A", "C8F25A", "D958FF", "FFB54E", "FFB54E", "FF5A5A", "FF5A5A", "FF3B6B" };

        private static readonly string[] RowNamesEn =
            { "XPerfect", "Perfect", "Early Perfect", "Late Perfect", "Overload", "Early!", "Late!", "Too Early", "Too Late", "Miss" };

        // the game's own Korean words (빠름 / 정확 / 느림 ...)
        private static readonly string[] RowNamesKo =
            { "X 정확", "정확", "빠름", "느림", "과부하", "빠름!", "느림!", "너무 빠름", "너무 느림", "놓침" };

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

        // delay: seconds before the board starts (clear only)
        public void Show(Data d, float seconds, float delay = 0f)
        {
            Hide();
            if (d.Cleared) _board.Show(d, seconds, delay);
            else _mini.Show(d, seconds);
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

        private static AudioClip _clearClip, _failClip;
        private AudioSource _audio;

        private void Play(bool cleared)
        {
            if (!Main.Settings.ResultSound) return;
            try
            {
                AudioClip clip = cleared ? (_clearClip ? _clearClip : _clearClip = Clip("NowResultClear", ResultSfx.Clear()))
                    : (_failClip ? _failClip : _failClip = Clip("NowResultFail", ResultSfx.Fail()));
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

        private static Sprite _rim, _sheen, _shine;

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
            private readonly Image _shineImg, _tint;
            private readonly RawImage _blur;
            private readonly Vector2 _size;
            private readonly float _tintA;
            public readonly Vector2 Home;
            private static readonly Vector3[] Corners = new Vector3[4];

            public Glass(RectTransform parent, string name, Vector2 center, Vector2 size, float radius, float tint = 0.07f)
            {
                _size = size;
                _tintA = tint;
                Home = center;
                Root = ElementView.NewRect(name, parent);
                Place(Root, center.x, center.y, 0.5f, 0.5f, size.x, size.y);
                Group = Root.gameObject.AddComponent<CanvasGroup>();

                Image shadow = Box(Root, "Shadow", new Color(0f, 0f, 0f, 0.28f), radius + 30f);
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
                _tint.color = new Color(1f, 1f, 1f, tint);
                Stretch(_tint.rectTransform);
                Image sheen = Box(_body, "Sheen", new Color(1f, 1f, 1f, 0.13f), 1f, Sheen);
                sheen.type = Image.Type.Simple;
                Place(sheen.rectTransform, 0f, size.y / 2f, 0.5f, 1f, size.x, Mathf.Min(220f, size.y * 0.55f));
                _shineImg = Box(_body, "Shine", new Color(1f, 1f, 1f, 0f), 1f, Shine);
                _shineImg.type = Image.Type.Simple;
                _shine = _shineImg.rectTransform;
                Place(_shine, -size.x, 0f, 0.5f, 0.5f, 220f, size.y * 2.2f);
                _shine.localRotation = Quaternion.Euler(0f, 0f, -18f);

                Image rim = Box(Root, "Rim", new Color(1f, 1f, 1f, 0.30f), radius, Rim);
                Stretch(rim.rectTransform);
            }

            // Shows the blurred screen behind the panel, magnified a little around its center like a lens.
            public void Refract(Texture tex)
            {
                _blur.enabled = tex;
                _tint.color = new Color(1f, 1f, 1f, tex ? _tintA : 0.12f);
                if (!tex) return;
                _blur.texture = tex;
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

        // A rounded tinted pill with a thin rim and a label; returns its width.
        private static float Pill(RectTransform parent, string name, string text, Color color, float x, float y, float pivotX, float size = 22f)
        {
            Image bg = Box(parent, name, new Color(color.r, color.g, color.b, 0.2f), 100f);
            Image rim = Box(bg.rectTransform, "Rim", new Color(color.r, color.g, color.b, 0.45f), 100f, Rim);
            Stretch(rim.rectTransform);
            TextMeshProUGUI t = Text(bg.rectTransform, "Text", size, TextAlignmentOptions.Center, Color.Lerp(color, Color.white, 0.35f), true);
            Stretch(t.rectTransform);
            t.text = text;
            float w = t.GetPreferredValues(text).x + size * 1.5f;
            Place(bg.rectTransform, x, y, pivotX, 0.5f, w, size * 2f);
            return w;
        }

        // ---- clear: full-screen board ----

        private class Board
        {
            public readonly RectTransform Root;
            private readonly ResultCard _owner;
            private readonly Canvas _canvas;
            private readonly CanvasGroup _group, _backGroup;
            private readonly RectTransform _space, _back;
            private readonly RawImage _backBlur;
            private readonly Image _backTint;
            private readonly Glass _rankPanel, _heroPanel, _listPanel;
            private readonly Glass[] _statPanels = new Glass[3];
            private readonly RectTransform _letterRt, _badges, _header, _chip;
            private readonly CanvasGroup _headerGroup, _badgeGroup, _typeGroup;
            private readonly TextMeshProUGUI _letter, _type, _mapBest, _song, _artist, _heroLabel, _hero;
            private readonly TextMeshProUGUI[] _statLabels = new TextMeshProUGUI[3], _statValues = new TextMeshProUGUI[3];
            private readonly Image _barFill, _barBest;
            private readonly TextMeshProUGUI[] _rowNames = new TextMeshProUGUI[10], _rowCounts = new TextMeshProUGUI[10];
            private readonly CanvasGroup[] _rows = new CanvasGroup[10];
            private readonly int[] _targets = new int[10];
            private readonly float _barW;

            private Texture2D _shot;
            private bool _full, _waiting, _grabbing;
            private float _startAt, _shownAt, _until, _seconds, _hero01, _bar01;

            public Board(Transform parent, ResultCard owner)
            {
                _owner = owner;
                Root = ElementView.NewRect("Result", parent);
                Stretch(Root);
                _canvas = Root.gameObject.AddComponent<Canvas>();
                _group = Root.gameObject.AddComponent<CanvasGroup>();
                _group.blocksRaycasts = false;

                // blurred screen behind everything
                _back = ElementView.NewRect("Backdrop", Root);
                Stretch(_back);
                _backGroup = _back.gameObject.AddComponent<CanvasGroup>();
                _backBlur = ElementView.NewRect("Blur", _back).gameObject.AddComponent<RawImage>();
                _backBlur.raycastTarget = false;
                Stretch(_backBlur.rectTransform);
                _backTint = ElementView.NewRect("Tint", _back).gameObject.AddComponent<Image>();
                _backTint.raycastTarget = false;
                Stretch(_backTint.rectTransform);

                // 1920x1080 design space in the middle, scaled to fit
                _space = ElementView.NewRect("Space", Root);
                Place(_space, 0f, 0f, 0.5f, 0.5f, DW, DH);

                // left: rank
                _rankPanel = new Glass(_space, "RankPanel", new Vector2(-620f, 0f), new Vector2(520f, 800f), 46f);
                RectTransform rp = _rankPanel.Root;
                _chip = ElementView.NewRect("ChipHolder", rp);
                Place(_chip, 0f, 0f, 0.5f, 0.5f, 0f, 0f);
                _letter = Text(rp, "Letter", 300f, TextAlignmentOptions.Center, Color.white, true);
                _letterRt = _letter.rectTransform;
                Place(_letterRt, 0f, 60f, 0.5f, 0.5f, 520f, 380f);
                if (_glowMat) _letter.fontSharedMaterial = _glowMat;
                _type = Text(rp, "Type", 36f, TextAlignmentOptions.Center, Color.white, true);
                Place(_type.rectTransform, 0f, -150f, 0.5f, 0.5f, 480f, 50f);
                _typeGroup = _type.gameObject.AddComponent<CanvasGroup>();
                _mapBest = Text(rp, "MapBest", 24f, TextAlignmentOptions.Center, Soft);
                Place(_mapBest.rectTransform, 0f, -205f, 0.5f, 0.5f, 480f, 34f);
                _badges = ElementView.NewRect("Badges", rp);
                Place(_badges, 0f, -320f, 0.5f, 0.5f, 480f, 60f);
                _badgeGroup = _badges.gameObject.AddComponent<CanvasGroup>();

                // right top: song
                _header = ElementView.NewRect("Header", _space);
                Place(_header, 280f, 365f, 0.5f, 0.5f, 1200f, 110f);
                _headerGroup = _header.gameObject.AddComponent<CanvasGroup>();
                _song = Text(_header, "Song", 56f, TextAlignmentOptions.TopLeft, White, true);
                Place(_song.rectTransform, -600f, 55f, 0f, 1f, 1200f, 70f);
                _song.overflowMode = TextOverflowModes.Ellipsis;
                _artist = Text(_header, "Artist", 28f, TextAlignmentOptions.TopLeft, Soft);
                Place(_artist.rectTransform, -600f, -18f, 0f, 1f, 1200f, 40f);
                _artist.overflowMode = TextOverflowModes.Ellipsis;

                // hero: X-Accuracy with the progress bar
                _heroPanel = new Glass(_space, "HeroPanel", new Vector2(-30f, 135f), new Vector2(580f, 230f), 36f);
                RectTransform hp = _heroPanel.Root;
                _heroLabel = Text(hp, "Label", 26f, TextAlignmentOptions.TopLeft, Soft);
                Place(_heroLabel.rectTransform, -254f, 88f, 0f, 1f, 400f, 34f);
                _hero = Text(hp, "Value", 112f, TextAlignmentOptions.TopLeft, White, true);
                Place(_hero.rectTransform, -258f, 60f, 0f, 1f, 520f, 120f);
                _barW = 508f;
                Image track = Box(hp, "Track", new Color(1f, 1f, 1f, 0.14f), 4f);
                Place(track.rectTransform, -254f, -86f, 0f, 0.5f, _barW, 8f);
                _barFill = Box(track.rectTransform, "Fill", Color.white, 4f);
                Place(_barFill.rectTransform, -_barW / 2f, 0f, 0f, 0.5f, 0f, 8f);
                _barBest = Box(track.rectTransform, "Best", new Color(1f, 1f, 1f, 0.9f), 2f);
                Place(_barBest.rectTransform, 0f, 0f, 0.5f, 0.5f, 4f, 22f);

                // stats: three small glass rows
                for (int i = 0; i < 3; i++)
                {
                    var g = new Glass(_space, "Stat" + i, new Vector2(585f, 217f - i * 82f), new Vector2(590f, 66f), 24f);
                    _statPanels[i] = g;
                    _statLabels[i] = Text(g.Root, "Label", 26f, TextAlignmentOptions.MidlineLeft, Soft);
                    Place(_statLabels[i].rectTransform, -265f, 0f, 0f, 0.5f, 300f, 40f);
                    _statValues[i] = Text(g.Root, "Value", 36f, TextAlignmentOptions.MidlineRight, White, true);
                    Place(_statValues[i].rectTransform, 265f, 0f, 1f, 0.5f, 300f, 44f);
                }

                // judgement list: 2 columns x 5 rows
                _listPanel = new Glass(_space, "ListPanel", new Vector2(280f, -205f), new Vector2(1200f, 390f), 40f);
                RectTransform lp = _listPanel.Root;
                const float colW = 544f, rowH = 64f, top = 165f;
                for (int i = 0; i < 10; i++)
                {
                    float x0 = i < 5 ? -564f : 20f, yc = top - (i % 5) * rowH - rowH / 2f;
                    RectTransform row = ElementView.NewRect("Row" + i, lp);
                    Place(row, x0, yc, 0f, 0.5f, colW, rowH);
                    _rows[i] = row.gameObject.AddComponent<CanvasGroup>();
                    Image dot = Box(row, "Dot", Snapshot.Hex(RowColors[i]), 7f);
                    Place(dot.rectTransform, -colW / 2f, 0f, 0f, 0.5f, 14f, 14f);
                    _rowNames[i] = Text(row, "Name", 28f, TextAlignmentOptions.MidlineLeft, new Color(1f, 1f, 1f, 0.9f));
                    Place(_rowNames[i].rectTransform, -colW / 2f + 30f, 0f, 0f, 0.5f, 360f, 40f);
                    _rowCounts[i] = Text(row, "Count", 36f, TextAlignmentOptions.MidlineRight, White, true);
                    Place(_rowCounts[i].rectTransform, colW / 2f, 0f, 1f, 0.5f, 200f, 44f);
                    if (i % 5 < 4)
                    {
                        Image line = Box(row, "Line", new Color(1f, 1f, 1f, 0.07f), 1f);
                        Place(line.rectTransform, -colW / 2f, -rowH / 2f, 0f, 0.5f, colW, 1.5f);
                    }
                }

                Root.gameObject.SetActive(false);
            }

            public void Show(Data d, float seconds, float delay)
            {
                int[] counts = Counts(d.Hits);
                Grade g = Rank(d, counts);
                bool ko = Korean;
                _full = Main.Settings.ReplaceGameResult;

                foreach (Transform c in _chip) UnityEngine.Object.Destroy(c.gameObject);
                Pill(_chip, "Chip", ko ? "레벨 클리어" : "LEVEL CLEAR", g.Bottom, -224f, 352f, 0f);

                _letter.text = g.Letter;
                _letter.fontSize = g.Letter.Length > 1 ? 230f : 300f;
                _letter.enableVertexGradient = true;
                _letter.colorGradient = new VertexGradient(g.Top, g.Top, g.Bottom, g.Bottom);
                if (_glowMat) _glowMat.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(g.Bottom.r, g.Bottom.g, g.Bottom.b, 0.6f));
                _type.text = g.Type;
                _type.color = Color.Lerp(g.Top, Color.white, 0.3f);
                _mapBest.text = d.FullRun && d.MapBestXAcc >= 0f ? (ko ? "맵 최고  " : "Map best  ") + Pct(d.MapBestXAcc) : "";

                // badges as pills, centered as a row
                foreach (Transform c in _badges) UnityEngine.Object.Destroy(c.gameObject);
                var badges = new List<string>();
                if (d.FirstClear) badges.Add(ko ? "첫 클리어" : "First clear");
                if (d.NewBestXAcc) badges.Add(ko ? "신기록" : "New record");
                if (d.NewBestProgress) badges.Add(ko ? "최고 진행도" : "Best progress");
                var widths = new List<float>();
                float total = -12f;
                foreach (string b in badges)
                {
                    widths.Add(Pill(_badges, "Badge" + widths.Count, b, Snapshot.Hex("FFD54A"), 0f, 0f, 0f) + 12f);
                    total += widths[widths.Count - 1];
                }
                float bx = -total / 2f;
                for (int i = 0; i < widths.Count; i++)
                {
                    ((RectTransform)_badges.Find("Badge" + i)).anchoredPosition = new Vector2(bx, 0f);
                    bx += widths[i];
                }

                string song, artist;
                SplitTitle(d.Title, out song, out artist);
                _song.text = song;
                _artist.text = artist;

                _heroLabel.text = ko ? "절대 정확도" : "X-Accuracy";
                _hero01 = d.XAcc;
                _bar01 = Mathf.Clamp01(d.Progress);
                _barFill.color = Color.Lerp(g.Bottom, Color.white, 0.2f);
                _barBest.gameObject.SetActive(d.Best > 0f && d.Best < 1f);
                _barBest.rectTransform.anchoredPosition = new Vector2(-_barW / 2f + _barW * Mathf.Clamp01(d.Best), 0f);

                string[] labels = ko ? new[] { "정확도", "최대 콤보", "플레이 시간" } : new[] { "Accuracy", "Max combo", "Time" };
                string[] values = { Pct(d.Acc), d.MaxCombo.ToString("N0"), Snapshot.TimeStr(d.Time, d.Time >= 3600f) };
                for (int i = 0; i < 3; i++)
                {
                    _statLabels[i].text = labels[i];
                    _statValues[i].text = values[i];
                }

                string[] names = ko ? RowNamesKo : RowNamesEn;
                for (int i = 0; i < 10; i++)
                {
                    _targets[i] = counts[i];
                    _rowNames[i].text = names[i];
                }

                _shot = null;
                _waiting = true;
                _grabbing = false;
                _startAt = UnityEngine.Time.unscaledTime + delay;
                _seconds = seconds;
                Root.gameObject.SetActive(true);
                Root.SetAsLastSibling();
                // over the rest of the overlay and, full screen, over the game's own UI (only works on an active canvas)
                _canvas.overrideSorting = true;
                _canvas.sortingOrder = _full ? 30000 : 200;
                _group.alpha = 0f;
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
                        _owner.Play(true);
                    });
                    return;
                }

                float t = now - _shownAt;
                Rect screen = Root.rect;
                float fit = Mathf.Min(screen.width / DW, screen.height / DH);
                float scale = _full ? fit : fit * 0.8f * Main.Settings.ResultScale;
                _space.localScale = new Vector3(scale, scale, 1f);

                float fadeOut = Mathf.Clamp01((_until - now) / 0.35f);
                bool hidden = _full && (OverlayEditor.Active || OverlayEditor.Opening || (scrController.instance && scrController.instance.paused));
                _group.alpha = hidden ? 0f : fadeOut;

                // backdrop: blur fades in and settles from a slight zoom
                float b = OutCubic(Mathf.Clamp01(t / 0.45f));
                _backGroup.alpha = b * (_full ? Main.Settings.ResultBgAlpha : 0.55f);
                _backBlur.enabled = _shot;
                _backBlur.texture = _shot;
                float z = Mathf.Lerp(1.06f, 1f, b);
                _back.localScale = new Vector3(z, z, 1f);
                _backTint.color = _shot ? new Color(0.02f, 0.02f, 0.05f, 0.35f) : new Color(0.02f, 0.02f, 0.05f, 0.85f);

                // panels rise one after another
                _rankPanel.Appear(t, 0.05f);
                float h = OutCubic(Mathf.Clamp01((t - 0.12f) / 0.45f));
                _headerGroup.alpha = h;
                _header.anchoredPosition = new Vector2(280f, 365f - 24f * (1f - h));
                _heroPanel.Appear(t, 0.18f);
                for (int i = 0; i < 3; i++) _statPanels[i].Appear(t, 0.24f + i * 0.05f);
                _listPanel.Appear(t, 0.36f);

                // rank pops in on the sound's hit, then floats
                float r = Mathf.Clamp01((t - (ResultSfx.ClearHit - 0.15f)) / 0.38f);
                float rs = Mathf.LerpUnclamped(1.4f, 1f, OutBack(r));
                _letterRt.localScale = new Vector3(rs, rs, 1f);
                _letter.alpha = Mathf.Clamp01(r * 3f);
                float floatY = t > 1f ? Mathf.Sin((t - 1f) * 1.8f) * 6f : 0f;
                _letterRt.anchoredPosition = new Vector2(0f, 60f + floatY);
                _typeGroup.alpha = OutCubic(Mathf.Clamp01((t - 0.65f) / 0.35f));
                _type.rectTransform.anchoredPosition = new Vector2(0f, -150f - 14f * (1f - _typeGroup.alpha));
                _mapBest.alpha = _typeGroup.alpha * 0.62f;
                float bp = Mathf.Clamp01((t - 0.95f) / 0.5f);
                _badgeGroup.alpha = OutCubic(bp);
                float bsc = bp <= 0f ? 0.6f : Mathf.LerpUnclamped(0.6f, 1f, Spring(t - 0.95f, 1.8f, 7f));
                _badges.localScale = new Vector3(bsc, bsc, 1f);

                // numbers count up
                float c = OutExpo(Mathf.Clamp01((t - 0.25f) / 1.1f));
                _hero.text = Pct(_hero01 * c);
                _barFill.rectTransform.sizeDelta = new Vector2(_barW * _bar01 * c, 8f);
                for (int i = 0; i < 10; i++)
                {
                    float ri = Mathf.Clamp01((t - 0.45f - (i % 5) * 0.04f - i / 5 * 0.02f) / 0.35f);
                    _rows[i].alpha = OutCubic(ri) * (_targets[i] == 0 && i >= 4 ? EmptyRowAlpha : 1f);
                    float n = OutExpo(Mathf.Clamp01((t - 0.45f - (i % 5) * 0.04f) / 0.9f));
                    _rowCounts[i].text = Mathf.RoundToInt(_targets[i] * n).ToString("N0");
                }

                // glass shows the blur behind it; a light sweep runs left to right once everything is in
                foreach (Glass g in Panels())
                {
                    g.Refract(_shot);
                    g.Sweep(t, 0.8f + (g.Home.x + 880f) / 1760f * 0.3f);
                }

                if (now >= _until) Hide();
            }

            private IEnumerable<Glass> Panels()
            {
                yield return _rankPanel;
                yield return _heroPanel;
                foreach (Glass g in _statPanels) yield return g;
                yield return _listPanel;
            }
        }

        // ---- death: small card flying in to the right edge ----

        private class MiniCard
        {
            private const float MW = 600f, MH = 300f, MarginRight = 28f;
            private const float ScreenY = 0.2f; // card center above the screen center, as a share of the height

            private static readonly string[] ShortKo = { "X 정확", "정확", "빠름", "느림", "과부하", "빠름!", "느림!", "너무빠름", "너무느림", "놓침" };
            private static readonly string[] ShortEn = { "XPerf", "Perfect", "E.Perf", "L.Perf", "Overload", "Early!", "Late!", "T.Early", "T.Late", "Miss" };

            public readonly RectTransform Root;
            private readonly ResultCard _owner;
            private readonly Glass _glass;
            private readonly RectTransform _letterRt;
            private readonly TextMeshProUGUI _type, _title, _heroLabel, _hero, _statLabels, _statValues;
            private readonly RectTransform _fill, _best;
            private readonly TextMeshProUGUI[] _counts = new TextMeshProUGUI[10], _labels = new TextMeshProUGUI[10];
            private readonly CanvasGroup[] _cells = new CanvasGroup[10];
            private readonly int[] _targets = new int[10];
            private readonly float _trackW;
            private Texture2D _shot;
            private bool _waiting;
            private float _progress, _shownAt, _until, _seconds;

            public MiniCard(Transform parent, ResultCard owner)
            {
                _owner = owner;
                Root = ElementView.NewRect("ResultMini", parent);
                Place(Root, 0f, 0f, 0.5f, 0.5f, MW, MH);
                _glass = new Glass(Root, "Glass", Vector2.zero, new Vector2(MW, MH), 36f, 0.08f);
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
                    Image dot = Box(cell, "Dot", Snapshot.Hex(RowColors[i]), 4f);
                    Place(dot.rectTransform, -cw / 2f, rh / 2f - 44f, 0f, 0.5f, 7f, 7f);
                    _labels[i] = Text(cell, "Label", 14f, TextAlignmentOptions.MidlineLeft, Soft);
                    Place(_labels[i].rectTransform, -cw / 2f + 11f, rh / 2f - 44f, 0f, 0.5f, cw - 11f, 20f);
                }
                Root.gameObject.SetActive(false);
            }

            public void Show(Data d, float seconds)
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
                }
                _seconds = seconds;
                _shot = null;
                _waiting = true;
                Root.gameObject.SetActive(true);
                Root.SetAsLastSibling();
                _glass.Group.alpha = 0f;
                _owner.Grab(tex =>
                {
                    if (!Root.gameObject.activeSelf) return;
                    _shot = tex;
                    _waiting = false;
                    _shownAt = UnityEngine.Time.unscaledTime;
                    _until = _seconds > 0f ? _shownAt + _seconds : float.MaxValue;
                    _owner.Play(false);
                });
            }

            public void Hide()
            {
                _waiting = false;
                Root.gameObject.SetActive(false);
            }

            public void Tick()
            {
                if (!Root.gameObject.activeSelf) return;
                if (_waiting)
                {
                    _glass.Group.alpha = 0f;
                    return;
                }
                float now = UnityEngine.Time.unscaledTime, t = now - _shownAt;
                Rect screen = ((RectTransform)Root.parent).rect;
                float sc = Mathf.Min(screen.width / DW, screen.height / DH) * Main.Settings.ResultScale;
                float target = screen.width / 2f - MarginRight - MW / 2f * sc;
                float start = -screen.width / 2f - MW / 2f * sc;

                // glides in from the left, overshoots a little and springs back
                float p = OutQuint(Mathf.Clamp01(t / 0.42f));
                float settle = Mathf.Max(0f, t - 0.24f);
                float wobble = Mathf.Sin(settle * 12f) * Mathf.Exp(-settle * 6.5f);
                float fadeOut = Mathf.Clamp01((_until - now) / 0.35f);
                float x = Mathf.Lerp(start, target, p) + wobble * 34f + (1f - fadeOut) * 50f;
                Root.anchoredPosition = new Vector2(x, screen.height * ScreenY);
                float stretch = 1f - p;
                Root.localScale = new Vector3(sc * (1f + 0.12f * stretch - 0.03f * wobble), sc * (1f - 0.06f * stretch + 0.03f * wobble), 1f);
                _glass.Group.alpha = Mathf.Clamp01(t / 0.1f) * fadeOut * (OverlayEditor.Active || OverlayEditor.Opening ? 0f : 1f);
                _glass.Refract(_shot);
                _glass.Sweep(t, 0.5f);

                // F pops in as the card lands
                float stamp = Mathf.Clamp01((t - (ResultSfx.FailHit - 0.08f)) / 0.32f);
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
