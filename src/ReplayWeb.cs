using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace NowOverlayer
{
    // Web page items in replays, stored like a tiny video codec so a chat window can be kept at up to 30 frames a
    // second without the files blowing up:
    //   - a key frame (the whole page) every KeyEvery seconds and whenever the size changes;
    //   - otherwise only what changed: the page's rows can first be shifted by a few pixels (a chat scrolling up),
    //     then the one rectangle that still differs is stored. A page that did not change stores nothing.
    // Frames are encoded on one background thread per recording, in order (each frame depends on the one before).
    public static partial class Replay
    {
        private static float WebFps => AvFps; // most web frames kept per second and item (30, or 60 with Replay60)
        private const double KeyEvery = 8.0; // seconds between key frames (how far back a seek must replay)

        public class WebFrame
        {
            public string Id;
            public double Time;
            public int W, H;
            public bool Key;
            public int Shift;          // rows move by this much first: row y takes old row y + Shift
            public int X, Y, RW, RH;   // then this rectangle is replaced (whole page on a key frame)
            public byte[] Deflated;    // null when read from a file: Offset / Length say where it is
            public long Offset;
            public int Length;
        }

        // What one web page item needs to encode its next frame.
        private class WebEncoder
        {
            public byte[] Prev;
            public ulong[] PrevRows; // row hashes of Prev
            public int W, H;
            public double LastKey = double.MinValue;
            public float LastAt = -100f;
        }

        private class WebJob
        {
            public string Id;
            public double Time;
            public int W, H;
            public byte[] Bgra;
        }

        // A web page item drew a new frame (main thread). The array is the helper's own and not reused afterwards.
        public static void OnWebFrame(string id, int w, int h, byte[] bgra)
        {
            Take rec = _rec;
            if (rec == null || !Main.Settings.ReplayWeb || string.IsNullOrEmpty(id)) return;
            float now = Time.unscaledTime;
            WebEncoder enc;
            lock (rec.Encoders)
            {
                if (!rec.Encoders.TryGetValue(id, out enc)) rec.Encoders[id] = enc = new WebEncoder();
            }
            if (now - enc.LastAt < 0.9f / WebFps) return;
            enc.LastAt = now;
            Interlocked.Increment(ref rec.Pending);
            bool start;
            lock (rec.Jobs)
            {
                rec.Jobs.Enqueue(new WebJob { Id = id, Time = SongTime(), W = w, H = h, Bgra = bgra });
                start = !rec.Encoding;
                rec.Encoding = true;
            }
            if (start) ThreadPool.QueueUserWorkItem(_ => EncodeLoop(rec));
        }

        private static void EncodeLoop(Take rec)
        {
            while (true)
            {
                WebJob job;
                lock (rec.Jobs)
                {
                    if (rec.Jobs.Count == 0)
                    {
                        rec.Encoding = false;
                        return;
                    }
                    job = rec.Jobs.Dequeue();
                }
                try
                {
                    WebEncoder enc;
                    lock (rec.Encoders) enc = rec.Encoders[job.Id];
                    WebFrame f = Encode(enc, job);
                    if (f != null)
                    {
                        lock (rec.Frames) rec.Frames.Add(f);
                    }
                }
                catch (Exception)
                {
                    // frame dropped
                }
                Interlocked.Decrement(ref rec.Pending);
            }
        }

        private static WebFrame Encode(WebEncoder enc, WebJob job)
        {
            byte[] cur = job.Bgra;
            int w = job.W, h = job.H;
            var f = new WebFrame { Id = job.Id, Time = job.Time, W = w, H = h };
            if (enc.Prev == null || enc.W != w || enc.H != h || job.Time - enc.LastKey >= KeyEvery || job.Time < enc.LastKey)
            {
                f.Key = true;
                f.RW = w;
                f.RH = h;
                f.Deflated = Deflate(cur);
                enc.LastKey = job.Time;
                enc.PrevRows = null;
            }
            else
            {
                int stride = w * 4;
                ulong[] hp = enc.PrevRows ?? RowHashes(enc.Prev, w, h), hc = RowHashes(cur, w, h);
                enc.PrevRows = hc;
                int shift = BestShift(hp, hc, h);
                byte[] basis = shift == 0 ? enc.Prev : Shifted(enc.Prev, w, h, shift);
                if (!DirtyRect(basis, cur, w, h, out int x0, out int y0, out int x1, out int y1))
                {
                    if (shift == 0)
                    {
                        enc.Prev = cur;
                        return null; // nothing changed
                    }
                    x0 = y0 = 0;
                    x1 = y1 = -1;
                }
                f.Shift = shift;
                f.X = x0;
                f.Y = y0;
                f.RW = x1 - x0 + 1;
                f.RH = y1 - y0 + 1;
                var rect = new byte[Math.Max(0, f.RW * f.RH * 4)];
                for (int y = 0; y < f.RH; y++) Buffer.BlockCopy(cur, (y0 + y) * stride + x0 * 4, rect, y * f.RW * 4, f.RW * 4);
                f.Deflated = Deflate(rect);
            }
            enc.Prev = cur;
            enc.W = w;
            enc.H = h;
            return f;
        }

        // FNV-1a over each row.
        private static ulong[] RowHashes(byte[] img, int w, int h)
        {
            var hs = new ulong[h];
            int stride = w * 4;
            for (int y = 0; y < h; y++)
            {
                ulong x = 14695981039346656037UL;
                for (int i = y * stride, end = i + stride; i < end; i++) x = (x ^ img[i]) * 1099511628211UL;
                hs[y] = x;
            }
            return hs;
        }

        // The row shift that lines most rows of the old frame up with the new one; 0 unless clearly better.
        private static int BestShift(ulong[] prev, ulong[] cur, int h)
        {
            int Matches(int dy)
            {
                int n = 0;
                for (int y = 0; y < h; y++)
                {
                    int sy = y + dy;
                    if (sy >= 0 && sy < h && cur[y] == prev[sy]) n++;
                }
                return n;
            }
            int best = 0, bestN = Matches(0), limit = h / 2;
            for (int dy = -limit; dy <= limit; dy++)
            {
                if (dy == 0) continue;
                int n = Matches(dy);
                if (n > bestN + 8)
                {
                    best = dy;
                    bestN = n;
                }
            }
            return best;
        }

        // Row y takes row y + shift; rows with nothing to take keep what they had.
        private static byte[] Shifted(byte[] src, int w, int h, int shift)
        {
            var dst = (byte[])src.Clone();
            ShiftRows(dst, src, w, h, shift);
            return dst;
        }

        private static void ShiftRows(byte[] dst, byte[] src, int w, int h, int shift)
        {
            int stride = w * 4;
            for (int y = 0; y < h; y++)
            {
                int sy = y + shift;
                if (sy >= 0 && sy < h) Buffer.BlockCopy(src, sy * stride, dst, y * stride, stride);
            }
        }

        private static bool DirtyRect(byte[] a, byte[] b, int w, int h, out int x0, out int y0, out int x1, out int y1)
        {
            x0 = w;
            y0 = h;
            x1 = y1 = -1;
            int stride = w * 4;
            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                int first = -1, last = -1;
                for (int x = 0; x < w; x++)
                {
                    int i = row + x * 4;
                    if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2] || a[i + 3] != b[i + 3])
                    {
                        if (first < 0) first = x;
                        last = x;
                    }
                }
                if (first < 0) continue;
                if (first < x0) x0 = first;
                if (last > x1) x1 = last;
                if (y < y0) y0 = y;
                y1 = y;
            }
            return x1 >= 0;
        }

        // ---- playback ----

        // Rebuilds one web page item's picture at any song time from its key and change frames.
        public class WebPlayer
        {
            private readonly List<WebFrame> _frames;
            private byte[] _canvas, _tmp;
            private int _applied = -1, _w, _h;

            public WebPlayer(List<WebFrame> frames)
            {
                _frames = frames;
            }

            // The picture at song time t; changed is false when it is the same as last time.
            public byte[] At(double t, out int w, out int h, out bool changed)
            {
                int target = -1, lo = 0, hi = _frames.Count - 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) / 2;
                    if (_frames[mid].Time <= t)
                    {
                        target = mid;
                        lo = mid + 1;
                    }
                    else hi = mid - 1;
                }
                if (target < 0) target = 0;
                changed = target != _applied;
                if (changed) Seek(target);
                w = _w;
                h = _h;
                return _canvas;
            }

            private void Seek(int target)
            {
                int from = _applied + 1;
                if (target < _applied || _canvas == null) from = 0;
                // start from the last key frame on the way (or before the target when going back)
                for (int i = target; i >= from; i--)
                {
                    if (_frames[i].Key)
                    {
                        from = i;
                        break;
                    }
                }
                if (from == 0 && !_frames[0].Key) return; // no key frame yet: nothing to draw from
                for (int i = from; i <= target; i++) Apply(_frames[i]);
                _applied = target;
            }

            private void Apply(WebFrame f)
            {
                if (f.Key || _canvas == null || f.W != _w || f.H != _h)
                {
                    if (!f.Key) return;
                    _w = f.W;
                    _h = f.H;
                    _canvas = Inflate(Data(f), _w * _h * 4);
                    return;
                }
                int stride = _w * 4;
                if (f.Shift != 0)
                {
                    if (_tmp == null || _tmp.Length != _canvas.Length) _tmp = new byte[_canvas.Length];
                    Buffer.BlockCopy(_canvas, 0, _tmp, 0, _canvas.Length);
                    ShiftRows(_canvas, _tmp, _w, _h, f.Shift);
                }
                if (f.RW <= 0 || f.RH <= 0) return;
                byte[] rect = Inflate(Data(f), f.RW * f.RH * 4);
                for (int y = 0; y < f.RH; y++) Buffer.BlockCopy(rect, y * f.RW * 4, _canvas, (f.Y + y) * stride + f.X * 4, f.RW * 4);
            }
        }

        private static Dictionary<string, WebPlayer> _web;
        private static System.IO.FileStream _webFile;

        private static byte[] Data(WebFrame f)
        {
            if (f.Deflated != null) return f.Deflated;
            var b = new byte[f.Length];
            _webFile.Position = f.Offset;
            for (int got = 0; got < b.Length;)
            {
                int n = _webFile.Read(b, got, b.Length - got);
                if (n <= 0) break;
                got += n;
            }
            return b;
        }

        // The web page item's player during playback, or null.
        public static WebPlayer WebFor(string id) =>
            Playing && _web != null && id != null && _web.TryGetValue(id, out WebPlayer p) ? p : null;
    }
}
