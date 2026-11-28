using System;

namespace NowOverlayer
{
    // Result sounds, synthesized at start-up (no audio files). Plain System.Math so the same code can be run outside
    // the game to write WAV previews.
    //   Clear: an airy rising whoosh, then a soft pop and a bright glassy arpeggio when the rank lands (0.45 s).
    //   Fail:  a short falling whoosh as the card flies in, then a muffled thud and two soft falling notes (0.32 s).
    public static class ResultSfx
    {
        public const int Rate = 44100;
        public const float ClearHit = 0.45f, FailHit = 0.32f;

        public static float[] Clear()
        {
            var b = new float[(int)(Rate * 2.4)];
            Whoosh(b, 0f, ClearHit + 0.02f, true, 1.1f, 7);
            Pop(b, ClearHit, 0.55f, 210f, 62f);
            // C6 E6 G6 C7: a major arpeggio that rolls upward
            Bell(b, ClearHit, 1046.5f, 0.42f, 0.55f, true);
            Bell(b, ClearHit + 0.075f, 1318.5f, 0.34f, 0.5f, true);
            Bell(b, ClearHit + 0.15f, 1568f, 0.30f, 0.5f, true);
            Bell(b, ClearHit + 0.26f, 2093f, 0.26f, 0.7f, true);
            Sparkle(b, ClearHit + 0.05f, 0.9f, 0.05f, 11);
            Reverb(b, 0.26f);
            Normalize(b, 0.8f);
            return b;
        }

        public static float[] Fail()
        {
            var b = new float[(int)(Rate * 1.6)];
            Whoosh(b, 0f, FailHit + 0.02f, false, 1.2f, 5);
            Pop(b, FailHit, 0.65f, 150f, 48f);
            // E5 then C5, mellow (no bright partials)
            Bell(b, FailHit + 0.02f, 659.25f, 0.30f, 0.45f, false);
            Bell(b, FailHit + 0.16f, 523.25f, 0.30f, 0.6f, false);
            Reverb(b, 0.22f);
            Normalize(b, 0.7f);
            return b;
        }

        // Band-limited noise whose brightness sweeps up (or down) and swells into the hit.
        private static void Whoosh(float[] b, float start, float dur, bool up, float gain, int seed)
        {
            var rnd = new Random(seed);
            int i0 = (int)(start * Rate), n = (int)(dur * Rate);
            float lp = 0f, lp2 = 0f;
            for (int i = 0; i < n && i0 + i < b.Length; i++)
            {
                float p = i / (float)n;
                float cutoff = up ? 250f + 5200f * p * p : 4200f - 3800f * p;
                float a = 1f - (float)Math.Exp(-2.0 * Math.PI * cutoff / Rate);
                float x = (float)(rnd.NextDouble() * 2.0 - 1.0);
                lp += a * (x - lp);
                lp2 += 0.02f * (lp - lp2); // remove the rumble
                float env = up ? p * p * (float)Math.Sqrt(1f - p) * 2.6f : (float)Math.Sin(Math.PI * p) * (1f - 0.5f * p);
                b[i0 + i] += (lp - lp2) * env * gain;
            }
        }

        // A sine that drops in pitch fast: a soft "pop" (high from) or "thud" (low from).
        private static void Pop(float[] b, float start, float gain, float from, float to)
        {
            int i0 = (int)(start * Rate), n = (int)(0.28f * Rate);
            double phase = 0;
            for (int i = 0; i < n && i0 + i < b.Length; i++)
            {
                float t = i / (float)Rate;
                float f = to + (from - to) * (float)Math.Exp(-t / 0.035);
                phase += 2.0 * Math.PI * f / Rate;
                float env = (1f - (float)Math.Exp(-t / 0.002)) * (float)Math.Exp(-t / 0.075);
                b[i0 + i] += (float)Math.Sin(phase) * env * gain;
            }
        }

        // Glass bell: a fundamental, two quickly fading upper partials and a slightly detuned twin for shimmer.
        private static void Bell(float[] b, float start, float f, float gain, float decay, bool bright)
        {
            int i0 = (int)(start * Rate), n = (int)((decay * 4f) * Rate);
            for (int i = 0; i < n && i0 + i < b.Length; i++)
            {
                double t = i / (double)Rate;
                double w = 2.0 * Math.PI * f * t;
                double s = Math.Sin(w) + 0.5 * Math.Sin(w * 1.0035);
                if (bright) s += 0.32 * Math.Sin(w * 2.01) * Math.Exp(-t / 0.16) + 0.14 * Math.Sin(w * 3.98) * Math.Exp(-t / 0.07);
                else s += 0.12 * Math.Sin(w * 2.0) * Math.Exp(-t / 0.1);
                double env = (1.0 - Math.Exp(-t / 0.004)) * Math.Exp(-t / decay);
                b[i0 + i] += (float)(s / 1.5 * env * gain);
            }
        }

        // Tiny high blips scattered after the hit, like glitter.
        private static void Sparkle(float[] b, float start, float dur, float gain, int seed)
        {
            var rnd = new Random(seed);
            for (int k = 0; k < 9; k++)
            {
                float at = start + (float)rnd.NextDouble() * dur * (0.3f + 0.7f * k / 9f);
                float f = 2600f + (float)rnd.NextDouble() * 3400f;
                Bell(b, at, f, gain * (1f - k / 12f), 0.09f, false);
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
