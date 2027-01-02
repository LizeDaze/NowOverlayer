using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Video;

namespace NowOverlayer
{
    // Makes a video file of a replay. The level is opened and the replay runs as usual, but on a clock of its own: each
    // drawn frame is one video frame, so the result never stutters and the whole thing goes as fast as the computer can
    // draw it (usually several times faster than playing). What is on the screen (game, this overlay, webcam, other
    // mods' HUDs) goes straight from the graphics card's picture to its video encoder (VideoWriter); the game's sound is
    // mixed by Unity in the same steps (AudioRenderer) with the recorded microphone on top.
    public class ReplayExport : MonoBehaviour
    {
        private enum Phase { Off, Loading, Starting, Recording, Closing }

        private static ReplayExport _self;
        private static Phase _phase;
        private static double _clock, _endAt = -1.0;
        private static string _error, _openFile;

        public static bool Active => _phase != Phase.Off;
        public static int StartTile => _phase == Phase.Loading && !ADOBase.isLevelEditor && Replay.ArmedInfo != null ? Replay.ArmedInfo.StartFloor : -1;
        public static bool PressStart => _phase == Phase.Starting && _settled >= 4;
        public static string LastFile { get; private set; }
        public static string LastText { get; private set; } = "";

        // Seconds on the video's clock (the real one until the video clock starts).
        public static double Clock => _offline ? _clock : Time.realtimeSinceStartupAsDouble;

        public static string OutputFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "ADOFAIOverlayer");

        private void Awake() => _self = this;

        // The video ends this many seconds from now (the first call counts).
        public static void EndIn(double seconds)
        {
            if (_phase == Phase.Recording && _endAt < 0) _endAt = _clock + seconds;
        }

        public static void Fail(string why)
        {
            if (Active && _error == null) _error = why;
        }

        public static void Cancel()
        {
            if (!Active) return;
            Fail(Loc.T("영상 만들기를 취소했어요"));
            if (_self) _self.StopAllCoroutines();
            End();
        }

        // ---- start ----

