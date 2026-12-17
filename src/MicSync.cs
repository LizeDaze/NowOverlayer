using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace NowOverlayer
{
    // Microphone sync check. A straight-line level (MicSync.adofai, written here: 120 BPM, kick hitsound) is played
    // while the microphone records. When it is cleared (or after a death with enough tiles) a window compares the two:
    // where the tile sounds were (the tiles' song times) and what the microphone heard (its waveform, on the same song
    // time as replays use). The delay between them is found by lining up every tile's sound and looking for the
    // shared rise (자동 맞추기), and can be nudged by hand. Saved as Settings.ReplayMicOffset: replays then play the
    // microphone that much earlier (or later). The same window sets the recording gain and the playback volume.
    public class MicSync : MonoBehaviour
    {
        private const int Tiles = 48;
        private const float Bpm = 120f;
        private const double Bin = 0.001;           // waveform resolution: 1 ms (tiles are 0.5 s apart: the search stays inside one beat)
        private const double FoldFrom = -0.2, FoldTo = 0.45, SearchFrom = -0.15, SearchTo = 0.34;

        private static MicSync _self;
        private static bool _pending;   // the sync level was started from the menu
        public static bool InSyncLevel { get; private set; }
        public static Replay.MicSink Sink { get; private set; }

        public static bool Open { get; private set; }

        private void Awake()
        {
            _self = this;
            enabled = false;
        }

        public static string LevelPath => Path.Combine(Path.Combine(Main.Mod.Path, "MicSync"), "MicSync.adofai");

        // ---- the level ----

        public static void Begin()
        {
            if (Replay.MicNames().Length == 0)
            {
                Overlay.Instance?.ShowToast(Loc.T("마이크를 찾지 못했어요"));
                return;
            }
            try
            {
                WriteLevel();
                scrController ctrl = ADOBase.controller ? ADOBase.controller : FindAnyObjectByType<scrController>();
                if (!ctrl)
                {
                    Overlay.Instance?.ShowToast(Loc.T("메인 메뉴에서 다시 눌러 주세요"));
                    return;
                }
                ClientMenu.Dismiss();
                EditorScene.Leave(); // the menu froze the level; the sync level loads over it
                Time.timeScale = 1f;
                GCS.speedTrialMode = false;
                GCS.practiceMode = false;
                GCS.checkpointNum = 0;
                _pending = true;
                ctrl.LoadCustomLevel(LevelPath, "NowOverlayerMicSync", false);
            }
            catch (Exception e)
            {
                _pending = false;
                Main.LogError("Mic sync level failed", e);
                Overlay.Instance?.ShowToast(Loc.T("싱크 맵을 열지 못했어요"));
            }
        }

        private static void WriteLevel()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LevelPath));
            var angles = new System.Text.StringBuilder();
            for (int i = 0; i < Tiles; i++) angles.Append(i == 0 ? "0" : ", 0");
            string json = "{\n" +
                "\t\"angleData\": [" + angles + "],\n" +
                "\t\"settings\": {\n" +
                "\t\t\"version\": 15,\n" +
                "\t\t\"artist\": \"ADOFAIOverlayer\",\n" +
                "\t\t\"song\": \"Mic Sync\",\n" +
                "\t\t\"author\": \"ADOFAIOverlayer\",\n" +
                "\t\t\"songFilename\": \"\",\n" +
                "\t\t\"bpm\": " + Bpm.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\n" +
                "\t\t\"volume\": 100,\n" +
                "\t\t\"offset\": 0,\n" +
                "\t\t\"pitch\": 100,\n" +
                "\t\t\"hitsound\": \"Kick\",\n" +
                "\t\t\"hitsoundVolume\": 100,\n" +
                "\t\t\"countdownTicks\": 4,\n" +
                "\t\t\"separateCountdownTime\": true,\n" +
                "\t\t\"backgroundColor\": \"101018\",\n" +
                "\t\t\"trackColor\": \"ff4757\"\n" +
                "\t},\n" +
                "\t\"actions\": [],\n" +
                "\t\"decorations\": []\n" +
                "}\n";
            File.WriteAllText(LevelPath, json, new System.Text.UTF8Encoding(false));
        }

        private static bool IsSyncLevel()
        {
            try
            {
                string p = ADOBase.levelPath;
                return !string.IsNullOrEmpty(p) && string.Equals(Path.GetFullPath(p), Path.GetFullPath(LevelPath), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ---- attempt hooks (Overlay) ----

        public static void OnAttemptStart()
        {
            InSyncLevel = _pending && IsSyncLevel();
            Sink = InSyncLevel ? new Replay.MicSink() : null;
            if (InSyncLevel) Overlay.Instance?.ShowToast(Loc.T("마이크 싱크 · 박자에 맞춰 끝까지 쳐 주세요"));
            else _pending = false;
        }

        public static void OnEnd(bool cleared)
        {
            Replay.MicSink sink = Sink;
            Sink = null;
            if (!InSyncLevel || sink == null) return;
            var tiles = new List<double>();
            try
            {
                var floors = ADOBase.lm.listFloors;
                int last = cleared ? floors.Count - 1 : (scrController.instance && scrController.instance.currFloor ? scrController.instance.currFloor.seqID : 0);
                for (int i = 1; i <= last && i < floors.Count; i++) tiles.Add(floors[i].entryTime);
            }
            catch (Exception e)
            {
                Main.LogError("Mic sync tiles failed", e);
            }
            if (tiles.Count < 8 || sink.Samples < sink.Rate || sink.Anchors.Count < 2)
            {
                Overlay.Instance?.ShowToast(Loc.T("타일을 조금 더 쳐야 비교할 수 있어요 · 다시 해 주세요"));
                return;
            }
            if (_self) _self.Show(sink, tiles, 1.2f);
        }

        public static void OnLeave()
        {
            Sink = null;
        }

        // ---- analysis ----

        private short[] _pcm;
        private int _rate;
        private List<Replay.MicAnchor> _anchors;
        private List<double> _tiles;
        private float[] _env;      // 1 ms peaks over [_t0, ...), normalized
        private double _t0;
        private float[] _fold;     // the average of every tile's surroundings, FoldFrom..FoldTo
        private double _offset, _auto;
        private float _confidence, _peakDb;
        private float _openAt, _showAt, _scrollT;

        private void Show(Replay.MicSink sink, List<double> tiles, float delay)
        {
            _pcm = sink.ToShorts();
            _rate = sink.Rate;
            _anchors = sink.Anchors;
            _tiles = tiles;
            Analyse();
            _offset = Main.Settings.ReplayMicOffset;
            _showAt = Time.unscaledTime + delay;
            _scrollT = 0f;
            enabled = true;
        }

        private void Analyse()
        {
            _t0 = _tiles[0] - 0.6;
            double t1 = _tiles[_tiles.Count - 1] + 1.0;
            int n = (int)((t1 - _t0) / Bin);
            _env = new float[n];
            float max = 1e-6f;
            int peak = 0;
            for (int i = 0; i < n; i++)
            {
                double t = _t0 + i * Bin;
                long a = Replay.SampleAt(_anchors, _rate, t), b = Replay.SampleAt(_anchors, _rate, t + Bin);
                a = Math.Max(0, a);
                b = Math.Min(_pcm.Length, Math.Max(a + 1, b));
                int m = 0;
                for (long k = a; k < b; k++)
                {
                    int v = Math.Abs((int)_pcm[k]);
                    if (v > m) m = v;
                }
                _env[i] = m;
                if (m > max) max = m;
                if (m > peak) peak = m;
            }
            for (int i = 0; i < n; i++) _env[i] /= max;
            _peakDb = peak > 0 ? 20f * Mathf.Log10(peak / 32768f) : -96f;

            int fn = (int)((FoldTo - FoldFrom) / Bin);
            _fold = new float[fn];
            for (int j = 0; j < fn; j++)
            {
                double x = FoldFrom + j * Bin;
                float sum = 0f;
                foreach (double tile in _tiles) sum += Env(tile + x);
                _fold[j] = sum / _tiles.Count;
            }
            // the delay is where the averaged sound rises the most (the tile sound starting)
            double best = 0.0;
            float bestRise = float.MinValue, mean = 0f;
            foreach (float f in _fold) mean += f;
            mean /= Mathf.Max(1, _fold.Length);
            for (double o = SearchFrom; o <= SearchTo; o += Bin)
            {
                float rise = Fold(o + 0.002) - Fold(o - 0.004);
                if (rise > bestRise)
                {
                    bestRise = rise;
                    best = o;
                }
            }
            _auto = Math.Round(best * 1000.0) / 1000.0;
            float top = 0f;
            for (double o = _auto; o < _auto + 0.04; o += Bin) top = Mathf.Max(top, Fold(o));
            _confidence = mean > 1e-4f ? top / mean : 0f;
        }

        private float Env(double t)
        {
            int i = (int)Math.Floor((t - _t0) / Bin);
            return i >= 0 && i < _env.Length ? _env[i] : 0f;
        }

        private float Fold(double x)
        {
            int j = (int)Math.Floor((x - FoldFrom) / Bin);
            return j >= 0 && j < _fold.Length ? _fold[j] : 0f;
        }

        // ---- listening: the microphone (shifted by the offset) with a click on every tile ----

        private AudioSource _src;
        private AudioClip _clip;

        private void Listen()
        {
            try
            {
                const double length = 6.0;
                double from = _tiles[0] - 0.3;
                int n = (int)(length * _rate);
                var data = new float[n];
                float vol = Mathf.Clamp01(Main.Settings.ReplayMicVolume);
                for (int j = 0; j < n; j++)
                {
                    double ts = from + (double)j / _rate;
                    long k = Replay.SampleAt(_anchors, _rate, ts + _offset);
                    if (k >= 0 && k < _pcm.Length) data[j] = _pcm[k] / 32768f * vol;
                }
                foreach (double tile in _tiles)
                {
                    int start = (int)((tile - from) * _rate);
                    for (int j = 0; j < _rate / 25 && start + j < n; j++)
                    {
                        if (start + j < 0) continue;
                        float dt = (float)j / _rate;
                        data[start + j] += 0.3f * Mathf.Sin(2f * Mathf.PI * 1500f * dt) * Mathf.Exp(-dt * 70f);
                    }
                }
                StopListening();
                var create = typeof(AudioClip).GetMethod("Create", new[] { typeof(string), typeof(int), typeof(int), typeof(int), typeof(bool) });
                var setData = typeof(AudioClip).GetMethod("SetData", new[] { typeof(float[]), typeof(int) });
                _clip = (AudioClip)create.Invoke(null, new object[] { "NowMicSyncListen", n, 1, _rate, false });
                setData.Invoke(_clip, new object[] { data, 0 });
                if (!_src)
                {
                    _src = gameObject.AddComponent<AudioSource>();
                    _src.playOnAwake = false;
                    _src.spatialBlend = 0f;
                    _src.ignoreListenerPause = true;
                }
                _src.clip = _clip;
                _src.Play();
            }
            catch (Exception e)
            {
                Main.LogError("Mic sync preview failed", e);
            }
        }

        private void StopListening()
        {
            if (_src) _src.Stop();
            if (_clip) Destroy(_clip);
            _clip = null;
        }

        private void Close(bool save)
        {
            if (save)
            {
                Main.Settings.ReplayMicOffset = (float)_offset;
                Overlay.Instance?.ShowToast(Loc.T("마이크 싱크 저장 · ") + Ms(_offset));
            }
            Main.Settings.Save(Main.Mod);
            StopListening();
            Open = false;
            enabled = false;
            _pcm = null;
            _env = null;
            _fold = null;
        }

        // ---- window ----

        private GUIStyle _big, _caption;

        private static string Ms(double s) => (s >= 0 ? "+" : "") + Math.Round(s * 1000.0) + " ms";

        private void Update()
        {
            if (!Open && Time.unscaledTime >= _showAt)
            {
                Open = true;
                _openAt = Time.unscaledTime;
                ClientMenu.Dismiss();
            }
        }

        private void OnGUI()
        {
            if (!Open || _fold == null) return;
            Ui.Init();
            if (_big == null || _big.font != Ui.Body.font)
            {
                _big = new GUIStyle(Ui.PageTitle) { fontSize = 30, alignment = TextAnchor.MiddleLeft, margin = new RectOffset() };
                _caption = new GUIStyle(Ui.Sub) { fontSize = 12, wordWrap = false, margin = new RectOffset() };
            }
            GUI.depth = -2600;
            float s = Brand.UiScale, sw = Screen.width / s, sh = Screen.height / s;
            Matrix4x4 oldM = GUI.matrix;
            Color oldC = GUI.color;
            float t = Time.unscaledTime - _openAt, a = Brand.OutCubic(t / 0.22f);
            float pop = Mathf.Lerp(0.97f, 1f, Brand.OutCubic(t / 0.3f));
            var c0 = new Vector3(sw / 2f, sh / 2f, 0f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f)) * Matrix4x4.Translate(c0) * Matrix4x4.Scale(new Vector3(pop, pop, 1f)) * Matrix4x4.Translate(-c0);
            GUI.color = new Color(1f, 1f, 1f, a);
            Brand.Fill(new Rect(0f, 0f, sw, sh), new Color(0f, 0f, 0f, 0.5f));

            float w = Mathf.Min(820f, sw - 40f), h = Mathf.Min(640f, sh - 40f);
            var win = new Rect((sw - w) / 2f, (sh - h) / 2f + 12f * (1f - Brand.Spring(t, 1.8f, 9f)), w, h);
            GUI.Box(win, GUIContent.none, Ui.Window);
            Brand.Fill(new Rect(win.x + 8f, win.y + 8f, win.width - 16f, win.height - 16f), new Color(0.055f, 0.055f, 0.075f, 1f));

            // header
            Brand.DrawIcon(new Rect(win.x + 18f, win.y + 12f, 34f, 34f), Time.unscaledTime);
            GUI.Label(new Rect(win.x + 62f, win.y + 10f, 400f, 26f), Loc.T("마이크 싱크 맞추기"), Ui.Title);
            GUI.Label(new Rect(win.x + 62f, win.y + 34f, w - 140f, 18f), Loc.T("파형이 솟는 곳이 흰 줄(타일 소리)에 오면 맞아요"), _caption);
            if (GUI.Button(new Rect(win.xMax - 48f, win.y + 13f, 32f, 32f), "✕", Ui.Ghost)) _ask = 1;
            Brand.Fill(new Rect(win.x + 1f, win.y + 58f, win.width - 2f, 1f), new Color(1f, 1f, 1f, 0.09f));

            float x0 = win.x + 24f, cw = w - 48f, y = win.y + 72f;

            // 1) every tile laid on top of each other
            GUI.Label(new Rect(x0, y, cw, 18f), Loc.T("모든 타일을 겹쳐 본 소리 (평균)"), Ui.Caption);
            y += 20f;
            var g1 = new Rect(x0, y, cw, 150f);
            DrawFold(g1);
            y += 158f;

            // 2) the recording itself
            GUI.Label(new Rect(x0, y, cw, 18f), Loc.T("녹음 파형 · 흰 줄 = 타일"), Ui.Caption);
            y += 20f;
            var g2 = new Rect(x0, y, cw, 92f);
            double span = 4.0, total = _env.Length * Bin;
            DrawTimeline(g2, span);
            y += 98f;
            float maxScroll = (float)Math.Max(0.0, total - span);
            _scrollT = GUI.HorizontalSlider(new Rect(x0, y, cw, 14f), _scrollT, 0f, maxScroll);
            y += 22f;

            // offset
            GUI.Label(new Rect(x0, y, 200f, 40f), Ms(_offset), _big);
            string dir = Math.Abs(_offset) < 0.0005 ? Loc.T("마이크를 옮기지 않아요")
                : _offset > 0 ? Loc.T("마이크가 늦게 들려요 → 리플레이에서 그만큼 앞으로 당겨요")
                : Loc.T("마이크가 빨리 들려요 → 리플레이에서 그만큼 뒤로 밀어요");
            GUI.Label(new Rect(x0 + 150f, y + 2f, cw - 150f, 18f), dir, Ui.Body);
            string auto = Loc.T("자동으로 찾은 값 ") + Ms(_auto) + (_confidence < 2f ? Loc.T(" · 소리가 약해서 정확하지 않을 수 있어요") : "");
            GUI.Label(new Rect(x0 + 150f, y + 22f, cw - 150f, 18f), auto, _confidence < 2f ? Ui.Sub : _caption);
            y += 48f;
            float bw = (cw - 5f * 8f) / 6f;
            string[] steps = { "◀ -10", "-1", "+1", "+10 ▶" };
            double[] by = { -0.010, -0.001, 0.001, 0.010 };
            for (int i = 0; i < 4; i++)
            {
                if (GUI.Button(new Rect(x0 + i * (bw + 8f), y, bw, 32f), steps[i] + " ms", Ui.Ghost))
                    _offset = Math.Round((_offset + by[i]) * 1000.0) / 1000.0;
            }
            if (GUI.Button(new Rect(x0 + 4 * (bw + 8f), y, bw, 32f), Loc.T("자동 맞추기"), Ui.Secondary)) _offset = _auto;
            if (GUI.Button(new Rect(x0 + 5 * (bw + 8f), y, bw, 32f), Loc.T("0으로"), Ui.Ghost)) _offset = 0;
            y += 44f;

            // volume
            Settings st = Main.Settings;
            float hw = (cw - 16f) / 2f;
            GUI.Label(new Rect(x0, y, hw, 18f), Loc.T("녹음 크기 (마이크 감도) · ") + st.ReplayMicGain.ToString("0.00") + "x" + Loc.T(" · 최고 ") + Mathf.RoundToInt(_peakDb) + " dB", Ui.Body);
            GUI.Label(new Rect(x0 + hw + 16f, y, hw, 18f), Loc.T("리플레이 마이크 소리 크기 · ") + Mathf.RoundToInt(st.ReplayMicVolume * 100f) + "%", Ui.Body);
            y += 22f;
            float gain = GUI.HorizontalSlider(new Rect(x0, y, hw, 14f), st.ReplayMicGain, 0.25f, 4f);
            float vol = GUI.HorizontalSlider(new Rect(x0 + hw + 16f, y, hw, 14f), st.ReplayMicVolume, 0f, 1f);
            st.ReplayMicGain = Mathf.Round(gain * 20f) / 20f;
            st.ReplayMicVolume = Mathf.Round(vol * 100f) / 100f;
            y += 16f;
            GUI.Label(new Rect(x0, y, cw, 18f), Loc.T("녹음 크기는 다음 녹음부터 적용돼요. 최고가 -3 dB를 넘으면 소리가 깨질 수 있어요."), _caption);

            // actions
            float ay = win.yMax - 50f, abw = 150f;
            if (GUI.Button(new Rect(x0, ay, abw, 36f), Loc.T("▶  들어보기"), Ui.Ghost)) Listen();
            if (GUI.Button(new Rect(x0 + abw + 8f, ay, abw, 36f), Loc.T("다시 하기"), Ui.Ghost)) _ask = 3;
            if (GUI.Button(new Rect(win.xMax - 24f - 180f, ay, 180f, 36f), Loc.T("저장하고 닫기"), Ui.Primary)) _ask = 2;

            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                _ask = 1;
                e.Use();
            }
            GUI.color = oldC;
            GUI.matrix = oldM;
            // closing waits until the window is drawn (the graphs need the data until then)
            int ask = _ask;
            _ask = 0;
            if (ask == 0) return;
            Close(ask == 2);
            if (ask == 3) Begin();
        }

        private int _ask; // 1 close, 2 save and close, 3 close and play again

        private static readonly Color GraphBg = new Color(0f, 0f, 0f, 0.35f);

        private void DrawFold(Rect r)
        {
            if (Event.current.type != EventType.Repaint) return;
            Brand.Fill(r, GraphBg);
            double range = FoldTo - FoldFrom;
            // grid every 100 ms, the tile at 0
            for (double g = Math.Ceiling(FoldFrom * 10) / 10; g <= FoldTo; g += 0.1)
                Brand.Fill(new Rect(r.x + (float)((g - FoldFrom) / range) * r.width, r.y, 1f, r.height), new Color(1f, 1f, 1f, 0.06f));
            float top = 1e-4f;
            foreach (float f in _fold) top = Mathf.Max(top, f);
            Color acc = Ui.Accent;
            int cols = Mathf.Max(1, (int)r.width);
            for (int c = 0; c < cols; c++)
            {
                double x = FoldFrom + range * c / cols;
                float v = Mathf.Clamp01(Fold(x + _offset) / top);
                float hh = v * (r.height - 8f);
                Brand.Fill(new Rect(r.x + c, r.yMax - 4f - hh, 1f, hh), new Color(acc.r, acc.g, acc.b, 0.85f));
            }
            float zx = r.x + (float)(-FoldFrom / range) * r.width;
            Brand.Fill(new Rect(zx - 1f, r.y, 2f, r.height), Color.white);
            GUI.Label(new Rect(zx + 6f, r.y + 4f, 120f, 16f), Loc.T("타일 소리"), _caption);
            GUI.Label(new Rect(r.x + 6f, r.yMax - 18f, 80f, 16f), Math.Round(FoldFrom * 1000) + " ms", _caption);
            GUI.Label(new Rect(r.xMax - 70f, r.yMax - 18f, 70f, 16f), "+" + Math.Round(FoldTo * 1000) + " ms", _caption);
        }

        private void DrawTimeline(Rect r, double span)
        {
            if (Event.current.type != EventType.Repaint) return;
            Brand.Fill(r, GraphBg);
            double from = _t0 + _scrollT;
            Color acc = Ui.Accent;
            int cols = Mathf.Max(1, (int)r.width);
            double per = span / cols;
            float mid = r.y + r.height / 2f;
            for (int c = 0; c < cols; c++)
            {
                double ts = from + c * per;
                float v = 0f;
                for (double k = 0; k < per; k += Bin) v = Mathf.Max(v, Env(ts + k + _offset));
                float hh = v * (r.height / 2f - 3f);
                Brand.Fill(new Rect(r.x + c, mid - hh, 1f, hh * 2f), new Color(acc.r, acc.g, acc.b, 0.8f));
            }
            foreach (double tile in _tiles)
            {
                if (tile < from || tile > from + span) continue;
                float x = r.x + (float)((tile - from) / span) * r.width;
                Brand.Fill(new Rect(x, r.y, 1f, r.height), new Color(1f, 1f, 1f, 0.75f));
            }
        }
    }
}
