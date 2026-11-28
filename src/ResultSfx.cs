using System;

namespace NowOverlayer
{
    // Result sounds, synthesized at start-up (no audio files). Plain System.Math so the same code can be run outside
    // the game to write WAV previews. Soft and clean, like app UI sounds:
    //   Clear: a glassy swipe as the slab slides in, a tiny tick for each line of text, then a rolling marimba
    //          chord with a little sparkle when the rank shows (ClearHit).
    //   Fail:  a short swipe as the card flies in, then two soft falling marimba notes (FailHit).
    public static class ResultSfx
    {
        public const int Rate = 44100;
        public const float ClearHit = 0.72f, FailHit = 0.32f;

        // when the clear board's lines appear (title, three count lines, X-Accuracy, rank label)
        private static readonly float[] ClearTicks = { 0.22f, 0.32f, 0.39f, 0.46f, 0.56f, 0.64f };

        public static float[] Clear()
        {
            var b = new float[(int)(Rate * 2.6)];
            Swipe(b, 0f, 0.55f, true, 0.55f, 7);
            for (int i = 0; i < ClearTicks.Length; i++) Tick(b, ClearTicks[i], 2400f + i * 180f, 0.09f);
            // G5 C6 E6 G6, rolled upward
            Marimba(b, ClearHit, 783.99f, 0.36f, 0.7f);
            Marimba(b, ClearHit + 0.045f, 1046.5f, 0.32f, 0.7f);
            Marimba(b, ClearHit + 0.09f, 1318.5f, 0.28f, 0.65f);
            Marimba(b, ClearHit + 0.14f, 1568f, 0.26f, 0.8f);
            Glass(b, ClearHit + 0.14f, 3136f, 0.05f, 0.5f);
            Sparkle(b, ClearHit + 0.12f, 0.6f, 0.035f, 11);
            Reverb(b, 0.3f);
            Normalize(b, 0.8f);
            return b;
        }

        public static float[] Fail()
        {
            var b = new float[(int)(Rate * 1.6)];
            Swipe(b, 0f, FailHit + 0.02f, false, 0.6f, 5);
            // E5 then C5, mellow
            Marimba(b, FailHit, 659.25f, 0.32f, 0.5f);
            Marimba(b, FailHit + 0.15f, 523.25f, 0.3f, 0.65f);
            Reverb(b, 0.25f);
            Normalize(b, 0.68f);
            return b;
        }

        // Airy band-limited noise; brighter as it goes (up) or darker (down), swelling and easing out.
        private static void Swipe(float[] b, float start, float dur, bool up, float gain, int seed)
        {
            var rnd = new Random(seed);
            int i0 = (int)(start * Rate), n = (int)(dur * Rate);
            float lp = 0f, hp = 0f;
            for (int i = 0; i < n && i0 + i < b.Length; i++)
            {
                float p = i / (float)n;
                float cutoff = up ? 700f + 5000f * (float)Math.Sin(p * Math.PI / 2) : 4500f - 3600f * p;
                float a = 1f - (float)Math.Exp(-2.0 * Math.PI * cutoff / Rate);
                float x = (float)(rnd.NextDouble() * 2.0 - 1.0);
                lp += a * (x - lp);
                hp += 0.05f * (lp - hp);
                float env = (float)Math.Pow(Math.Sin(Math.PI * Math.Pow(p, 0.7)), 2);
                b[i0 + i] += (lp - hp) * env * gain;
            }
        }

        // A tiny soft click with a pitch: one per line of text.
        private static void Tick(float[] b, float start, float f, float gain)
        {
            int i0 = (int)(start * Rate), n = (int)(0.06f * Rate);
            for (int i = 0; i < n && i0 + i < b.Length; i++)
            {
                double t = i / (double)Rate;
                double env = (1.0 - Math.Exp(-t / 0.0008)) * Math.Exp(-t / 0.012);
                b[i0 + i] += (float)(Math.Sin(2.0 * Math.PI * f * t) * env * gain);
            }
        }

        // Marimba-like tone: a round fundamental plus the bar's 4x partial, which dies away almost at once.
        private static void Marimba(float[] b, float start, float f, float gain, float decay)
        {
            int i0 = (int)(start * Rate), n = (int)(decay * 4f * Rate);
            for (int i = 0; i < n && i0 + i < b.Length; i++)
            {
                double t = i / (double)Rate;
                double w = 2.0 * Math.PI * f * t;
                double s = Math.Sin(w) + 0.35 * Math.Sin(w * 3.99) * Math.Exp(-t / 0.025) + 0.12 * Math.Sin(w * 9.9) * Math.Exp(-t / 0.008);
                double env = (1.0 - Math.Exp(-t / 0.0015)) * Math.Exp(-t / (decay * 0.45));
                b[i0 + i] += (float)(s * env * gain);
            }
        }

        // Pure glassy sine with a slightly detuned twin for shimmer.
        private static void Glass(float[] b, float start, float f, float gain, float decay)
        {
            int i0 = (int)(start * Rate), n = (int)(decay * 4f * Rate);
            for (int i = 0; i < n && i0 + i < b.Length; i++)
            {
                double t = i / (double)Rate;
                double w = 2.0 * Math.PI * f * t;
                double env = (1.0 - Math.Exp(-t / 0.003)) * Math.Exp(-t / decay);
                b[i0 + i] += (float)((Math.Sin(w) + 0.6 * Math.Sin(w * 1.004)) / 1.6 * env * gain);
            }
        }

        // Tiny high blips scattered after the chord, like glitter.
        private static void Sparkle(float[] b, float start, float dur, float gain, int seed)
        {
            var rnd = new Random(seed);
            for (int k = 0; k < 8; k++)
            {
                float at = start + (float)rnd.NextDouble() * dur * (0.3f + 0.7f * k / 8f);
                Glass(b, at, 3000f + (float)rnd.NextDouble() * 3000f, gain * (1f - k / 10f), 0.08f);
            }
        }

        // Four damped comb filters: a small bright room.
        private static void Reverb(float[] b, float mix)
        {
            int[] delays = { (int)(0.0297 * Rate), (int)(0.0371 * Rate), (int)(0.0411 * Rate), (int)(0.0437 * Rate) };
            var wet = new float[b.Length];
            foreach (int d in delays)
            {
                var line = new float[d];
                int pos = 0;
                float damp = 0f;
                for (int i = 0; i < b.Length; i++)
                {
                    float y = line[pos];
                    damp += 0.35f * (y - damp);
                    line[pos] = b[i] + damp * 0.72f;
                    pos = (pos + 1) % d;
                    wet[i] += y * 0.25f;
                }
            }
            for (int i = 0; i < b.Length; i++) b[i] += wet[i] * mix;
        }

        private static void Normalize(float[] b, float peak)
        {
            float max = 1e-6f;
            foreach (float v in b) max = Math.Max(max, Math.Abs(v));
            float k = peak / max;
            for (int i = 0; i < b.Length; i++) b[i] *= k;
            // short fade at the very end so the clip never clicks
            int fade = Rate / 20;
            for (int i = 0; i < fade; i++) b[b.Length - 1 - i] *= i / (float)fade;
        }
    }
}
