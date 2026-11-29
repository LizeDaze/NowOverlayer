using UnityEngine;

namespace NowOverlayer
{
    // ADOFAIOverlayer branding: the name, our own app icon (drawn here, no game artwork: a rounded tile with a fire
    // planet in the middle and an ice planet circling it on a dashed orbit), and the motion curves and soft textures
    // the main menu and the client menu share. The internal mod id stays NowOverlayer so updates, settings and
    // records keep working.
    public static class Brand
    {
        public const string Name = "ADOFAIOverlayer";
        public const string Wordmark = "<color=#FF4757>ADOFAI</color>OVERLAYER";

        private static readonly Color Fire = new Color(1f, 0.27f, 0.22f), Ice = new Color(0.25f, 0.58f, 1f);

        // The app icon in r (square), the ice planet at its place on the orbit at time t.
        public static void DrawIcon(Rect r, float t)
        {
            float size = Mathf.Min(r.width, r.height);
            var box = new Rect(r.center.x - size / 2f, r.center.y - size / 2f, size, size);
            Color old = GUI.color;
            GUI.DrawTexture(box, IconTile);
            Vector2 c = box.center;
            float orbit = size * 0.27f, planet = size * 0.17f;
            GUI.DrawTexture(new Rect(c.x - orbit, c.y - orbit, orbit * 2f, orbit * 2f), Orbit);
            float ang = t * Mathf.PI * 1.2f;
            var ice = new Vector2(c.x + Mathf.Cos(ang) * orbit, c.y - Mathf.Sin(ang) * orbit);
            GlowAt(c, planet * 1.5f, new Color(Fire.r, Fire.g, Fire.b, 0.45f));
            GlowAt(ice, planet * 1.4f, new Color(Ice.r, Ice.g, Ice.b, 0.45f));
            Disc(c, planet / 2f, Fire);
            Disc(ice, planet / 2f * 0.92f, Ice);
            GUI.color = old;
        }

        private static void Disc(Vector2 c, float radius, Color col)
        {
            Color old = GUI.color;
            GUI.color = new Color(col.r, col.g, col.b, col.a * old.a);
            GUI.DrawTexture(new Rect(c.x - radius, c.y - radius, radius * 2f, radius * 2f), Sprites.Circle.texture);
            GUI.color = old;
        }

        private static Texture2D _tile, _orbit;

        // Rounded square, deep navy to black from top to bottom, with a faint light rim.
        internal static Texture2D IconTile
        {
            get
            {
                if (_tile) return _tile;
                const int n = 256, rad = 58;
                _tile = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                Color top = new Color(0.13f, 0.12f, 0.22f), bottom = new Color(0.04f, 0.04f, 0.07f);
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float cx = Mathf.Clamp(x + 0.5f, rad, n - rad), cy = Mathf.Clamp(y + 0.5f, rad, n - rad);
                    float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy)) - rad; // < 0 inside
                    float a = Mathf.Clamp01(0.5f - d);
                    Color col = Color.Lerp(bottom, top, y / (float)n);
                    float rim = Mathf.Clamp01(1f - Mathf.Abs(d + 1.5f) / 1.5f) * 0.35f;
                    col = Color.Lerp(col, Color.white, rim);
                    _tile.SetPixel(x, y, new Color(col.r, col.g, col.b, a));
                }
                _tile.Apply();
                return _tile;
            }
        }

        // Dashed circle like the planets' path in the game, white at 45%.
        internal static Texture2D Orbit
        {
            get
            {
                if (_orbit) return _orbit;
                const int n = 256;
                _orbit = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                float r = n / 2f - 4f;
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x + 0.5f - n / 2f, dy = y + 0.5f - n / 2f;
                    float d = Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - r);
                    float ang = Mathf.Atan2(dy, dx) / (2f * Mathf.PI) * 28f; // 28 dashes
                    float dash = ang - Mathf.Floor(ang) < 0.55f ? 1f : 0f;
                    _orbit.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(2.2f - d) * dash * 0.45f));
                }
                _orbit.Apply();
                return _orbit;
            }
        }

        // ---- soft textures ----

        private static Texture2D _glow, _white;

        // Radial glow, white in the middle fading to nothing.
        public static Texture2D Glow
        {
            get
            {
                if (_glow) return _glow;
                const int n = 128;
                _glow = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    _glow.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Pow(Mathf.Clamp01(1f - d), 2.2f)));
                }
                _glow.Apply();
                return _glow;
            }
        }

        public static Texture2D White
        {
            get
            {
                if (_white) return _white;
                _white = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                _white.SetPixel(0, 0, Color.white);
                _white.Apply();
                return _white;
            }
        }

        public static void Fill(Rect r, Color c)
        {
            Color old = GUI.color;
            GUI.color = new Color(c.r, c.g, c.b, c.a * old.a);
            GUI.DrawTexture(r, White);
            GUI.color = old;
        }

        public static void GlowAt(Vector2 center, float radius, Color c)
        {
            Color old = GUI.color;
            GUI.color = new Color(c.r, c.g, c.b, c.a * old.a);
            GUI.DrawTexture(new Rect(center.x - radius, center.y - radius, radius * 2f, radius * 2f), Glow);
            GUI.color = old;
        }

        // ---- motion ----

        public static float OutCubic(float t) => 1f - Mathf.Pow(1f - Mathf.Clamp01(t), 3f);

        public static float OutExpo(float t) => t >= 1f ? 1f : 1f - Mathf.Pow(2f, -10f * Mathf.Clamp01(t));

        public static float OutBack(float t)
        {
            t = Mathf.Clamp01(t);
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
        }

        // Damped spring 0 -> 1 (Apple-style: a quick rise, one soft overshoot, settled).
        public static float Spring(float t, float hz = 1.6f, float damping = 7.5f) =>
            t <= 0f ? 0f : 1f - Mathf.Exp(-damping * t) * Mathf.Cos(2f * Mathf.PI * hz * t);

        // Reference-resolution scale for IMGUI screens laid out at 1920x1080, times the UI size setting.
        public static float UiScale => Mathf.Clamp(Screen.height / 1080f, 0.6f, 2.5f) * Main.Settings.ClientScale;
    }
}
