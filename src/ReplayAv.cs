using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace NowOverlayer
{
    // Webcam and microphone in replays.
    //
    // Webcam: WebcamView hands over the part of the camera picture that is on screen (after crop / zoom / mirror),
    // copied on the GPU at the size it is drawn at, so the replay looks exactly like the live item without storing
    // the camera's full 1280x720. Each picture becomes a JPEG (quality CamQuality, on a background thread) and goes to
    // a temp file next to the replays while recording, so a long attempt doesn't sit in memory. On playback the
    // pictures are read back from the replay file one at a time, in time with the song.
    //
    // Microphone: 16-bit mono PCM, deflated, with anchors (song time -> sample) a few times a second. On playback an
    // AudioSource follows the song: it is paused when the song stands still (pause menu) and pulled back in line
    // whenever it drifts more than a few frames.
    public static partial class Replay
    {
        public const int CamQuality = 92;    // JPEG quality: no visible loss at the drawn size
        private const int CamMaxQueue = 24;  // pictures waiting to be encoded before new ones are skipped
        private const int MicMaxRate = 32000;

        public static float AvFps => Main.Settings.Replay60 ? 60f : 30f;

        // Through reflection: these also have Span overloads (netstandard 2.1) that this net48 project can't resolve.
        private static readonly System.Reflection.MethodInfo EncodeJpg = typeof(ImageConversion).GetMethod("EncodeArrayToJPG",
            new[] { typeof(Array), typeof(GraphicsFormat), typeof(uint), typeof(uint), typeof(uint), typeof(int) });
        private static readonly System.Reflection.MethodInfo LoadJpg = typeof(ImageConversion).GetMethod("LoadImage",
            new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });
        private static readonly System.Reflection.MethodInfo GetData = typeof(AudioClip).GetMethod("GetData", new[] { typeof(float[]), typeof(int) });

        public static bool LoadImage(Texture2D tex, byte[] data) => (bool)LoadJpg.Invoke(null, new object[] { tex, data, false });

        public class CamFrame
        {
            public string Id;
            public double Time;
            public int W, H;
            public long Offset; // in the temp file while recording, in the replay file when read
            public int Length;
        }

        private class CamJob
        {
            public string Id;
            public double Time;
            public int W, H;
            public byte[] Rgba;
        }

        public struct MicAnchor
        {
            public double Song;
            public int Sample;
        }

        // ---- webcam: recording ----

        // A token for one webcam picture if one is due now (else null); handed back with the picture once the GPU has
        // copied it, so a picture from the previous attempt never lands in the next one.
        public static object CamDue(string id)
        {
            Take rec = _rec;
            if (rec == null || !Main.Settings.ReplayCam || string.IsNullOrEmpty(id)) return null;
            float now = Time.unscaledTime;
            lock (rec.CamLast)
            {
                if (rec.CamLast.TryGetValue(id, out float last) && now - last < 0.9f / AvFps) return null;
                lock (rec.CamJobs)
                {
                    if (rec.CamJobs.Count >= CamMaxQueue) return null; // the encoder is behind: skip, never pile up
                }
                rec.CamLast[id] = now;
            }
            return rec;
        }

        public static double SongNow => SongTime();

        // The GPU copy of a picture arrived (main thread). rgba: bottom row first, as read back.
        public static void OnCamFrame(object token, string id, double time, int w, int h, byte[] rgba)
        {
            var rec = token as Take;
            if (rec == null || rec != _rec) return;
            Interlocked.Increment(ref rec.Pending);
            bool start;
            lock (rec.CamJobs)
            {
                rec.CamJobs.Enqueue(new CamJob { Id = id, Time = time, W = w, H = h, Rgba = rgba });
                start = !rec.CamEncoding;
                rec.CamEncoding = true;
            }
            if (start) ThreadPool.QueueUserWorkItem(_ => CamLoop(rec));
        }

        private static void CamLoop(Take rec)
        {
            while (true)
            {
                CamJob job;
                lock (rec.CamJobs)
                {
                    if (rec.CamJobs.Count == 0)
                    {
                        rec.CamEncoding = false;
                        return;
                    }
                    job = rec.CamJobs.Dequeue();
                }
                try
                {
                    var jpg = (byte[])EncodeJpg.Invoke(null, new object[] { job.Rgba, GraphicsFormat.R8G8B8A8_UNorm, (uint)job.W, (uint)job.H, 0u, CamQuality });
                    lock (rec.Cams)
                    {
                        if (rec.CamFile == null)
                        {
                            Directory.CreateDirectory(Folder);
                            rec.CamPath = System.IO.Path.Combine(Folder, DateTime.Now.Ticks + ".camtmp");
                            rec.CamFile = new FileStream(rec.CamPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 16);
                        }
                        long at = rec.CamFile.Position;
                        rec.CamFile.Write(jpg, 0, jpg.Length);
                        rec.Cams.Add(new CamFrame { Id = job.Id, Time = job.Time, W = job.W, H = job.H, Offset = at, Length = jpg.Length });
                    }
                }
                catch (Exception e)
                {
                    Main.LogError("Replay webcam frame failed", e);
                }
                Interlocked.Decrement(ref rec.Pending);
            }
        }

        // A recording that won't be saved: its temp file goes once the encoder is done with it.
        private static void Drop(Take rec)
        {
            if (rec == null) return;
            new Thread(() =>
            {
                for (int i = 0; i < 600 && Volatile.Read(ref rec.Pending) > 0; i++) Thread.Sleep(25);
                CloseCamFile(rec);
            }) { IsBackground = true, Name = "NowOverlayer.ReplayDrop" }.Start();
        }

        private static void CloseCamFile(Take rec)
        {
            lock (rec.Cams)
            {
                try
                {
                    rec.CamFile?.Dispose();
                    if (rec.CamPath != null && File.Exists(rec.CamPath)) File.Delete(rec.CamPath);
                }
                catch (Exception)
                {
                    // removed by Prune later
                }
                rec.CamFile = null;
                rec.CamPath = null;
            }
        }

        // ---- microphone: recording ----

        private static AudioClip _micClip;
        private static string _micDev;
        private static int _micPos, _micRate;
        private static float _micUsedAt = -100f, _micRetryAt;
        private static float[] _micBuf = new float[4096];
        private static byte[] _micBytes = new byte[8192];

        // Where microphone samples go: a replay take, or the sync check (MicSync). 16-bit mono PCM + anchors.
        public class MicSink
        {
            public readonly MemoryStream Pcm = new MemoryStream();
            public int Rate, Samples;
            public readonly List<MicAnchor> Anchors = new List<MicAnchor>();

            public short[] ToShorts()
            {
                byte[] b = Pcm.ToArray();
                var s = new short[b.Length / 2];
                Buffer.BlockCopy(b, 0, s, 0, s.Length * 2);
                return s;
            }
        }

        // replays play the microphone at twice the recorded level: 100% on the slider = the old 200% (50% = the old 100%)
        public const float MicBoost = 2f;

        public static bool MicRunning => _micClip;

        private static void MicTick()
        {
            Settings s = Main.Settings;
            Take rec = _rec;
            MicSink sync = MicSync.Sink;
            if (rec != null || sync != null) _micUsedAt = Time.unscaledTime;
            // the microphone stays open between attempts (it takes a moment to start), closed a while after the last
            bool want = (s.ReplayRecord && s.ReplayMic || sync != null) && Time.unscaledTime - _micUsedAt < 20f;
            if (!want)
            {
                if (_micClip) StopMic();
                return;
            }
            string dev = MicDevice(s.ReplayMicDevice);
            if (!_micClip || _micDev != dev)
            {
                if (Time.unscaledTime < _micRetryAt) return;
                _micRetryAt = Time.unscaledTime + 5f; // no microphone (or it failed): ask Windows again later
                StartMic(dev);
                return;
            }
            int pos = Microphone.GetPosition(_micDev);
            if (pos < 0) return;
            int len = _micClip.samples, n = (pos - _micPos + len) % len;
            if (n == 0) return;
            int at = _micPos;
            _micPos = pos; // always moves on, so a new attempt starts with what the microphone hears now
            MicSink take = null;
            if (rec != null && s.ReplayMic)
            {
                if (rec.Mic == null) rec.Mic = new MicSink { Rate = _micRate };
                take = rec.Mic;
            }
            if (take == null && sync == null) return;
            if (sync != null && sync.Rate == 0) sync.Rate = _micRate;
            float gain = Mathf.Clamp(s.ReplayMicGain, 0.1f, 8f);
            while (n > 0)
            {
                int k = Math.Min(n, _micBuf.Length);
                GetData.Invoke(_micClip, new object[] { _micBuf, at }); // wraps around the looping clip
                for (int i = 0; i < k; i++)
                {
                    int v = (int)(Mathf.Clamp(_micBuf[i] * gain, -1f, 1f) * 32767f);
                    _micBytes[i * 2] = (byte)v;
                    _micBytes[i * 2 + 1] = (byte)(v >> 8);
                }
                Append(take, k);
                Append(sync, k);
                at = (at + k) % len;
                n -= k;
            }
            double song = SongTime();
            Anchor(take, song);
            Anchor(sync, song);
        }

        private static void Append(MicSink sink, int k)
        {
            if (sink == null || sink.Samples > _micRate * 60 * 30) return; // 30 minutes is plenty
            sink.Pcm.Write(_micBytes, 0, k * 2);
            sink.Samples += k;
        }

        // the newest sample was heard at this song time
        private static void Anchor(MicSink sink, double song)
        {
            if (sink == null) return;
            List<MicAnchor> an = sink.Anchors;
            MicAnchor lastA = an.Count > 0 ? an[an.Count - 1] : default(MicAnchor);
            if (an.Count == 0 || Math.Abs(song - lastA.Song) >= 0.25 || sink.Samples - lastA.Sample >= sink.Rate / 2)
                an.Add(new MicAnchor { Song = song, Sample = sink.Samples });
        }

        // null = Windows' default; a saved device that is gone falls back to it
        private static string MicDevice(string want)
        {
            if (string.IsNullOrEmpty(want)) return null;
            foreach (string d in Microphone.devices)
            {
                if (d == want) return d;
            }
            return null;
        }

        private static void StartMic(string dev)
        {
            StopMic();
            try
            {
                if (Microphone.devices.Length == 0) return;
                Microphone.GetDeviceCaps(dev, out int min, out int max);
                _micRate = min == 0 && max == 0 ? MicMaxRate : Mathf.Clamp(MicMaxRate, min, max);
                _micClip = Microphone.Start(dev, true, 4, _micRate);
                _micDev = dev;
                _micPos = 0;
            }
            catch (Exception e)
            {
                Main.LogError("Microphone start failed", e);
                _micClip = null;
                _micUsedAt = -100f;
            }
        }

        public static void StopMic()
        {
            if (!_micClip) return;
            try
            {
                Microphone.End(_micDev);
            }
            catch (Exception)
            {
                // already gone
            }
            UnityEngine.Object.Destroy(_micClip);
            _micClip = null;
        }

        public static string[] MicNames()
        {
            try
            {
                return Microphone.devices;
            }
            catch (Exception)
            {
                return new string[0];
            }
        }

        // ---- file ----

        // After the keys: the microphone, then the webcam index and the pictures one after another.
        private static void WriteAv(BinaryWriter w, Take rec, List<CamFrame> cams)
        {
            MicSink m = rec.Mic;
            bool mic = m != null && m.Samples > 0;
            w.Write(mic);
            if (mic)
            {
                w.Write(m.Rate);
                w.Write(m.Anchors.Count);
                foreach (MicAnchor a in m.Anchors)
                {
                    w.Write(a.Song);
                    w.Write(a.Sample);
                }
                w.Write(m.Samples);
                byte[] packed = Deflate(m.Pcm.ToArray());
                w.Write(packed.Length);
                w.Write(packed);
            }
            w.Write(cams.Count);
            foreach (CamFrame f in cams)
            {
                w.Write(f.Id);
                w.Write(f.Time);
                w.Write(f.W);
                w.Write(f.H);
                w.Write(f.Length);
            }
            w.Flush();
            if (cams.Count == 0) return;
            var buf = new byte[1 << 16];
            lock (rec.Cams)
            {
                rec.CamFile.Flush();
                foreach (CamFrame f in cams)
                {
                    rec.CamFile.Position = f.Offset;
                    int left = f.Length;
                    while (left > 0)
                    {
                        int got = rec.CamFile.Read(buf, 0, Math.Min(buf.Length, left));
                        if (got <= 0) throw new EndOfStreamException("webcam temp file");
                        w.BaseStream.Write(buf, 0, got);
                        left -= got;
                    }
                }
            }
        }

        // Pieces read by Read(full) for Arm to set up.
        private static List<CamFrame> _readCams;
        private static int _readMicRate;
        private static List<MicAnchor> _readAnchors;
        private static short[] _readMic;

        private static void ReadAv(BinaryReader r, FileStream fs, string path)
        {
            _readCams = null;
            _readMic = null;
            _readAnchors = null;
            if (r.ReadBoolean())
            {
                _readMicRate = r.ReadInt32();
                int n = r.ReadInt32();
                var an = new List<MicAnchor>(n);
                for (int i = 0; i < n; i++) an.Add(new MicAnchor { Song = r.ReadDouble(), Sample = r.ReadInt32() });
                int samples = r.ReadInt32();
                byte[] pcm = Inflate(r.ReadBytes(r.ReadInt32()), samples * 2);
                var mic = new short[samples];
                Buffer.BlockCopy(pcm, 0, mic, 0, samples * 2);
                _readAnchors = an;
                _readMic = mic;
            }
            int count = r.ReadInt32();
            var cams = new List<CamFrame>(count);
            for (int i = 0; i < count; i++)
                cams.Add(new CamFrame { Id = r.ReadString(), Time = r.ReadDouble(), W = r.ReadInt32(), H = r.ReadInt32(), Length = r.ReadInt32() });
            long at = fs.Position;
            foreach (CamFrame f in cams)
            {
                f.Offset = at;
                at += f.Length;
            }
            if (count > 0) _readCams = cams;
            _camPath = path;
        }

        // ---- playback ----

        private static string _camPath;
        private static FileStream _camFile;
        private static Dictionary<string, CamPlayer> _cams;
        private static AudioSource _micSrc;
        private static AudioClip _micPlay;
        private static List<MicAnchor> _micAnchors;
        private static float[] _micData;
        private static double _lastSong = double.NaN;
        private static float _songMovedAt;

        // Called by Arm right after Read(full).
        private static void SetUpAv()
        {
            if (_readCams != null)
            {
                try
                {
                    _camFile = new FileStream(_camPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
                    var byId = new Dictionary<string, List<CamFrame>>();
                    foreach (CamFrame f in _readCams)
                    {
                        if (!byId.TryGetValue(f.Id, out List<CamFrame> l)) byId[f.Id] = l = new List<CamFrame>();
                        l.Add(f);
                    }
                    _cams = new Dictionary<string, CamPlayer>();
                    foreach (KeyValuePair<string, List<CamFrame>> kv in byId)
                    {
                        kv.Value.Sort((a, b) => a.Time.CompareTo(b.Time));
                        _cams[kv.Key] = new CamPlayer(kv.Value);
                    }
                }
                catch (Exception e)
                {
                    Main.LogError("Replay webcam open failed", e);
                }
            }
            if (_readMic != null && _readMic.Length > 0 && _readAnchors.Count > 0 && Overlay.Instance)
            {
                try
                {
                    var data = new float[_readMic.Length];
                    for (int i = 0; i < data.Length; i++) data[i] = Mathf.Clamp(_readMic[i] * (MicBoost / 32768f), -1f, 1f);
                    var create = typeof(AudioClip).GetMethod("Create", new[] { typeof(string), typeof(int), typeof(int), typeof(int), typeof(bool) });
                    var setData = typeof(AudioClip).GetMethod("SetData", new[] { typeof(float[]), typeof(int) });
                    _micPlay = (AudioClip)create.Invoke(null, new object[] { "NowReplayMic", data.Length, 1, _readMicRate, false });
                    setData.Invoke(_micPlay, new object[] { data, 0 });
                    _micAnchors = _readAnchors;
                    _micData = data;
                    if (!_micSrc)
                    {
                        _micSrc = Overlay.Instance.gameObject.AddComponent<AudioSource>();
                        _micSrc.playOnAwake = false;
                        _micSrc.spatialBlend = 0f;
                        _micSrc.loop = false;
                    }
                    _micSrc.clip = _micPlay;
                }
                catch (Exception e)
                {
                    Main.LogError("Replay microphone load failed", e);
                }
            }
            _readCams = null;
            _readMic = null;
            _readAnchors = null;
        }

        private static void StopAv()
        {
            if (_micSrc)
            {
                _micSrc.Stop();
                _micSrc.clip = null;
            }
            if (_micPlay) UnityEngine.Object.Destroy(_micPlay);
            _micPlay = null;
            _micAnchors = null;
            _cams = null;
            try
            {
                _camFile?.Dispose();
            }
            catch (Exception)
            {
                // closed
            }
            _camFile = null;
            _micData = null;
            try
            {
                _webFile?.Dispose();
            }
            catch (Exception)
            {
                // closed
            }
            _webFile = null;
        }

        // the last recorded moment of the webcams and the microphone (song time)
        private static double AvEnd()
        {
            double end = -1.0;
            if (_cams != null)
            {
                foreach (CamPlayer p in _cams.Values) end = Math.Max(end, p.End);
            }
            if (_micAnchors != null && _micAnchors.Count > 0) end = Math.Max(end, _micAnchors[_micAnchors.Count - 1].Song);
            return end;
        }

        // Every frame (Overlay.Update), whether the level runs or not.
        public static void Tick()
        {
            try
            {
                TailTick();
                MicTick();
                PlayMic();
                NudgeTick();
            }
            catch (Exception e)
            {
                Main.LogError("Replay audio failed", e);
                StopMic();
            }
        }

        private static void PlayMic()
        {
            if (!_micSrc) return;
            if (!Playing || !_micPlay || _micAnchors == null || ReplayExport.Active) // a video mixes it in itself (MicMix)
            {
                if (_micSrc.isPlaying) _micSrc.Stop();
                return;
            }
            double t = SongTime();
            float now = Time.unscaledTime;
            if (t != _lastSong)
            {
                _lastSong = t;
                _songMovedAt = now;
            }
            long want = MicWant(t);
            bool still = now - _songMovedAt > 0.12f; // paused: the song time stands
            _micSrc.volume = Mathf.Clamp01(Main.Settings.ReplayMicVolume);
            if (still || want < 0 || want >= _micPlay.samples)
            {
                if (_micSrc.isPlaying) _micSrc.Pause();
                return;
            }
            if (!_micSrc.isPlaying)
            {
                _micSrc.Play();
                _micSrc.timeSamples = (int)want;
            }
            else if (Math.Abs(_micSrc.timeSamples - want) > _micPlay.frequency * 0.06)
            {
                _micSrc.timeSamples = (int)want;
            }
        }

        // The sample to play at song time t. The mic heard everything ReplayMicOffset late: real seconds, whatever speed
        // the level runs at.
        private static long MicWant(double t) => SampleAt(t) + (long)(Main.Settings.ReplayMicOffset * _micPlay.frequency);

        public static bool HasMicNow => Playing && _micData != null;

        private static double _mixAt = -1.0;

        // For a video: adds the microphone to a block of stereo sound that starts at song time t.
        public static void MicMix(float[] stereo, int frames, int rate, double t)
        {
            if (_micData == null || !_micPlay || _micAnchors == null) return;
            double want = MicWant(t), step = (double)_micPlay.frequency / rate;
            if (_mixAt < 0 || Math.Abs(_mixAt - want) > _micPlay.frequency * 0.04) _mixAt = want;
            float vol = Mathf.Clamp01(Main.Settings.ReplayMicVolume);
            double at = _mixAt;
            for (int i = 0; i < frames; i++, at += step)
            {
                long k = (long)Math.Floor(at);
                if (k < 0 || k + 1 >= _micData.Length) continue;
                float f = (float)(at - k), v = (_micData[k] * (1f - f) + _micData[k + 1] * f) * vol;
                stereo[i * 2] += v;
                stereo[i * 2 + 1] += v;
            }
            _mixAt = at;
        }

        // Ctrl+Alt+Left / Right while a replay with a microphone plays: 10 ms earlier / later, heard at once.
        private static bool _nudgeWas;

        private static void NudgeTick()
        {
            if (!HasMicNow || ReplayExport.Active || !Application.isFocused) return;
            bool mod = (GetAsyncKeyState(17) & 0x8000) != 0 && (GetAsyncKeyState(18) & 0x8000) != 0;
            bool left = mod && (GetAsyncKeyState(37) & 0x8000) != 0, right = mod && (GetAsyncKeyState(39) & 0x8000) != 0;
            if ((left || right) && !_nudgeWas)
            {
                Settings s = Main.Settings;
                s.ReplayMicOffset = Mathf.Clamp(Mathf.Round(s.ReplayMicOffset * 1000f + (left ? 10f : -10f)) / 1000f, -1f, 1f);
                s.Save(Main.Mod);
                Overlay.Instance?.ShowToast(Loc.T("마이크 싱크 · ") + (s.ReplayMicOffset >= 0 ? "+" : "") + Mathf.RoundToInt(s.ReplayMicOffset * 1000f) + " ms");
            }
            _nudgeWas = left || right;
        }

        // The recorded sample that was heard at song time t.
        private static long SampleAt(double t) => SampleAt(_micAnchors, _micPlay.frequency, t);

        public static long SampleAt(List<MicAnchor> an, double rate, double t)
        {
            int lo = 0, hi = an.Count - 1, i = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (an[mid].Song <= t)
                {
                    i = mid;
                    lo = mid + 1;
                }
                else hi = mid - 1;
            }
            if (i < 0) return (long)(an[0].Sample - (an[0].Song - t) * rate);
            MicAnchor a = an[i];
            if (i + 1 < an.Count)
            {
                MicAnchor b = an[i + 1];
                if (b.Song > a.Song) return (long)(a.Sample + (b.Sample - a.Sample) * (t - a.Song) / (b.Song - a.Song));
            }
            return (long)(a.Sample + (t - a.Song) * rate);
        }

        // One webcam item's pictures during a replay: the JPEG for any song time, read from the file on demand.
        public class CamPlayer
        {
            private readonly List<CamFrame> _frames;
            private int _shown = -1;
            private byte[] _buf = new byte[0];

            public CamPlayer(List<CamFrame> frames)
            {
                _frames = frames;
            }

            public double End => _frames.Count > 0 ? _frames[_frames.Count - 1].Time : -1.0;

            // The picture at song time t, or null when it is the same one as last time.
            public byte[] At(double t)
            {
                int lo = 0, hi = _frames.Count - 1, i = 0;
                while (lo <= hi)
                {
                    int mid = (lo + hi) / 2;
                    if (_frames[mid].Time <= t)
                    {
                        i = mid;
                        lo = mid + 1;
                    }
                    else hi = mid - 1;
                }
                if (i == _shown || _camFile == null) return null;
                _shown = i;
                CamFrame f = _frames[i];
                if (_buf.Length != f.Length) _buf = new byte[f.Length];
                _camFile.Position = f.Offset;
                int got = 0;
                while (got < f.Length)
                {
                    int n = _camFile.Read(_buf, got, f.Length - got);
                    if (n <= 0) return null;
                    got += n;
                }
                return _buf;
            }
        }

        public static CamPlayer CamFor(string id) =>
            Playing && _cams != null && id != null && _cams.TryGetValue(id, out CamPlayer p) ? p : null;

        // the first webcam of the replay, whatever item it was recorded from
        public static CamPlayer AnyCam()
        {
            if (!Playing || _cams == null) return null;
            foreach (CamPlayer p in _cams.Values) return p;
            return null;
        }
    }
}
