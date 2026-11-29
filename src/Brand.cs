using UnityEngine;

namespace NowOverlayer
{
    // ADOFAIOverlayer branding: the name, and the game's own "A Dance of Fire and Ice" logo sprite (logo_text in the
    // game's resources) found at runtime, plus a few motion curves and soft textures the start screen and the client
    // menu share. The internal mod id stays NowOverlayer so updates, settings and records keep working.
    public static class Brand
    {
        public const string Name = "ADOFAIOverlayer";
        public const string Wordmark = "<color=#FF4757>ADOFAI</color>OVERLAYER";

        private static Sprite _logo;
        private static float _nextLookup;

        // The game's logo, or null until it has been loaded by the game (looked up at most every 2 seconds).
        public static Sprite Logo
        {
            get
            {
                if (_logo || Time.unscaledTime < _nextLookup) return _logo;
                _nextLookup = Time.unscaledTime + 2f;
                foreach (Sprite s in Resources.FindObjectsOfTypeAll<Sprite>())
                {
                    if (s && s.name == "logo_text") return _logo = s;
                }
                return null;
            }
        }

        // Draws the logo fitted into r (keeps its shape); false when there is none yet.
        public static bool DrawLogo(Rect r)
        {
            Sprite s = Logo;
            if (!s || !s.texture) return false;
            Rect tr = s.textureRect;
            float aspect = tr.width / Mathf.Max(1f, tr.height);
            float w = r.width, h = w / aspect;
            if (h > r.height)
            {
                h = r.height;
                w = h * aspect;
            }
            var fit = new Rect(r.center.x - w / 2f, r.center.y - h / 2f, w, h);
            var uv = new Rect(tr.x / s.texture.width, tr.y / s.texture.height, tr.width / s.texture.width, tr.height / s.texture.height);
            GUI.DrawTextureWithTexCoords(fit, s.texture, uv);
            return true;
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

        // Reference-resolution scale for IMGUI screens laid out at 1920x1080.
        public static float UiScale => Mathf.Clamp(Screen.height / 1080f, 0.6f, 2.5f);
    }
}
