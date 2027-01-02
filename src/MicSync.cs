using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace NowOverlayer
{
    // Microphone sync check. A short straight-line level (MicSync.adofai, written here: 120 BPM, kick hitsound) is
    // opened in the level editor and played there while two things are recorded: the game's own sound output (the tile
    // sounds, taken at the AudioListener) and the microphone. When the test ends a window shows both waveforms over the
    // whole map, one above the other; the microphone track is dragged with the mouse (or nudged / auto-aligned) until
    // its sounds sit under the game's. Saved as Settings.ReplayMicOffset: replays then play the microphone that much
    // earlier (or later). The same window sets the recording gain and the playback volume.
    public class MicSync : MonoBehaviour
    {
        private const int Tiles = 24;
        private const float Bpm = 120f;
        private const double Bin = 0.001;                 // waveform resolution: 1 ms
        private const double SearchFrom = -0.15, SearchTo = 0.34; // auto: tiles are 0.5 s apart, stay inside one beat

        private static MicSync _self;
        private static bool _pending;   // the sync level was opened from the menu
        public static bool InSyncLevel { get; private set; }
        public static Replay.MicSink Sink { get; private set; }

        public static bool Open { get; private set; }

        private void Awake()
        {
            _self = this;
            enabled = false;
        }

        public static string LevelPath => Path.Combine(Path.Combine(Main.Mod.Path, "MicSync"), "MicSync.adofai");

        // ---- the level: written, then opened in the level editor ----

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
                ClientMenu.Dismiss();
                EditorScene.Leave(); // the menu froze the level; the editor loads over it
                Time.timeScale = 1f;
                _pending = true;
                if (_self) _self.StartCoroutine(OpenInEditor());
            }
            catch (Exception e)
            {
                _pending = false;
                Main.LogError("Mic sync level failed", e);
                Overlay.Instance?.ShowToast(Loc.T("싱크 맵을 열지 못했어요"));
            }
        }

        private static System.Collections.IEnumerator OpenInEditor()
        {
            if (!scnEditor.instance || ADOBase.isScnGame)
            {
                try
                {
                    ADOBase.loader.LoadScene("scnEditor"); // what ADOBase.GoToLevelEditor does
                }
                catch (Exception e)
                {
                    _pending = false;
                    Main.LogError("Open level editor failed", e);
                    Overlay.Instance?.ShowToast(Loc.T("싱크 맵을 열지 못했어요"));
                    yield break;
                }
                // wait for the editor scene to be up
                float until = Time.unscaledTime + 20f;
                yield return null;
                while ((!scnEditor.instance || ADOBase.isScnGame) && Time.unscaledTime < until) yield return null;
                for (int i = 0; i < 30; i++) yield return null;
            }
            scnEditor ed = scnEditor.instance;
            if (!ed)
            {
                _pending = false;
                Overlay.Instance?.ShowToast(Loc.T("싱크 맵을 열지 못했어요"));
                yield break;
            }
            try
            {
                ed.OpenLevel(LevelPath);
                Overlay.Instance?.ShowToast(Loc.T("마이크 싱크 · 에디터에서 재생(Space)하고 박자에 맞춰 끝까지 쳐 주세요"));
            }
            catch (Exception e)
            {
                _pending = false;
                Main.LogError("Open sync level failed", e);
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
                // in the level editor the level is the editor's own scnGame (scnGame.instance is not set there)
                string p = scnEditor.instance && scnEditor.instance.customLevel ? scnEditor.instance.customLevel.levelPath : ADOBase.levelPath;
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
            StopGameCapture();
            Sink = null;
            if (_pending) Main.Log("Mic sync attempt: " + (InSyncLevel ? "sync level" : "another level"));
            if (!InSyncLevel)
            {
                RestoreListener();
                if (!ADOBase.isLevelEditor) _pending = false;
                return;
            }
            Sink = new Replay.MicSink();
            StartGameCapture();
            if (_self) _self.enabled = true;
        }

        public static void OnEnd(bool cleared)
        {
            Replay.MicSink sink = Sink;
            Sink = null;
            GameTap tap = StopGameCapture();
            if (!InSyncLevel || sink == null)
            {
                RestoreListener();
                return;
            }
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
            if (tiles.Count < 6 || sink.Samples < sink.Rate || sink.Anchors.Count < 2 || tap == null || tap.Count < tap.Rate)
            {
                RestoreListener();
                Main.Log("Mic sync skipped: tiles " + tiles.Count + ", mic " + sink.Samples + "/" + sink.Rate + ", game " + (tap != null ? tap.Count + "/" + tap.Rate : "none"));
                Overlay.Instance?.ShowToast(Loc.T("타일을 조금 더 쳐야 비교할 수 있어요 · 다시 해 주세요"));
                return;
            }
            try
            {
                if (_self) _self.Show(sink, tap, tiles, 1.0f);
            }
            finally
            {
                RestoreListener();
            }
        }

        public static void OnLeave()
        {
            Sink = null;
            StopGameCapture();
            RestoreListener();
        }

        // ---- the game's sound: taken where it leaves Unity (the AudioListener) ----

        private static GameTap _tap;
        private static readonly List<Vector2d> SongDsp = new List<Vector2d>(); // (dsp time, song time) each frame

        public struct Vector2d
        {
            public double X, Y;
        }

        // The game's listener shares its object with sound sources (SfxHandler), where a filter would hear only the
        // first source. So the listener moves to an object of ours for the test: same position, the whole mix.
        private static AudioListener _gameListener;
        private static GameObject _ourListener;

        private static void StartGameCapture()
        {
            SongDsp.Clear();
            RestoreListener();
            AudioListener l = null;
            foreach (AudioListener x in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
            {
                if (x.isActiveAndEnabled)
                {
                    l = x;
                    break;
                }
            }
            if (!l) return;
            try
            {
                var go = new GameObject("NowMicSyncListener");
                go.transform.SetPositionAndRotation(l.transform.position, l.transform.rotation);
                go.transform.SetParent(l.transform, true);
                l.enabled = false;
                _gameListener = l;
                go.AddComponent<AudioListener>();
                _tap = go.AddComponent<GameTap>();
                _ourListener = go;
                _tap.Begin();
            }
            catch (Exception e)
            {
                Main.LogError("Game sound capture failed", e);
                RestoreListener();
            }
        }

        private static void RestoreListener()
        {
            if (_ourListener) Destroy(_ourListener);
            _ourListener = null;
            if (_gameListener) _gameListener.enabled = true;
            _gameListener = null;
        }

        private static GameTap StopGameCapture()
        {
            GameTap t = _tap;
            _tap = null;
            if (t) t.Capturing = false;
            return t; // the listener goes back with RestoreListener, once the samples are copied
        }

        private void Update()
        {
            if (_tap && _tap.Capturing && scrConductor.instance)
                SongDsp.Add(new Vector2d { X = AudioSettings.dspTime, Y = scrConductor.instance.songposition_minusi });
            if (_fold == null && !_tap) enabled = Open;
            if (!Open && _env != null && Time.unscaledTime >= _showAt)
            {
                Open = true;
                _openAt = Time.unscaledTime;
                ClientMenu.Dismiss();
            }
        }

        // Records the mixed output (mono) with the DSP time of each buffer.
        public class GameTap : MonoBehaviour
        {
            public volatile bool Capturing;
            public int Rate;
            private readonly object _lock = new object();
            private float[] _buf = new float[48000 * 60];
            private int _count;
            private readonly List<Vector2d> _blocks = new List<Vector2d>(); // (dsp time, first sample)

            public int Count
            {
                get { lock (_lock) return _count; }
            }

            public void Begin()
            {
                Rate = AudioSettings.outputSampleRate;
                lock (_lock)
                {
                    _count = 0;
                    _blocks.Clear();
                    if (_buf.Length < Rate * 60) _buf = new float[Rate * 60];
                }
                Capturing = true;
            }

            private void OnAudioFilterRead(float[] data, int channels)
            {
                if (!Capturing || channels <= 0) return;
                double dsp = AudioSettings.dspTime;
                lock (_lock)
                {
                    int n = data.Length / channels;
                    if (_count + n > _buf.Length) return; // a minute is plenty
                    _blocks.Add(new Vector2d { X = dsp, Y = _count });
                    for (int i = 0; i < n; i++)
                    {
                        float s = 0f;
                        for (int c = 0; c < channels; c++) s += data[i * channels + c];
                        _buf[_count + i] = s / channels;
                    }
                    _count += n;
                }
            }

            public float[] Samples(out List<Vector2d> blocks)
            {
                lock (_lock)
                {
                    var r = new float[_count];
                    Array.Copy(_buf, r, _count);
                    blocks = new List<Vector2d>(_blocks);
                    return r;
                }
            }
        }

        // least squares line y = a + b x
        private static void Fit(List<Vector2d> pts, out double a, out double b)
        {
            double n = pts.Count, sx = 0, sy = 0, sxx = 0, sxy = 0;
            double x0 = pts[0].X, y0 = pts[0].Y;
            foreach (Vector2d p in pts)
            {
                double x = p.X - x0, y = p.Y - y0;
                sx += x;
                sy += y;
                sxx += x * x;
                sxy += x * y;
            }
            double d = n * sxx - sx * sx;
            b = Math.Abs(d) < 1e-12 ? 1.0 : (n * sxy - sx * sy) / d;
            a = y0 + (sy - b * sx) / n - b * x0;
        }

        // ---- analysis ----

        private short[] _pcm;
        private int _rate;
        private List<Replay.MicAnchor> _anchors;
        private float[] _game;            // game output samples
        private int _gameRate;
        private double _gA, _gB;          // game sample = _gA + _gB * song time
        private List<double> _tiles;
        private float[] _env, _genv;      // 1 ms peaks from _t0: microphone (unshifted), game; each normalized
        private double _t0, _t1;
        private float[] _fold;            // marks the analysis as present
        private double _offset, _auto;
        private float _confidence, _peakDb;
        private float _openAt, _showAt;
        private double _viewFrom, _viewSpan;

        private void Show(Replay.MicSink sink, GameTap tap, List<double> tiles, float delay)
        {
            _pcm = sink.ToShorts();
            _rate = sink.Rate;
            _anchors = sink.Anchors;
            _tiles = tiles;
            _game = tap.Samples(out List<Vector2d> blocks);
            _gameRate = tap.Rate;
            try
            {
                // song -> dsp (each frame), dsp -> captured sample (each audio buffer)
                Fit(SongDsp, out double sa, out double sb);       // song = sa + sb dsp
                Fit(blocks, out double ga, out double gb);        // sample = ga + gb dsp
                _gB = gb / sb;
                _gA = ga - gb * sa / sb;
            }
            catch (Exception e)
            {
                Main.LogError("Mic sync timing failed", e);
                return;
            }
            SaveLast();
            Present(delay);
        }

        private void Present(float delay)
        {
            Analyse();
            _offset = Main.Settings.ReplayMicOffset;
            _viewFrom = _t0;
            _viewSpan = _t1 - _t0;
            _showAt = Time.unscaledTime + delay;
            enabled = true;
        }

        // ---- the last recording, kept so the sync can be changed again without playing the level again ----

        private static string LastPath => Path.Combine(Path.Combine(Main.Mod.Path, "MicSync"), "last.bin");
        private const int LastMagic = 0x3153594D; // "MYS1"

        public static bool HasLast => File.Exists(LastPath);

        private void SaveLast()
        {
            try
            {
                using (var w = new BinaryWriter(new FileStream(LastPath, FileMode.Create, FileAccess.Write)))
                {
                    w.Write(LastMagic);
                    w.Write(_rate);
                    w.Write(_gameRate);
                    w.Write(_gA);
                    w.Write(_gB);
                    w.Write(_tiles.Count);
                    foreach (double t in _tiles) w.Write(t);
                    w.Write(_anchors.Count);
                    foreach (Replay.MicAnchor a in _anchors)
                    {
                        w.Write(a.Song);
                        w.Write(a.Sample);
                    }
                    var pcm = new byte[_pcm.Length * 2];
                    Buffer.BlockCopy(_pcm, 0, pcm, 0, pcm.Length);
                    w.Write(pcm.Length);
                    w.Write(pcm);
                    var game = new byte[_game.Length * 4];
                    Buffer.BlockCopy(_game, 0, game, 0, game.Length);
                    w.Write(game.Length);
                    w.Write(game);
                }
            }
            catch (Exception e)
            {
                Main.LogError("Keeping the mic sync recording failed", e);
            }
        }

        // The sync window again, with the last recording.
        public static void OpenLast()
        {
            if (!_self || Open) return;
            try
            {
                using (var r = new BinaryReader(new FileStream(LastPath, FileMode.Open, FileAccess.Read)))
                {
                    if (r.ReadInt32() != LastMagic) throw new InvalidDataException("mic sync recording");
                    _self._rate = r.ReadInt32();
                    _self._gameRate = r.ReadInt32();
                    _self._gA = r.ReadDouble();
                    _self._gB = r.ReadDouble();
                    var tiles = new List<double>();
                    for (int n = r.ReadInt32(); n > 0; n--) tiles.Add(r.ReadDouble());
                    var anchors = new List<Replay.MicAnchor>();
                    for (int n = r.ReadInt32(); n > 0; n--) anchors.Add(new Replay.MicAnchor { Song = r.ReadDouble(), Sample = r.ReadInt32() });
                    byte[] pcm = r.ReadBytes(r.ReadInt32()), game = r.ReadBytes(r.ReadInt32());
                    _self._tiles = tiles;
                    _self._anchors = anchors;
                    _self._pcm = new short[pcm.Length / 2];
                    Buffer.BlockCopy(pcm, 0, _self._pcm, 0, pcm.Length);
                    _self._game = new float[game.Length / 4];
                    Buffer.BlockCopy(game, 0, _self._game, 0, game.Length);
                }
                _self.Present(0f);
            }
            catch (Exception e)
            {
                Main.LogError("Opening the last mic sync recording failed", e);
                Overlay.Instance?.ShowToast(Loc.T("지난 녹음을 열지 못했어요 · 싱크 맵을 다시 한 판 해 주세요"));
            }
        }

        private long GameSampleAt(double t) => (long)Math.Floor(_gA + _gB * t);

        private void Analyse()
        {
            _t0 = _tiles[0] - 0.8;
            _t1 = _tiles[_tiles.Count - 1] + 0.8;
            int n = (int)((_t1 - _t0) / Bin);
            _env = new float[n];
            _genv = new float[n];
            float max = 1e-6f, gmax = 1e-6f;
            int peak = 0;
            for (int i = 0; i < n; i++)
            {
                double t = _t0 + i * Bin;
                long a = Math.Max(0, Replay.SampleAt(_anchors, _rate, t));
                long b = Math.Min(_pcm.Length, Math.Max(a + 1, Replay.SampleAt(_anchors, _rate, t + Bin)));
                int m = 0;
                for (long k = a; k < b; k++)
                {
                    int v = Math.Abs((int)_pcm[k]);
                    if (v > m) m = v;
                }
                _env[i] = m;
                if (m > max) max = m;
                if (m > peak) peak = m;

                long ga = Math.Max(0, GameSampleAt(t)), gb = Math.Min(_game.Length, Math.Max(ga + 1, GameSampleAt(t + Bin)));
                float gm = 0f;
                for (long k = ga; k < gb; k++) gm = Mathf.Max(gm, Mathf.Abs(_game[k]));
                _genv[i] = gm;
                if (gm > gmax) gmax = gm;
            }
            for (int i = 0; i < n; i++)
            {
                _env[i] /= max;
                _genv[i] /= gmax;
            }
            _peakDb = peak > 0 ? 20f * Mathf.Log10(peak / 32768f) : -96f;

            // auto: the lag where the microphone's rises line up best with the game's
            var dg = Rise(_genv);
            var dm = Rise(_env);
            double best = 0;
            float bestC = float.MinValue, sum = 0f;
            int count = 0;
            for (int lag = (int)(SearchFrom / Bin); lag <= (int)(SearchTo / Bin); lag++)
            {
                float c = 0f;
                for (int i = 0; i < n; i++)
                {
                    int j = i + lag;
                    if (j >= 0 && j < n) c += dg[i] * dm[j];
                }
                sum += c;
                count++;
                if (c > bestC)
                {
                    bestC = c;
                    best = lag * Bin;
                }
            }
            _auto = Math.Round(best * 1000.0) / 1000.0;
            float mean = count > 0 ? sum / count : 0f;
            _confidence = mean > 1e-6f ? bestC / mean : 0f;
            _fold = new float[1];
        }

        // onsets: how much the level climbs over 3 ms
        private static float[] Rise(float[] env)
        {
            var r = new float[env.Length];
            for (int i = 3; i < env.Length; i++) r[i] = Mathf.Max(0f, env[i] - env[i - 3]);
            return r;
        }

        private float Env(float[] e, double t)
        {
            int i = (int)Math.Floor((t - _t0) / Bin);
            return i >= 0 && i < e.Length ? e[i] : 0f;
        }

        // ---- listening: the game's sound with the (shifted) microphone over it ----

        private AudioSource _src;
        private AudioClip _clip;

        private void Listen()
        {
            try
            {
                double from = _viewFrom, length = Math.Min(8.0, Math.Max(2.0, _viewSpan));
                int rate = _gameRate, n = (int)(length * rate);
                var data = new float[n];
                float vol = Mathf.Clamp01(Main.Settings.ReplayMicVolume) * Replay.MicBoost;
                for (int j = 0; j < n; j++)
                {
                    double ts = from + (double)j / rate;
                    long g = GameSampleAt(ts);
                    float v = g >= 0 && g < _game.Length ? _game[g] * 0.8f : 0f;
                    long k = Replay.SampleAt(_anchors, _rate, ts + _offset);
                    if (k >= 0 && k < _pcm.Length) v += _pcm[k] / 32768f * vol;
                    data[j] = Mathf.Clamp(v, -1f, 1f);
                }
                StopListening();
                var create = typeof(AudioClip).GetMethod("Create", new[] { typeof(string), typeof(int), typeof(int), typeof(int), typeof(bool) });
                var setData = typeof(AudioClip).GetMethod("SetData", new[] { typeof(float[]), typeof(int) });
                _clip = (AudioClip)create.Invoke(null, new object[] { "NowMicSyncListen", n, 1, rate, false });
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
            _pcm = null;
            _env = null;
            _genv = null;
            _game = null;
            _fold = null;
            _drag = 0;
        }

        // ---- window ----

        private GUIStyle _big, _caption;
        private int _ask;   // 1 close, 2 save and close, 3 close and play again
        private int _drag;  // 1 moving the microphone, 2 panning
        private float _dragX;
        private double _dragOffset, _dragFrom;

        private static string Ms(double s) => (s >= 0 ? "+" : "") + Math.Round(s * 1000.0) + " ms";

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

            float w = Mathf.Min(900f, sw - 40f), h = Mathf.Min(600f, sh - 40f);
            var win = new Rect((sw - w) / 2f, (sh - h) / 2f + 12f * (1f - Brand.Spring(t, 1.8f, 9f)), w, h);
            GUI.Box(win, GUIContent.none, Ui.Window);
            Brand.Fill(new Rect(win.x + 8f, win.y + 8f, win.width - 16f, win.height - 16f), new Color(0.055f, 0.055f, 0.075f, 1f));

            // header
            Brand.DrawIcon(new Rect(win.x + 18f, win.y + 12f, 34f, 34f), Time.unscaledTime);
            GUI.Label(new Rect(win.x + 62f, win.y + 10f, 400f, 26f), Loc.T("마이크 싱크 맞추기"), Ui.Title);
            GUI.Label(new Rect(win.x + 62f, win.y + 34f, w - 140f, 18f), Loc.T("아래 마이크 파형을 마우스로 끌어서 위 타일 소리에 맞춰요 · 휠 = 확대 / 축소"), _caption);
            if (GUI.Button(new Rect(win.xMax - 48f, win.y + 13f, 32f, 32f), "✕", Ui.Ghost)) _ask = 1;
            Brand.Fill(new Rect(win.x + 1f, win.y + 58f, win.width - 2f, 1f), new Color(1f, 1f, 1f, 0.09f));

            float x0 = win.x + 24f, cw = w - 48f, y = win.y + 72f;

            // the two tracks
            GUI.Label(new Rect(x0, y, cw, 18f), Loc.T("게임 타일 소리 (녹음)"), Ui.Caption);
            y += 20f;
            var gr = new Rect(x0, y, cw, 110f);
            y += 116f;
            GUI.Label(new Rect(x0, y, cw, 18f), Loc.T("마이크 녹음 · 끌어서 옮기기"), Ui.Caption);
            y += 20f;
            var mr = new Rect(x0, y, cw, 110f);
            y += 116f;
            HandleMouse(gr, mr);
            DrawTrack(gr, _genv, 0.0, new Color(1f, 1f, 1f, 0.8f), gr.Contains(Event.current.mousePosition) && _drag == 0);
            Color acc = Ui.Accent;
            DrawTrack(mr, _env, _offset, new Color(acc.r, acc.g, acc.b, 0.9f), true);
            DrawRuler(new Rect(x0, y - 4f, cw, 16f));
            y += 18f;

            // offset
            GUI.Label(new Rect(x0, y, 200f, 40f), Ms(_offset), _big);
            string dir = Math.Abs(_offset) < 0.0005 ? Loc.T("마이크를 옮기지 않아요")
                : _offset > 0 ? Loc.T("마이크가 늦게 들려요 → 리플레이에서 그만큼 앞으로 당겨요")
                : Loc.T("마이크가 빨리 들려요 → 리플레이에서 그만큼 뒤로 밀어요");
            GUI.Label(new Rect(x0 + 150f, y + 2f, cw - 150f, 18f), dir, Ui.Body);
            string auto = Loc.T("자동으로 찾은 값 ") + Ms(_auto) + (_confidence < 2f ? Loc.T(" · 소리가 약해서 정확하지 않을 수 있어요") : "");
            GUI.Label(new Rect(x0 + 150f, y + 22f, cw - 150f, 18f), auto, _confidence < 2f ? Ui.Sub : _caption);
            y += 48f;
            float bw = (cw - 6f * 8f) / 7f;
            string[] steps = { "◀ -10", "-1", "+1", "+10 ▶" };
            double[] by = { -0.010, -0.001, 0.001, 0.010 };
            for (int i = 0; i < 4; i++)
            {
                if (GUI.Button(new Rect(x0 + i * (bw + 8f), y, bw, 32f), steps[i] + " ms", Ui.Ghost))
                    _offset = Math.Round((_offset + by[i]) * 1000.0) / 1000.0;
            }
            if (GUI.Button(new Rect(x0 + 4 * (bw + 8f), y, bw, 32f), Loc.T("자동 맞추기"), Ui.Secondary)) _offset = _auto;
            if (GUI.Button(new Rect(x0 + 5 * (bw + 8f), y, bw, 32f), Loc.T("0으로"), Ui.Ghost)) _offset = 0;
            if (GUI.Button(new Rect(x0 + 6 * (bw + 8f), y, bw, 32f), Loc.T("전체 보기"), Ui.Ghost))
            {
                _viewFrom = _t0;
                _viewSpan = _t1 - _t0;
            }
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

        private double TimeAt(Rect r, float x) => _viewFrom + (x - r.x) / r.width * _viewSpan;

        private void HandleMouse(Rect gr, Rect mr)
        {
            Event e = Event.current;
            var both = Rect.MinMaxRect(gr.x, gr.y, mr.xMax, mr.yMax);
            switch (e.type)
            {
                case EventType.MouseDown when e.button == 0 && (mr.Contains(e.mousePosition) || gr.Contains(e.mousePosition)):
                    _drag = mr.Contains(e.mousePosition) ? 1 : 2;
                    _dragX = e.mousePosition.x;
                    _dragOffset = _offset;
                    _dragFrom = _viewFrom;
                    e.Use();
                    break;
                case EventType.MouseDrag when _drag != 0:
                    double dt = (e.mousePosition.x - _dragX) / mr.width * _viewSpan;
                    if (_drag == 1)
                    {
                        // dragging the microphone right = it plays later; shift held = fine (1/5 speed)
                        if (e.shift) dt *= 0.2;
                        _offset = Math.Round((_dragOffset - dt) * 1000.0) / 1000.0;
                        _offset = Math.Max(-1.0, Math.Min(1.0, _offset));
                    }
                    else
                    {
                        _viewFrom = Clamp(_dragFrom - dt);
                    }
                    e.Use();
                    break;
                case EventType.MouseUp when _drag != 0:
                    _drag = 0;
                    e.Use();
                    break;
                case EventType.ScrollWheel when both.Contains(e.mousePosition):
                    double at = TimeAt(mr, e.mousePosition.x);
                    double total = _t1 - _t0;
                    double span = Math.Max(0.15, Math.Min(total, _viewSpan * (e.delta.y > 0 ? 1.25 : 0.8)));
                    _viewFrom = at - (at - _viewFrom) * span / _viewSpan;
                    _viewSpan = span;
                    _viewFrom = Clamp(_viewFrom);
                    e.Use();
                    break;
            }
        }

        private double Clamp(double from) => Math.Max(_t0, Math.Min(_t1 - _viewSpan, from));

        private static readonly Color GraphBg = new Color(0f, 0f, 0f, 0.35f);

        private void DrawTrack(Rect r, float[] env, double shift, Color col, bool hover)
        {
            if (Event.current.type != EventType.Repaint) return;
            Brand.Fill(r, GraphBg);
            if (hover) Brand.Fill(new Rect(r.x, r.y, r.width, 1f), new Color(col.r, col.g, col.b, 0.5f));
            int cols = Mathf.Max(1, (int)r.width);
            double per = _viewSpan / cols;
            float mid = r.y + r.height / 2f;
            for (int c = 0; c < cols; c++)
            {
                double ts = _viewFrom + c * per;
                float v = 0f;
                for (double k = 0; k < per; k += Bin) v = Mathf.Max(v, Env(env, ts + k + shift));
                if (per < Bin) v = Env(env, ts + shift);
                float hh = Mathf.Max(0.5f, v * (r.height / 2f - 4f));
                Brand.Fill(new Rect(r.x + c, mid - hh, 1f, hh * 2f), col);
            }
            // tile marks, faint: the same on both tracks
            foreach (double tile in _tiles)
            {
                if (tile < _viewFrom || tile > _viewFrom + _viewSpan) continue;
                float x = r.x + (float)((tile - _viewFrom) / _viewSpan) * r.width;
                Brand.Fill(new Rect(x, r.y, 1f, r.height), new Color(1f, 1f, 1f, 0.12f));
            }
            // mouse line across, to compare the two
            Vector2 m = Event.current.mousePosition;
            if (m.x >= r.x && m.x <= r.xMax) Brand.Fill(new Rect(m.x, r.y, 1f, r.height), new Color(1f, 1f, 1f, 0.35f));
        }

        private void DrawRuler(Rect r)
        {
            if (Event.current.type != EventType.Repaint) return;
            double step = _viewSpan > 6 ? 1.0 : _viewSpan > 2 ? 0.5 : _viewSpan > 0.8 ? 0.1 : _viewSpan > 0.3 ? 0.05 : 0.01;
            double first = Math.Ceiling(_viewFrom / step) * step;
            for (double g = first; g <= _viewFrom + _viewSpan; g += step)
            {
                float x = r.x + (float)((g - _viewFrom) / _viewSpan) * r.width;
                Brand.Fill(new Rect(x, r.y, 1f, 4f), new Color(1f, 1f, 1f, 0.3f));
                string label = step >= 0.1 ? g.ToString("0.0") + "s" : Math.Round(g * 1000) + "ms";
                GUI.Label(new Rect(x + 2f, r.y, 70f, 16f), label, _caption);
            }
        }
    }
}