        // null = on its way, else why not
        public static string Begin(Replay.Info info)
        {
            if (Active || !_self) return Loc.T("이미 영상을 만들고 있어요");
            if (ADOBase.isLevelEditor) return Loc.T("레벨 에디터에서 나온 다음 눌러 주세요");
            if (!scrController.instance) return Loc.T("메뉴나 레벨 화면에서 눌러 주세요");
            string path = PathOf(info);
            bool official = path != null && path.StartsWith("official:");
            if (path == null || !official && !File.Exists(path))
                return Loc.T("레벨 파일 위치를 몰라요 · 그 레벨을 한 판 해서 리플레이를 새로 남기면 만들 수 있어요");
            try
            {
                Directory.CreateDirectory(OutputFolder);
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(OutputFolder)));
                if (drive.AvailableFreeSpace < 2L << 30) return Loc.T("영상을 저장할 드라이브에 빈 공간이 2GB도 없어요");
            }
            catch (Exception e)
            {
                Main.LogError("Video folder", e);
                return Loc.T("영상 폴더를 만들지 못했어요");
            }
            string err = Replay.Arm(info);
            if (err != null) return err;
            _error = null;
            _phase = Phase.Loading;
            _self.StartCoroutine(_self.Run(info, path));
            return null;
        }

        // Older replays do not know their level's path: another replay of the same level may.
        private static string PathOf(Replay.Info r)
        {
            if (Known(r.LevelPath)) return r.LevelPath;
            foreach (Replay.Info o in Replay.List())
            {
                if (o.HashKey == r.HashKey && !string.IsNullOrEmpty(r.HashKey) && Known(o.LevelPath)) return o.LevelPath;
            }
            string now = Replay.CurrentLevelPath();
            return Known(now) && Overlay.Instance && Overlay.Instance.HashKey == r.HashKey ? now : null;
        }

        private static bool Known(string p) => !string.IsNullOrEmpty(p) && (p.StartsWith("official:") || File.Exists(p));

        // ---- what is changed for the video and put back after it ----

        private class Before
        {
            public int W, H, Vsync, Target, Queued;
            public FullScreenMode Mode;
            public bool Background, NoFail, SpeedTrial, Practice;
            public Difficulty Difficulty;
            public float NextSpeed;
        }

        private static Before _before;
        private static bool _offline, _audioOn;
        private static int _fps, _w, _h;
        private static double _dspBase, _clockBase;
        private static int _settled;

        private static void Prepare(Replay.Info r)
        {
            Settings s = Main.Settings;
            _fps = s.ExportFps == 120 || s.ExportFps == 30 ? s.ExportFps : 60;
            _h = s.ExportHeight == 2160 || s.ExportHeight == 1440 || s.ExportHeight == 720 ? s.ExportHeight : 1080;
            _w = _h * 16 / 9;
            _before = new Before
            {
                W = Screen.width, H = Screen.height, Mode = Screen.fullScreenMode, Vsync = QualitySettings.vSyncCount,
                Target = Application.targetFrameRate, Queued = QualitySettings.maxQueuedFrames, Background = Application.runInBackground,
                NoFail = GCS.useNoFail, SpeedTrial = GCS.speedTrialMode, Practice = GCS.practiceMode, Difficulty = GCS.difficulty, NextSpeed = GCS.nextSpeedRun
            };
            Application.runInBackground = true;
            _big = _w > Display.main.systemWidth || _h > Display.main.systemHeight;
            Screen.SetResolution(_w, _h, _big ? FullScreenMode.Windowed : FullScreenMode.FullScreenWindow);
            GCS.practiceMode = false;
            GCS.useNoFail = r.NoFail;
            GCS.speedTrialMode = Mathf.Abs(r.Speed - 1f) > 0.001f;
            GCS.nextSpeedRun = r.Speed;
            if (Enum.TryParse(r.Difficulty, out Difficulty d)) GCS.difficulty = d;
        }

        // A picture larger than the monitor: full screen cannot be larger than it, a window without a frame can (it
        // reaches past the edges, and the game draws all of it).
        private static bool _big;

        [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, WindowFound found, IntPtr arg);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr w, System.Text.StringBuilder name, int max);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr w);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr w, int index, IntPtr value);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags);
        private delegate bool WindowFound(IntPtr w, IntPtr arg);

        private static void Grow()
        {
            IntPtr win = IntPtr.Zero;
            EnumThreadWindows(GetCurrentThreadId(), (w, a) =>
            {
                var name = new System.Text.StringBuilder(64);
                GetClassName(w, name, 64);
                if (name.ToString() != "UnityWndClass" || !IsWindowVisible(w)) return true;
                win = w;
                return false;
            }, IntPtr.Zero);
            if (win == IntPtr.Zero) return;
            SetWindowLongPtr(win, -16, new IntPtr(unchecked((int)0x94000000))); // popup, visible, clip siblings
            SetWindowPos(win, IntPtr.Zero, 0, 0, _w, _h, 0x0020); // frame changed
        }

        private static void Restore()
        {
            StopOffline();
            Before b = _before;
            _before = null;
            if (b == null) return;
            QualitySettings.vSyncCount = b.Vsync;
            QualitySettings.maxQueuedFrames = b.Queued;
            Application.targetFrameRate = b.Target;
            Application.runInBackground = b.Background;
            Screen.SetResolution(b.W, b.H, b.Mode);
            GCS.useNoFail = b.NoFail;
            GCS.speedTrialMode = b.SpeedTrial;
            GCS.practiceMode = b.Practice;
            GCS.difficulty = b.Difficulty;
            GCS.nextSpeedRun = b.NextSpeed;
        }

        // ---- the video's clock ----

        private static void StartOffline()
        {
            _clock = _clockBase = Time.unscaledTimeAsDouble;
            ReplayClock.Set(_clock, 1f / _fps);
            ReplayClock.Install();
            Time.captureDeltaTime = 1f / _fps;
            QualitySettings.vSyncCount = 0;
            QualitySettings.maxQueuedFrames = 2;
            Application.targetFrameRate = -1;
            _dspBase = AudioSettings.dspTime;
            _tickBase = DateTime.Now.Ticks;
            _audioOn = AudioRenderer.Start();
            if (!_audioOn) Main.Log("Video: Unity's offline sound did not start, the video will only have the microphone");
            _offline = true;
            _settled = 0;
        }

        private static void StopOffline()
        {
            if (!_offline) return;
            _offline = false;
            ReplayClock.Remove();
            Time.captureDeltaTime = 0f;
            if (_audioOn) AudioRenderer.Stop();
            _audioOn = false;
        }

        private static void Advance()
        {
            _clock += 1.0 / _fps;
            ReplayClock.Set(_clock, 1f / _fps);
        }

        // scrConductor.Update, before it runs: the song position of this video frame.
        public static void Conductor(scrConductor c, ref double reported, ref double previous)
        {
            if (!_offline) return;
            reported = AudioSettings.dspTime;
            previous = Time.unscaledTimeAsDouble;
            c.dspTime = _dspBase + (_clock - _clockBase);
        }

        private static long _tickBase;

        // AsyncInputUtils.UpdateOffsetTime while the video clock runs: true = done here
        public static bool InputClock()
        {
            if (!_offline || !scrConductor.instance) return false;
            AsyncInputManager.currFrameTick = _tickBase + (long)((_clock - _clockBase) * 1e7);
            AsyncInputManager.offsetTick = AsyncInputManager.currFrameTick - (long)(scrConductor.instance.dspTime * 1e7);
            AsyncInputManager.offsetTickUpdated = true;
            return true;
        }

        // ---- the run ----

        private IEnumerator Run(Replay.Info r, string level)
        {
            LastText = Loc.T("영상 준비 중…");
            ClientMenu.Dismiss();
            EditorScene.Leave();
            EditorScene.CloseUmm();
            yield return null;
            try
            {
                Prepare(r);
            }
            catch (Exception e)
            {
                Main.LogError("Video: preparing failed", e);
                Fail(Loc.T("영상을 만들지 못했어요"));
            }
            if (_big && _error == null)
            {
                for (int i = 0; i < 4; i++) yield return null;
                // the game may still be busy with the new window: again until the size is right and stays
                for (int i = 0, good = 0; i < 40 && good < 5; i++)
                {
                    if (i > 0 && Screen.width == _w && Screen.height == _h) good++;
                    else
                    {
                        good = 0;
                        if (i % 5 == 0)
                        {
                            try
                            {
                                Grow();
                            }
                            catch (Exception e)
                            {
                                Main.LogError("Video: the large window failed, the picture will be scaled up", e);
                                break;
                            }
                        }
                    }
                    yield return null;
                }
            }
            if (_error == null) try
            {
                Time.timeScale = 1f;
                AudioListener.pause = false;
                OpenLevel(level, r);
            }
            catch (Exception e)
            {
                Main.LogError("Video: opening the level failed", e);
                Fail(Loc.T("레벨을 열지 못했어요"));
            }
            float until = Time.realtimeSinceStartup + 90f;
            while (_error == null && !Replay.Playing)
            {
                if (ADOBase.isScnGame || GCS.previousScene == GCS.sceneToLoad) GCS.checkpointNum = r.StartFloor;
                if (Time.realtimeSinceStartup > until) Fail(Loc.T("레벨이 시작되지 않아서 그만뒀어요"));
                if (EscPressed()) Fail(Loc.T("영상 만들기를 취소했어요"));
                yield return null;
            }
            if (_error == null)
            {
                // a few real frames: the new window size and the level's first pictures settle
                for (int i = 0; i < 10; i++) yield return null;
                try
                {
                    _phase = Phase.Starting;
                    StartOffline();
                    OpenWriter(r);
                }
                catch (Exception e)
                {
                    Main.LogError("Video: start failed", e);
                    Fail(Loc.T("영상 파일을 시작하지 못했어요 · ") + e.Message);
                }
            }
            var eof = new WaitForEndOfFrame();
            int waited = 0;
            while (_error == null)
            {
                yield return eof;
                bool done = false;
                try
                {
                    if (_phase == Phase.Starting)
                    {
                        scrController c = scrController.instance;
                        States st = c ? c.currentState : States.None;
                        if (st == States.Countdown || st == States.Checkpoint || st == States.PlayerControl) StartRecording();
                        else if (++waited > _fps * 60) Fail(Loc.T("레벨이 시작되지 않아서 그만뒀어요"));
                    }
                    done = Frame();
                    Advance();
                    // the sound may have run on a little while it changed over to the video's steps: the song's clock
                    // starts from where it really is (nothing is scheduled yet)
                    if (_phase == Phase.Starting && ++_settled == 3) _dspBase += AudioSettings.dspTime - _dspBase - (_clock - _clockBase);
                    if (EscPressed()) Fail(Loc.T("영상 만들기를 취소했어요"));
                    if (!Replay.Playing) Fail(Loc.T("리플레이가 어긋나서 그만뒀어요"));
                }
                catch (Exception e)
                {
                    Main.LogError("Video frame failed", e);
                    Fail(Loc.T("영상을 만들다가 오류가 났어요 · ") + e.Message);
                }
                if (done) break;
            }
            // the last pictures are still on their way through the render thread
            float patience = 20f;
            while (_error == null && Volatile.Read(ref _written) < _queued && _renderError == null && patience > 0f)
            {
                patience -= 0.01f;
                Thread.Sleep(10);
                yield return null;
            }
            if (_renderError != null && _error == null) Fail(Loc.T("영상을 만들다가 오류가 났어요 · ") + _renderError.Message);
            End();
        }

        private static void OpenLevel(string level, Replay.Info r)
        {
            scrController c = scrController.instance;
            if (level.StartsWith("official:"))
            {
                c.EnterLevel(level.Substring(9));
                GCS.speedTrialMode = Mathf.Abs(r.Speed - 1f) > 0.001f;
                GCS.nextSpeedRun = r.Speed;
            }
            else
            {
                GCS.internalLevelName = null;
                // loaded anew and whole (Patches.ExportSong), not as the stream the game may still hold
                try
                {
                    ADOBase.audioManager.FlushData();
                }
                catch (Exception e)
                {
                    Main.LogError("Video: dropping loaded songs failed", e);
                }
                c.LoadCustomLevel(level);
            }
            GCS.previousScene = GCS.sceneToLoad; // otherwise the new scene forgets the start tile
            GCS.checkpointNum = r.StartFloor;
        }

        // ---- picture ----

        private static VideoWriter _writer;
        private static RenderTexture _shot, _out;
        private static Material _paint;
        private static long _frames, _queued, _written;
        private static volatile Exception _renderError;
        private static IntPtr _outPtr;
        private static bool _gpu;
        private static System.Diagnostics.Stopwatch _watch;
        private static double _recordFrom;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void RenderEvent(int id);

        private static readonly RenderEvent OnRender = RenderThread; // kept: native code calls it
        private static readonly IntPtr OnRenderPtr = Marshal.GetFunctionPointerForDelegate(OnRender);

        private static void RenderThread(int id)
        {
            try
            {
                if (_renderError == null && _writer != null) _writer.WriteTexture(_outPtr, id);
            }
            catch (Exception e)
            {
                _renderError = e;
            }
            Interlocked.Increment(ref _written);
        }

        private static int Bitrate()
        {
            double b = 26e6 * Math.Pow(_w * _h / 2073600.0, 0.8) * Math.Pow(_fps / 60.0, 0.6);
            return (int)Math.Min(b, 150e6);
        }

        private static void OpenWriter(Replay.Info r)
        {
            string title = string.IsNullOrEmpty(r.Title) ? "replay" : r.Title;
            foreach (char ch in Path.GetInvalidFileNameChars()) title = title.Replace(ch, '_');
            if (title.Length > 80) title = title.Substring(0, 80);
            string stem = title.Trim() + " " + (r.Cleared ? (r.XAcc * 100f).ToString("0.00") : (r.Progress * 100f).ToString("0.0")) + "% " + _h + "p" + _fps;
            string file = Path.Combine(OutputFolder, stem + ".mp4");
            for (int n = 2; File.Exists(file); n++) file = Path.Combine(OutputFolder, stem + " (" + n + ").mp4");

            _shot = new RenderTexture(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            _shot.Create();
            _out = new RenderTexture(_w, _h, 0, RenderTextureFormat.BGRA32, RenderTextureReadWrite.Linear);
            _out.Create();
            _outPtr = _out.GetNativeTexturePtr();
            _paint = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            _paint.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            _paint.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            _paint.SetInt("_Cull", 0);
            _paint.SetInt("_ZWrite", 0);
            _paint.SetInt("_ZTest", 8);

            _rate = AudioSettings.outputSampleRate;
            _outRate = _rate == 44100 ? 44100 : 48000;
            _gpu = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11;
            bool hevc = _h >= 2160 && _fps > 60; // more than H.264 allows
            _openFile = file;
            if (_gpu)
            {
                IntPtr device = VideoWriter.DeviceOf(_outPtr);
                try
                {
                    _writer = new VideoWriter(file, _w, _h, _fps, Bitrate(), hevc, _outRate, device);
                }
                catch (Exception e)
                {
                    Main.LogError("Video: no encoder on the graphics card, using memory", e);
                    _gpu = false;
                }
                finally
                {
                    Marshal.Release(device);
                }
            }
            if (_writer == null)
            {
                try
                {
                    _writer = new VideoWriter(file, _w, _h, _fps, Bitrate(), hevc, _outRate, IntPtr.Zero);
                }
                catch (Exception)
                {
                    _writer = new VideoWriter(file, _w, _h, _fps, Bitrate(), false, _outRate, IntPtr.Zero, false); // Windows' own software encoder
                }
            }
            _frames = _queued = _written = 0;
            _renderError = null;
            _endAt = -1.0;
            Main.Log("Video: " + _w + "x" + _h + " " + _fps + " fps, screen " + Screen.width + "x" + Screen.height + ", " + (hevc ? "HEVC " : "H.264 ") +
                     Bitrate() / 1000000 + " Mbit/s, " + (_gpu ? "graphics card" : "memory") + ", sound " + _rate + " Hz, clock " + (ReplayClock.On ? "redirected" : "plain"));
        }


        private static void StartRecording()
        {
            _phase = Phase.Recording;
            _recordFrom = _clock;
            _watch = System.Diagnostics.Stopwatch.StartNew();
            // the pictures run scrConductor.calibration_i behind the sound (it makes up for the speakers' delay while
            // playing); a file has no such delay, so the sound waits that long
            int lag = (int)Math.Round(scrConductor.calibration_i * _rate);
            _pending.Clear();
            _skip = Math.Max(0, -lag) * 2;
            for (int i = 0; i < Math.Max(0, lag) * 2; i++) _pending.Enqueue(0f);
            _resampleAt = 0.0;
            _last0 = _last1 = 0f;
            if (scrVfxPlus.instance && scrVfxPlus.instance.videoBG)
            {
                VideoPlayer v = scrVfxPlus.instance.videoBG;
                v.skipOnDrop = false;
                v.timeUpdateMode = VideoTimeUpdateMode.GameTime;
            }
        }

        private static float Dark()
        {
            if (!Main.Settings.ExportFade) return 0f;
            double a = 1.0 - (_clock - _recordFrom) / 0.8, b = _endAt < 0 ? 0.0 : 1.0 - (_endAt - _clock) / 1.0;
            return Mathf.Clamp01((float)Math.Max(a, b));
        }

        // One video frame (end of the frame, everything is drawn). True when it was the last one.
        private static bool Frame()
        {
            float dark = Dark();
            Sound(_phase == Phase.Recording, 1f - dark);
            if (_phase != Phase.Recording) return false;
            if (_renderError != null) throw _renderError;
            if (_endAt >= 0) HideQuestion();
            ScreenCapture.CaptureScreenshotIntoRenderTexture(_shot);
            RenderTexture was = RenderTexture.active;
            Graphics.Blit(_shot, _out); // the top row stays first, as the encoder wants it
            if (dark > 0f)
            {
                Graphics.SetRenderTarget(_out);
                Quad(new Color(0f, 0f, 0f, dark));
            }
            if (_gpu)
            {
                _queued++;
                GL.IssuePluginEvent(OnRenderPtr, (int)_frames);
            }
            else
            {
                AsyncGPUReadbackRequest q = AsyncGPUReadback.Request(_out, 0, TextureFormat.BGRA32);
                q.WaitForCompletion();
                if (q.hasError) throw new InvalidOperationException("readback");
                byte[] px = q.GetData<byte>().ToArray();
                GCHandle pin = GCHandle.Alloc(px, GCHandleType.Pinned);
                try
                {
                    _writer.WriteMemory(pin.AddrOfPinnedObject(), _frames);
                }
                finally
                {
                    pin.Free();
                }
            }
            RenderTexture.active = was;
            _frames++;
            Progress();
            return _endAt >= 0 && _clock >= _endAt;
        }

        // BetterCalibration asks after a death whether to change the input offset: not something for a video.
        private static Canvas _question;

        private static void HideQuestion()
        {
            if (_question) return;
            GameObject go = GameObject.Find("Calibration Popup Canvas");
            if (go && go.TryGetComponent(out _question)) _question.enabled = false;
        }

        private static void Quad(Color c)
        {
            GL.PushMatrix();
            GL.LoadOrtho();
            _paint.SetPass(0);
            GL.Begin(GL.QUADS);
            GL.Color(c);
            GL.Vertex3(0f, 0f, 0f);
            GL.Vertex3(0f, 1f, 0f);
            GL.Vertex3(1f, 1f, 0f);
            GL.Vertex3(1f, 0f, 0f);
            GL.End();
            GL.PopMatrix();
        }

        // ---- progress: drawn over the screen after the picture was taken, so it is not in the video ----

        private static Font _font;
        private static string _line1 = "", _line2 = "";
        private static double _textAt;

        private static void Progress()
        {
            double real = _watch.Elapsed.TotalSeconds;
            if (_line1.Length == 0 || real - _textAt > 0.25)
            {
                _textAt = real;
                double speed = _frames / (double)_fps / Math.Max(0.1, real);
                float p = Replay.Done;
                double left = p > 0.02f ? real / p - real : 0.0;
                LastText = Loc.T("영상 만드는 중 · ") + Mathf.RoundToInt(p * 100f) + "% · " + speed.ToString("0.0") + Loc.T("배속")
                           + (left > 1.0 ? Loc.T(" · 약 ") + Math.Ceiling(left) + Loc.T("초 남음") : "");
                _line1 = LastText;
                _line2 = Loc.T("Esc = 취소 · 키뷰어까지 담으려면 게임 창을 켜 둔 채로 두세요 (이 글자는 영상에 안 나와요)");
            }
            if (!_font) _font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Yu Gothic UI", "Segoe UI" }, 32);
            RenderTexture.active = null;
            GL.PushMatrix();
            // at the bottom of the part of the window that is on the monitor
            float vx = Mathf.Min(1f, Display.main.systemWidth / (float)Screen.width), vy = Mathf.Min(1f, Display.main.systemHeight / (float)Screen.height);
            GL.LoadPixelMatrix(0f, 1920f / vx, 1080f - 1080f / vy, 1080f);
            _paint.SetPass(0);
            GL.Begin(GL.QUADS);
            GL.Color(new Color(0f, 0f, 0f, 0.6f));
            GL.Vertex3(0f, 0f, 0f);
            GL.Vertex3(0f, 92f, 0f);
            GL.Vertex3(1920f, 92f, 0f);
            GL.Vertex3(1920f, 0f, 0f);
            GL.End();
            if (_font)
            {
                _font.RequestCharactersInTexture(_line1, 32);
                _font.RequestCharactersInTexture(_line2, 20);
                _font.material.SetPass(0);
                GL.Begin(GL.QUADS);
                GL.Color(Color.white);
                Line(_line1, 32, 48f);
                Line(_line2, 20, 16f);
                GL.End();
            }
            GL.PopMatrix();
        }

        private static void Line(string text, int size, float y)
        {
            float w = 0f;
            foreach (char ch in text) if (_font.GetCharacterInfo(ch, out CharacterInfo i, size)) w += i.advance;
            float x = 960f - w / 2f;
            foreach (char ch in text)
            {
                if (!_font.GetCharacterInfo(ch, out CharacterInfo i, size)) continue;
                GL.TexCoord(i.uvBottomLeft);
                GL.Vertex3(x + i.minX, y + i.minY, 0f);
                GL.TexCoord(i.uvTopLeft);
                GL.Vertex3(x + i.minX, y + i.maxY, 0f);
                GL.TexCoord(i.uvTopRight);
                GL.Vertex3(x + i.maxX, y + i.maxY, 0f);
                GL.TexCoord(i.uvBottomRight);
                GL.Vertex3(x + i.maxX, y + i.minY, 0f);
                x += i.advance;
            }
        }

        // ---- sound ----

        private static int _rate, _outRate, _skip;
        private static NativeArray<float> _mix;
        private static readonly Queue<float> _pending = new Queue<float>();
        private static float[] _stereo = new float[0];
        private static short[] _pcm = new short[0];
        private static double _resampleAt;
        private static float _last0, _last1;
        private static double _samplesDue;

        private static int ChannelCount()
        {
            switch (AudioSettings.speakerMode)
            {
                case AudioSpeakerMode.Mono: return 1;
                case AudioSpeakerMode.Quad: return 4;
                case AudioSpeakerMode.Surround: return 5;
                case AudioSpeakerMode.Mode5point1: return 6;
                case AudioSpeakerMode.Mode7point1: return 8;
                default: return 2;
            }
        }

        // The sound of one video frame. Before the recording starts it is rendered (the clock needs it) but not kept.
        private static void Sound(bool keep, float volume)
        {
            int n, ch = ChannelCount();
            if (_audioOn)
            {
                n = AudioRenderer.GetSampleCountForCaptureFrame();
                if (_mix.Length != n * ch)
                {
                    if (_mix.IsCreated) _mix.Dispose();
                    _mix = new NativeArray<float>(n * ch, Allocator.Persistent);
                }
                if (n > 0) AudioRenderer.Render(_mix);
            }
            else
            {
                _samplesDue += _rate / (double)_fps;
                n = (int)_samplesDue;
                _samplesDue -= n;
            }
            if (!keep || n <= 0) return;
            if (_stereo.Length < n * 2) _stereo = new float[n * 2];
            for (int i = 0; i < n; i++)
            {
                float l = 0f, r = 0f;
                if (_audioOn)
                {
                    l = _mix[i * ch];
                    r = ch > 1 ? _mix[i * ch + 1] : l;
                    if (ch >= 5)
                    {
                        float c = _mix[i * ch + 2] * 0.707f;
                        l += c;
                        r += c;
                    }
                }
                _stereo[i * 2] = l;
                _stereo[i * 2 + 1] = r;
            }
            if (Main.Settings.ExportMic) Replay.MicMix(_stereo, n, _rate, Replay.SongNow);
            for (int i = 0; i < n * 2; i++)
            {
                if (_skip > 0) _skip--;
                else _pending.Enqueue(_stereo[i]);
            }
            // n out again, at the file's rate
            int have = Math.Min(n, _pending.Count / 2), made = 0;
            double step = _rate / (double)_outRate;
            int room = (int)(have / step) + 4;
            if (_pcm.Length < room * 2) _pcm = new short[room * 2];
            for (int i = 0; i < have; i++)
            {
                float a = _pending.Dequeue() * volume, b = _pending.Dequeue() * volume;
                // output samples between the last input sample and this one
                while (_resampleAt < 1.0)
                {
                    float f = (float)_resampleAt;
                    if (step == 1.0) f = 1f;
                    _pcm[made * 2] = Pcm(_last0 + (a - _last0) * f);
                    _pcm[made * 2 + 1] = Pcm(_last1 + (b - _last1) * f);
                    made++;
                    _resampleAt += step;
                }
                _resampleAt -= 1.0;
                _last0 = a;
                _last1 = b;
            }
            _writer.WriteAudio(_pcm, made);
        }

        private static short Pcm(float v)
        {
            // soft above 0.8: microphone and song together can go over
            float a = Math.Abs(v);
            if (a > 0.8f) v = Math.Sign(v) * (0.8f + 0.2f * (float)Math.Tanh((a - 0.8f) / 0.2f));
            return (short)(v * 32767f);
        }

        // ---- the end ----

        private static void End()
        {
            bool recorded = _phase == Phase.Recording;
            _phase = Phase.Closing;
            VideoWriter w = _writer;
            string file = _openFile, error = _error;
            double real = _watch != null ? _watch.Elapsed.TotalSeconds : 0.0, length = _frames / (double)Math.Max(1, _fps);
            double drift = _offline ? AudioSettings.dspTime - _dspBase - (_clock - _clockBase) : 0.0;
            _writer = null;
            _openFile = null;
            _watch = null;
            Restore();
            Replay.StopPlaying(null);
            if (_question) _question.enabled = true;
            _question = null;
            if (_mix.IsCreated) _mix.Dispose();
            _mix = default;
            _pending.Clear();
            if (_shot) _shot.Release();
            if (_out) _out.Release();
            if (_shot) Destroy(_shot);
            if (_out) Destroy(_out);
            if (_paint) Destroy(_paint);
            if (_font) Destroy(_font);
            _font = null;
            _line1 = "";
            _phase = Phase.Off;
            try
            {
                // out of the level: it stands at its result screen, or in the middle of a canceled run
                if (_self && scrController.instance && ADOBase.lm && !ADOBase.isLevelEditor) scrController.instance.QuitToMainMenu();
            }
            catch (Exception e)
            {
                Main.LogError("Video: leaving the level failed", e);
            }
            if (!recorded && error == null) error = Loc.T("영상을 만들지 못했어요");
            if (error != null)
            {
                LastText = error;
                Overlay.Instance?.ShowToast(error);
                Main.Log("Video stopped: " + error);
            }
            else LastText = Loc.T("영상 마무리 중…");
            if (w == null) return;
            new Thread(() =>
            {
                try
                {
                    w.Finish();
                }
                catch (Exception e)
                {
                    if (error == null)
                    {
                        error = e.Message;
                        LastText = Loc.T("영상을 저장하지 못했어요 · ") + e.Message;
                    }
                    Main.LogError("Video: closing the file failed", e);
                }
                try
                {
                    if (error != null)
                    {
                        File.Delete(file); // ours, and unfinished
                        return;
                    }
                    LastFile = file;
                    LastText = Loc.T("영상 저장 완료 · ") + Path.GetFileName(file);
                    _toast = Loc.T("영상 저장 완료 · ") + Path.GetFileName(file);
                    Main.Log("Video saved: " + file + " (" + length.ToString("0.0") + " s in " + real.ToString("0.0") + " s, " +
                             (length / Math.Max(0.1, real)).ToString("0.0") + "x, sound drift " + (drift * 1000.0).ToString("0.0") + " ms)");
                }
                catch (Exception e)
                {
                    Main.LogError("Video: clean up failed", e);
                }
            }) { IsBackground = true, Name = "NowOverlayer.VideoClose" }.Start();
        }

        private static volatile string _toast;

        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

        private static bool EscPressed() => Application.isFocused && (GetAsyncKeyState(27) & 0x8000) != 0;

        private void Update()
        {
            string t = _toast;
            if (t == null) return;
            _toast = null;
            Overlay.Instance?.ShowToast(t);
        }
    }
}
