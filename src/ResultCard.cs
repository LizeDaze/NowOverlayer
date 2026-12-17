using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace NowOverlayer
{
    // The death card: a flat card in the settings window's look (dark body, hairline rim, header with a divider,
    // Gmarket Sans Medium throughout), sliding in near the right edge. A clear shows no card of ours: the game's own
    // result stays. Also home to the screen-grab blur used by the menus' backdrop (BackdropOf).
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

        // the settings window's colors (Ui.cs / ClientMenu.cs)
        private static readonly Color Body = new Color(0.055f, 0.055f, 0.075f, 0.97f);
        private static readonly Color Rim = new Color(1f, 1f, 1f, 0.12f);
        private static readonly Color Line = new Color(1f, 1f, 1f, 0.09f);
        private static readonly Color TextCol = Ui.TextColor;
        private static readonly Color SubCol = Ui.SubColor;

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

        private static bool Korean => Loc.Lang != 1; // Korean or Japanese wording (Loc.T turns it Japanese); English otherwise

        private readonly MiniCard _mini;

        public ResultCard(Transform parent, Overlay o)
        {
            LoadFonts(o);
            _mini = new MiniCard(parent);
        }

        // delay: seconds before the card starts to appear. Clears show nothing.
        public void Show(Data d, float seconds, float delay = 0f)
        {
            Hide();
            if (!d.Cleared) _mini.Show(d, seconds, delay);
        }

        public void Hide() => _mini.Hide();

        public void Destroy() => UnityEngine.Object.Destroy(_mini.Root.gameObject);

        public void Tick() => _mini.Tick();

        // ---- screen grab blur (menu backdrops) ----

        private static Texture2D _blur;
        private static Color32[] _blurPx;
        private static int _bw, _bh;

        // A blurred, grey and darkened copy of a screen grab that the caller owns (the main menu's background).
        public static Texture2D BackdropOf(Texture2D src, float brightness, bool grey = true)
        {
            Blur(src);
            var px = (Color32[])_blurPx.Clone();
            for (int i = 0; i < px.Length; i++)
            {
                Color32 p = px[i];
                if (grey)
                {
                    var l = (byte)Mathf.Clamp((p.r * 3 + p.g * 6 + p.b) / 10 * brightness, 0f, 255f);
                    px[i] = new Color32(l, l, l, 255);
                }
                else
                {
                    px[i] = new Color32((byte)Mathf.Clamp(p.r * brightness, 0f, 255f), (byte)Mathf.Clamp(p.g * brightness, 0f, 255f),
                        (byte)Mathf.Clamp(p.b * brightness, 0f, 255f), 255);
                }
            }
            var t = new Texture2D(_bw, _bh, TextureFormat.RGB24, false)
                { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            t.SetPixels32(px);
            t.Apply();
            return t;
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
            _blurPx = px;
            _bw = w;
            _bh = h;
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

        // ---- fonts ----

        private static TMP_FontAsset _font;

        // Gmarket Sans (or Malgun Gothic) as a TMP font, shared with the client screens.
        internal static TMP_FontAsset UiFont(Overlay o)
        {
            LoadFonts(o);
            return _font;
        }

        private static void LoadFonts(Overlay o)
        {
            if (_font) return;
            string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            _font = Create(Path.Combine(Settings.FontFolder, "Gmarket Sans Medium.ttf"))
                    ?? Create(Path.Combine(fonts, "malgun.ttf")) ?? o.Font;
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


        // ---- building blocks ----

        private static Image Box(RectTransform parent, string name, Color c, float radius = 10f)
        {
            RectTransform rt = ElementView.NewRect(name, parent);
            Image img = rt.gameObject.AddComponent<Image>();
            img.sprite = Sprites.Round;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 24f / Mathf.Max(1f, radius); // the sprite's corner is 24px
            img.color = c;
            img.raycastTarget = false;
            return img;
        }

        private static TextMeshProUGUI Text(RectTransform parent, string name, float size, TextAlignmentOptions align, Color color)
        {
            RectTransform rt = ElementView.NewRect(name, parent);
            TextMeshProUGUI t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.font = _font;
            t.fontSize = size;
            t.fontStyle = FontStyles.Normal; // Gmarket Sans Medium only, no fake bold
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            t.richText = true;
            t.color = color;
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

        // "Artist - Song" -> song; no title -> nothing (the line stays empty)
        private static string SongOf(string title)
        {
            title = title ?? "";
            int dash = title.IndexOf(" - ", StringComparison.Ordinal);
            return (dash > 0 ? title.Substring(dash + 3) : title).Trim();
        }

        // ---- death card ----

        private class MiniCard
        {
            private const float MW = 600f, MH = 296f, HeadH = 54f, Pad = 24f, MarginRight = 28f;
            private const float ScreenY = 0.2f; // card center above the screen center, as a share of the height

            private static string[] ShortKo => new[] { Loc.T("X 정확"), Loc.T("정확"), Loc.T("빠름"), Loc.T("느림"), Loc.T("과부하"), Loc.T("빠름!"), Loc.T("느림!"), Loc.T("너무빠름"), Loc.T("너무느림"), Loc.T("놓침") };
            private static readonly string[] ShortEn = { "XPerf", "Perfect", "E.Perf", "L.Perf", "Overload", "Early!", "Late!", "T.Early", "T.Late", "Miss" };

            public readonly RectTransform Root;
            private readonly CanvasGroup _group;
            private readonly RectTransform _accent, _fill, _best;
            private readonly TextMeshProUGUI _type, _title, _heroLabel, _hero, _statLabels, _statValues;
            private readonly TextMeshProUGUI[] _counts = new TextMeshProUGUI[10], _labels = new TextMeshProUGUI[10];
            private readonly Image[] _dots = new Image[10];
            private readonly CanvasGroup[] _cells = new CanvasGroup[10];
            private readonly RectTransform[] _cellRt = new RectTransform[10];
            private readonly Vector2[] _cellPos = new Vector2[10];
            private readonly float[] _cellAlpha = new float[10];
            private readonly int[] _targets = new int[10];
            private readonly int[] _shownCounts = new int[10];
            private readonly float _trackW;
            private bool _waiting;
            private float _progress, _startAt, _shownAt, _until, _seconds, _shownHero = -1f;

            public MiniCard(Transform parent)
            {
                Root = ElementView.NewRect("ResultMini", parent);
                Place(Root, 0f, 0f, 0.5f, 0.5f, MW, MH);
                _group = Root.gameObject.AddComponent<CanvasGroup>();
                _group.blocksRaycasts = false;
                _group.interactable = false;

                // hairline rim and the dark body inside it: crisp edges, nothing blurred
                Image rim = Box(Root, "Rim", Rim, 20f);
                Place(rim.rectTransform, 0f, 0f, 0.5f, 0.5f, MW, MH);
                Image body = Box(Root, "Body", Body, 19f);
                Place(body.rectTransform, 0f, 0f, 0.5f, 0.5f, MW - 3f, MH - 3f);
                RectTransform g = body.rectTransform;

                float left = -MW / 2f + Pad, right = MW / 2f - Pad, w = right - left, top = MH / 2f;
                Color accent = Ui.Accent;

                // header: accent bar, "실패" chip, song title, divider
                Image bar = Box(g, "Accent", accent, 2f);
                _accent = bar.rectTransform;
                Place(_accent, left, top - HeadH / 2f, 0f, 0.5f, 4f, 22f);
                _type = Text(g, "Type", 17f, TextAlignmentOptions.MidlineLeft, accent);
                Place(_type.rectTransform, left + 14f, top - HeadH / 2f, 0f, 0.5f, 90f, 26f);
                _title = Text(g, "Title", 19f, TextAlignmentOptions.MidlineRight, TextCol);
                Place(_title.rectTransform, right, top - HeadH / 2f, 1f, 0.5f, w - 110f, 28f);
                _title.overflowMode = TextOverflowModes.Ellipsis;
                Image divider = Box(g, "Divider", Line, 1f);
                Place(divider.rectTransform, 0f, top - HeadH, 0.5f, 0.5f, MW - 2f, 1f);

                // progress, big, with best / X-Acc / combo on the right
                float y = top - HeadH - 14f;
                _heroLabel = Text(g, "HeroLabel", 14f, TextAlignmentOptions.TopLeft, SubCol);
                Place(_heroLabel.rectTransform, left, y, 0f, 1f, 200f, 20f);
                _hero = Text(g, "Hero", 46f, TextAlignmentOptions.TopLeft, TextCol);
                Place(_hero.rectTransform, left - 2f, y - 20f, 0f, 1f, 260f, 54f);
                _statLabels = Text(g, "StatLabels", 14f, TextAlignmentOptions.TopLeft, SubCol);
                Place(_statLabels.rectTransform, right - 210f, y, 0f, 1f, 110f, 72f);
                _statLabels.lineSpacing = 12f;
                _statValues = Text(g, "StatValues", 14f, TextAlignmentOptions.TopRight, TextCol);
                Place(_statValues.rectTransform, right, y, 1f, 1f, 100f, 72f);
                _statValues.lineSpacing = 12f;

                _trackW = w;
                Image track = Box(g, "Track", new Color(1f, 1f, 1f, 0.1f), 3f);
                Place(track.rectTransform, left, y - 88f, 0f, 0.5f, w, 6f);
                Image fill = Box(track.rectTransform, "Fill", accent, 3f);
                _fill = fill.rectTransform;
                Place(_fill, -w / 2f, 0f, 0f, 0.5f, 0f, 6f);
                Image best = Box(track.rectTransform, "Best", new Color(1f, 1f, 1f, 0.9f), 1.5f);
                _best = best.rectTransform;
                Place(_best, 0f, 0f, 0.5f, 0.5f, 3f, 14f);

                // 5 columns x 2 rows: count over a colored dot and its name
                float cw = w / 5f, rh = 50f, gy = y - 104f;
                for (int i = 0; i < 10; i++)
                {
                    RectTransform cell = _cellRt[i] = ElementView.NewRect("Cell" + i, g);
                    _cellPos[i] = new Vector2(left + i % 5 * cw, gy - i / 5 * rh);
                    Place(cell, _cellPos[i].x, _cellPos[i].y, 0f, 1f, cw, rh);
                    _cells[i] = cell.gameObject.AddComponent<CanvasGroup>();
                    _counts[i] = Text(cell, "Count", 19f, TextAlignmentOptions.TopLeft, TextCol);
                    Place(_counts[i].rectTransform, -cw / 2f, rh / 2f - 2f, 0f, 1f, cw, 24f);
                    _dots[i] = Box(cell, "Dot", Color.white, 3f);
                    Place(_dots[i].rectTransform, -cw / 2f, rh / 2f - 36f, 0f, 0.5f, 6f, 6f);
                    _labels[i] = Text(cell, "Label", 12f, TextAlignmentOptions.MidlineLeft, SubCol);
                    Place(_labels[i].rectTransform, -cw / 2f + 10f, rh / 2f - 36f, 0f, 0.5f, cw - 10f, 18f);
                }
                Root.gameObject.SetActive(false);
            }

            // delay: seconds before the card starts to appear
            public void Show(Data d, float seconds, float delay)
            {
                bool ko = Korean;
                _title.text = SongOf(d.Title);
                _type.text = ko ? Loc.T("실패") : "Failed";
                _heroLabel.text = ko ? Loc.T("진행도") : "Progress";
                _statLabels.text = ko ? Loc.T("최고\n절대정확도\n콤보") : "Best\nX-Acc\nCombo";
                _statValues.text = Pct(d.Best) + "\n" + Pct(d.XAcc) + "\n" + d.MaxCombo.ToString("N0");
                _progress = Mathf.Clamp01(d.Progress);
                _best.gameObject.SetActive(d.Best > 0f && d.Best < 1f);
                _best.anchoredPosition = new Vector2(-_trackW / 2f + _trackW * Mathf.Clamp01(d.Best), 0f);
                int[] counts = Counts(d.Hits);
                string[] names = ko ? ShortKo : ShortEn;
                for (int i = 0; i < 10; i++)
                {
                    _targets[i] = counts[i];
                    _shownCounts[i] = -1;
                    _labels[i].text = names[i];
                    _cellAlpha[i] = counts[i] == 0 ? 0.45f : 1f;
                    Color col = Snapshot.Hex(RowColor(i));
                    _dots[i].color = col;
                    _counts[i].color = counts[i] == 0 ? TextCol : col;
                }
                _shownHero = -1f;
                _seconds = seconds;
                _waiting = true;
                _startAt = UnityEngine.Time.unscaledTime + delay;
                _group.alpha = 0f;
                Root.gameObject.SetActive(true);
                Root.SetAsLastSibling();
            }

            public void Hide()
            {
                _waiting = false;
                Root.gameObject.SetActive(false);
            }

            public void Tick()
            {
                if (!Root.gameObject.activeSelf) return;
                float now = UnityEngine.Time.unscaledTime;
                if (_waiting)
                {
                    if (now < _startAt) return;
                    _waiting = false;
                    _shownAt = now;
                    _until = _seconds > 0f ? now + _seconds : float.MaxValue;
                }
                float t = now - _shownAt;
                Rect screen = ((RectTransform)Root.parent).rect;
                float sc = Mathf.Min(screen.width / DW, screen.height / DH) * Main.Settings.ResultScale;
                float target = screen.width / 2f - MarginRight - MW / 2f * sc;

                // in: fades up and slides in from the right with a soft spring (like the settings window's pop);
                // out: fades while drifting right
                float a = OutCubic(Mathf.Clamp01(t / 0.24f));
                float slide = 1f - Spring(t, 1.7f, 8.5f);
                float leave = 1f - Mathf.Clamp01((_until - now) / 0.3f);
                float x = target + 70f * sc * slide + 40f * sc * OutCubic(leave);
                Root.anchoredPosition = new Vector2(x, screen.height * ScreenY);
                float pop = 0.96f + 0.04f * OutBack(Mathf.Clamp01(t / 0.38f));
                Root.localScale = new Vector3(sc * pop, sc * pop, 1f);
                _group.alpha = a * (1f - leave) * (OverlayEditor.Active || OverlayEditor.Opening ? 0f : 1f);

                // the accent bar grows, then the numbers count up and the cells rise in one after another
                float bar = OutBack(Mathf.Clamp01((t - 0.08f) / 0.3f));
                _accent.sizeDelta = new Vector2(4f, 22f * Mathf.Max(0f, bar));
                float c = OutExpo(Mathf.Clamp01((t - 0.15f) / 0.9f));
                float hero = Mathf.Round(_progress * c * 10000f) / 10000f;
                if (hero != _shownHero)
                {
                    _shownHero = hero;
                    _hero.text = Pct(hero);
                }
                _fill.sizeDelta = new Vector2(_trackW * _progress * c, 6f);
                float bp = OutBack(Mathf.Clamp01((t - 0.7f) / 0.35f));
                _best.localScale = new Vector3(1f, Mathf.Max(0f, bp), 1f);
                for (int i = 0; i < 10; i++)
                {
                    float k = OutCubic(Mathf.Clamp01((t - 0.2f - i * 0.035f) / 0.32f));
                    _cells[i].alpha = _cellAlpha[i] * k;
                    _cellRt[i].anchoredPosition = _cellPos[i] + new Vector2(0f, -10f * (1f - k));
                    int n = Mathf.RoundToInt(_targets[i] * c);
                    if (n != _shownCounts[i])
                    {
                        _shownCounts[i] = n;
                        _counts[i].text = n.ToString("N0");
                    }
                }

                if (now >= _until) Hide();
            }
        }

        // ---- easing ----

        // Damped spring from 0 to 1: passes 1, comes back, settles.
        private static float Spring(float t, float hz, float damping) =>
            1f - Mathf.Exp(-damping * t) * Mathf.Cos(2f * Mathf.PI * hz * t);

        private static float OutCubic(float t) => 1f - Mathf.Pow(1f - t, 3f);

        private static float OutExpo(float t) => t >= 1f ? 1f : 1f - Mathf.Pow(2f, -10f * t);

        private static float OutBack(float t)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
        }

        private static string Pct(float v) => (Math.Round(v * 100f, 2)).ToString("0.00") + "%";
    }
}
