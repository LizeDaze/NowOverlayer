using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

namespace NowOverlayer
{
    // Replays, recorded and played back by the overlay itself.
    //
    // Recording: every scrPlayer.Hit of player one is stored with what decides its judgement (the planet's angle and
    // target angle, or the input tick as a time difference to the tile) plus the state around it (auto, midspin,
    // no-fail, overload). Web page items also store what they draw (ReplayWeb.cs). A file is written when the
    // attempt ends in a death or a clear.
    //
    // Keys: the keyboard is polled every frame while recording (down / up with the song time). On playback those keys
    // are pressed again for real (keybd_event, only while the game has focus), so key viewers light up and held keys
    // are held; the game's own hits from them are dropped, the recorded hits below decide everything.
    //
    // Playback: pick a replay, then start that level from the same tile. Real input is ignored; every frame the next
    // hit fires once the planet has turned as far as it had when the hit was made, with the recorded angle and tick
    // put back first, so the game judges it exactly as before. Web page items replay their pictures in time
    // (ReplayWeb.cs).
    public static partial class Replay
    {
        private const int Magic = 0x3150524E; // "NRP1"
        private const int Version = 5; // 2: key events, 3: web change frames (ReplayWeb.cs), 4: webcam + microphone (ReplayAv.cs), 5: no-fail mode + level path

        public class Hit
        {
            public int Floor;
            public double Angle, TargetExit, Turned; // Turned: how far past the target angle the planet was
            public bool HasTick;
            public double TickDiff;                  // input tick minus the tile's song position, seconds
            public bool IsAuto, RdcAuto, Midspin, NoFail;
            public float Overload;
        }

        public class KeyEvent
        {
            public double Time;
            public byte Vk;
            public bool Down;
        }

        public class Info
        {
            public string Path, Title = "", Artist = "", HashKey = "", Difficulty = "";
            public int StartFloor;
            public float Speed = 1f, Progress, XAcc;
            public bool Cleared, Pinned, HasCam, HasMic;
            public bool NoFail;            // played in no-fail mode
            public string LevelPath = "";  // the .adofai file, or "official:1-X"; "" in files from before version 5
            public int FileVersion;
            public DateTime Date;
            public int Hits, Frames;

            // the list's tabs: 0 perfect, 1 clear, 2 progress, 3 no-fail (pinned ones also show in their own tab)
            public int Kind => NoFail ? 3 : !Cleared ? 2 : XAcc >= 0.99995f ? 0 : 1;
        }

        private class Take
        {
            public Info Meta;
            public bool Tail; // cleared: only the webcam / web pages / microphone go on, until Esc
            public readonly List<Hit> Hits = new List<Hit>();
            public readonly List<WebFrame> Frames = new List<WebFrame>();
            public readonly List<KeyEvent> Keys = new List<KeyEvent>();
            public readonly bool[] Held = new bool[256];
            public readonly Dictionary<string, WebEncoder> Encoders = new Dictionary<string, WebEncoder>();
            public readonly Queue<WebJob> Jobs = new Queue<WebJob>();
            public bool Encoding;
            public int Pending; // web / webcam frames still being encoded

            // webcam pictures (ReplayAv.cs): JPEGs go to a temp file while recording, the index stays here
            public readonly List<CamFrame> Cams = new List<CamFrame>();
            public readonly Queue<CamJob> CamJobs = new Queue<CamJob>();
            public readonly Dictionary<string, float> CamLast = new Dictionary<string, float>();
            public bool CamEncoding;
            public FileStream CamFile;
            public string CamPath;

            // microphone (ReplayAv.cs): 16-bit mono PCM plus song-time anchors
            public MicSink Mic;
        }

        public static string Folder => System.IO.Path.Combine(Main.Mod.Path, "Replays");

        private static Take _rec;

        // ---- playback state ----
        private static Info _armedInfo;
        private static List<Hit> _hits;
        private static List<KeyEvent> _keys;
        private static int _nextKey;
        private static readonly bool[] Pressed = new bool[256]; // keys this replay is holding down right now
        private static int _next;
        private static bool _forcing;

        public static bool Recording => _rec != null;
        public static bool Armed => _armedInfo != null && !Playing;
        public static bool Playing { get; private set; }
        public static Info ArmedInfo => _armedInfo;
        public static string Status = "";

        // ---- attempt lifecycle (called by Overlay) ----

        public static void OnAttemptStart(int floor, string hashKey, string title, string artist)
        {
            FinishTail(); // restarted after a clear: what was recorded after it is kept
            KeepUnfinished(); // restarted mid-run: kept as an unfinished replay
            if (Playing && _tailSong >= 0) StopPlaying(null);
            EndTail();
            if (_armedInfo != null)
            {
                string why = Mismatch(_armedInfo, floor, hashKey);
                if (why == null)
                {
                    ReleaseKeys();
                    Playing = true;
                    _next = 0;
                    _nextKey = 0;
                    _hitsDoneAt = -1.0;
                    Status = Loc.T("재생 중 · ") + _armedInfo.Title;
                    Overlay.Instance?.ShowToast(Loc.T("리플레이 재생 · ") + Label(_armedInfo));
                    return;
                }
                if (ReplayExport.Active) ReplayExport.Fail(why);
                Overlay.Instance?.ShowToast(Loc.T("리플레이와 다른 판이에요 · ") + why);
            }
            if (!Main.Settings.ReplayRecord || RDC.auto) return;
            _rec = new Take
            {
                Meta = new Info
                {
                    Title = title ?? "", Artist = artist ?? "", HashKey = hashKey ?? "", StartFloor = floor,
                    Difficulty = GCS.difficulty.ToString(), Speed = CurrentSpeed(), Date = DateTime.Now,
                    NoFail = scrController.instance && scrController.instance.noFail, LevelPath = CurrentLevelPath()
                }
            };
        }

        public static void OnAttemptEnd(bool cleared, float progress, float xacc)
        {
            if (Playing)
            {
                if (ReplayExport.Active)
                {
                    // the video goes on for a moment (result screen), with the webcam still running
                    if (_tailSong < 0) BeginTail();
                    ReplayExport.EndIn(cleared ? 4.0 : 2.5);
                    return;
                }
                // the recording went on after its clear (webcam, web pages, microphone): play that part too
                if (cleared && _avEnd > SongTime() + 0.2)
                {
                    if (_tailSong < 0) BeginTail();
                    Status = Loc.T("재생 중 · 클리어 뒤 장면 (Esc = 멈춤)");
                    return;
                }
                StopPlaying(cleared ? Loc.T("재생 끝 · 클리어") : Loc.T("재생 끝"));
                return;
            }
            Take rec = _rec;
            if (rec == null || rec.Tail) return;
            _rec = null;
            if (rec.Hits.Count < 5)
            {
                Drop(rec);
                return;
            }
            rec.Meta.Cleared = cleared;
            rec.Meta.Progress = progress;
            rec.Meta.XAcc = xacc;
            Settings st = Main.Settings;
            if (cleared && (st.ReplayCam || st.ReplayWeb || st.ReplayMic))
            {
                // keep the webcam, the chat (web pages) and the microphone going until the player presses Esc
                rec.Tail = true;
                _rec = rec;
                BeginTail();
                return;
            }
            SaveLater(rec);
        }

        // A run that ended without a death or a clear (restart, Esc, leaving): saved like a death, at the last tile hit.
        private static void KeepUnfinished()
        {
            Take rec = _rec;
            _rec = null;
            if (rec == null) return;
            if (rec.Tail || rec.Hits.Count < 5)
            {
                Drop(rec);
                return;
            }
            try
            {
                int count = ADOBase.lm ? ADOBase.lm.listFloors.Count : 0;
                rec.Meta.Progress = count > 1 ? Mathf.Clamp01((rec.Hits[rec.Hits.Count - 1].Floor + 1) / (float)(count - 1)) : 0f;
            }
            catch (Exception)
            {
                rec.Meta.Progress = 0f;
            }
            rec.Meta.Cleared = false;
            SaveLater(rec);
        }

        private static void SaveLater(Take rec) =>
            new Thread(() => Save(rec)) { IsBackground = true, Name = "NowOverlayer.ReplaySave" }.Start();

        // ---- after a clear: a clock of our own (the song may stop), until Esc / restart / leaving ----

        private const double TailMax = 300.0; // 5 minutes after the clear at most
        private static double _tailSong = -1.0, _tailReal;
        private static double _avEnd = -1.0; // playback: the last recorded webcam / web / microphone moment
        private static bool _escWas;

        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

        // seconds that pass: the clock on the wall, or the video's own while one is being made
        private static double Real => ReplayExport.Active ? ReplayExport.Clock : Time.realtimeSinceStartupAsDouble;

        private static void BeginTail()
        {
            _tailSong = scrConductor.instance ? scrConductor.instance.songposition_minusi : 0.0;
            _tailReal = Real;
            _escWas = true; // a key already down does not count
        }

        private static void EndTail() => _tailSong = -1.0;

        private static void FinishTail()
        {
            Take rec = _rec;
            if (rec == null || !rec.Tail) return;
            _rec = null;
            EndTail();
            SaveLater(rec);
            Overlay.Instance?.ShowToast(Loc.T("손캠 · 채팅창 녹화 끝 · 리플레이 저장"));
        }

        // Every frame: Esc ends the part after the clear (recording or playing it).
        private static void TailTick()
        {
            if (_tailSong < 0 || ReplayExport.Active) return;
            bool esc = Application.isFocused && (GetAsyncKeyState(27) & 0x8000) != 0;
            bool pressed = esc && !_escWas;
            _escWas = esc;
            double since = Real - _tailReal;
            if (Playing)
            {
                if (pressed || SongTime() > _avEnd + 0.3 || since > TailMax + 1.0) StopPlaying(Loc.T("재생 끝 · 클리어"));
                return;
            }
            if (_rec != null && _rec.Tail)
            {
                if (pressed || since > TailMax) FinishTail();
                return;
            }
            EndTail();
        }

        // Left the level or restarted mid-attempt: an unfinished recording is dropped, playback stops.
        public static void OnLeave()
        {
            FinishTail();
            KeepUnfinished(); // left (Esc) or restarted mid-run
            if (Playing) StopPlaying(Loc.T("재생 멈춤"));
        }

        private static float CurrentSpeed() => GCS.speedTrialMode || GCS.practiceMode ? GCS.currentSpeedTrial : 1f;

        public static string CurrentLevelPath()
        {
            try
            {
                if (ADOBase.isOfficialLevel) return "official:" + ADOBase.currentLevel;
                // in the level editor the level is the editor's own scnGame (scnGame.instance is not set there)
                string p = scnEditor.instance && scnEditor.instance.customLevel ? scnEditor.instance.customLevel.levelPath : ADOBase.levelPath;
                return p ?? "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static string Mismatch(Info r, int floor, string hashKey)
        {
            if (!string.IsNullOrEmpty(r.HashKey) && r.HashKey != hashKey) return Loc.T("다른 레벨");
            if (r.StartFloor != floor) return Loc.T("시작 타일 ") + r.StartFloor + Loc.T("에서 시작해 주세요");
            if (r.Difficulty != GCS.difficulty.ToString()) return Loc.T("판정 ") + r.Difficulty + Loc.T("로 맞춰 주세요");
            if (Mathf.Abs(r.Speed - CurrentSpeed()) > 0.001f) return Loc.T("배속 ") + r.Speed + Loc.T("x로 맞춰 주세요");
            if (r.FileVersion >= 5 && r.NoFail && scrController.instance && !scrController.instance.noFail) return Loc.T("무적모드를 켜고 시작해 주세요");
            return null;
        }

        // ---- recording hits / input gate (scrPlayer.Hit prefix) ----

        // Returns false to drop the hit: during playback only the replay's own hits get through.
        // scrPlayer.Hit is Hit(long? hitTick, bool isAuto) in current builds and Hit(bool isAuto) in the Steam "older"
        // branch, which also lacks AsyncInputUtils.GetSongPositionAt. The tick math sits in its own methods so the
        // callers still compile (JIT) on the older build; they only run when a tick exists.
        private static readonly System.Reflection.MethodInfo HitMethod = HarmonyLib.AccessTools.Method(typeof(scrPlayer), "Hit");
        private static readonly bool HitTakesTick = HitMethod != null && HitMethod.GetParameters().Length == 2;

        private static void CallHit(scrPlayer player, long? tick, bool isAuto) =>
            HitMethod.Invoke(player, HitTakesTick ? new object[] { tick, isAuto } : new object[] { isAuto });

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double TickDiff(long tick, scrFloor floor)
        {
            double tileAt = AsyncInputUtils.GetSongPositionAt(scrConductor.instance, floor.nextfloor != null ? floor.nextfloor.entryTime : floor.entryTime);
            return (tick - AsyncInputManager.offsetTick) / 10000000.0 - tileAt;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static long TickAt(double diff, scrFloor floor)
        {
            double tileAt = AsyncInputUtils.GetSongPositionAt(scrConductor.instance, floor.nextfloor != null ? floor.nextfloor.entryTime : floor.entryTime);
            return (long)((diff + tileAt) * 10000000.0) + AsyncInputManager.offsetTick;
        }

        public static bool OnHit(scrPlayer player, long? hitTick, bool isAuto)
        {
            if (Playing) return _forcing;
            Take rec = _rec;
            if (rec == null || rec.Tail) return true;
            try
            {
                scrController ctrl = scrController.instance;
                if (!ctrl || player != ctrl.playerOne || !player.responsive) return true;
                scrPlanet planet = player.planetarySystem.chosenPlanet;
                scrFloor floor = planet.currfloor;
                var h = new Hit
                {
                    Floor = floor.seqID,
                    Angle = planet.angle,
                    TargetExit = planet.targetExitAngle,
                    Turned = Turned(player),
                    IsAuto = isAuto,
                    RdcAuto = RDC.auto,
                    Midspin = player.midspinInfiniteMargin,
                    NoFail = ctrl.noFailInfiniteMargin,
                    Overload = player.failBar != null ? player.failBar.overloadCounter : 0f
                };
                if (hitTick.HasValue)
                {
                    h.HasTick = true;
                    h.TickDiff = TickDiff(hitTick.Value, floor);
                }
                rec.Hits.Add(h);
            }
            catch (Exception e)
            {
                Main.LogError("Replay record failed", e);
                Drop(_rec);
                _rec = null;
            }
            return true;
        }

        private static double Turned(scrPlayer player)
        {
            scrPlanet p = player.planetarySystem.chosenPlanet;
            return (p.angle - p.targetExitAngle) * (player.planetarySystem.isCW ? 1.0 : -1.0);
        }

        private static double SongTime()
        {
            if (_tailSong >= 0) return _tailSong + (Real - _tailReal);
            return scrConductor.instance ? scrConductor.instance.songposition_minusi : 0.0;
        }

        // ---- keys ----

        [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
        private static readonly byte[] KeyState = new byte[256];
        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);

        // Not recorded or pressed: mouse buttons, the generic Shift / Ctrl / Alt (the left / right ones are kept),
        // Esc and the Windows keys.
        private static bool Skipped(int vk) => vk < 8 || vk == 16 || vk == 17 || vk == 18 || vk == 27 || vk == 91 || vk == 92;

        // arrows, Ins / Del / Home / End / PgUp / PgDn, right Ctrl / Alt, Num Lock, numpad Enter and /
        private static bool Extended(int vk) => (vk >= 33 && vk <= 46) || vk == 163 || vk == 165 || vk == 144 || vk == 111;

        private static void RecordKeys(Take rec)
        {
            if (!Application.isFocused || !GetKeyboardState(KeyState)) return; // the game window's key state, all at once
            double now = SongTime();
            for (int vk = 8; vk < 255; vk++)
            {
                if (Skipped(vk)) continue;
                bool down = (KeyState[vk] & 0x80) != 0;
                if (down == rec.Held[vk]) continue;
                rec.Held[vk] = down;
                rec.Keys.Add(new KeyEvent { Time = now, Vk = (byte)vk, Down = down });
            }
        }

        private static void PlayKeys()
        {
            if (_keys == null) return;
            double now = SongTime();
            while (_nextKey < _keys.Count && _keys[_nextKey].Time <= now)
            {
                KeyEvent k = _keys[_nextKey++];
                if (!Application.isFocused) continue; // never type into another window
                Press(k.Vk, k.Down);
            }
        }

        private static void Press(byte vk, bool down)
        {
            if (Pressed[vk] == down) return;
            Pressed[vk] = down;
            uint flags = (down ? 0u : 2u) | (Extended(vk) ? 1u : 0u);
            keybd_event(vk, (byte)MapVirtualKey(vk, 0), flags, UIntPtr.Zero);
        }

        // Lets go of every key the replay is holding (on stop, restart or leaving the level).
        private static void ReleaseKeys()
        {
            for (int vk = 0; vk < 256; vk++)
            {
                if (Pressed[vk]) Press((byte)vk, false);
            }
        }

        // ---- per frame (after scrController's player update) ----

        public static void Drive(scrController ctrl)
        {
            Take rec = _rec;
            if (rec != null && !rec.Tail) RecordKeys(rec);
            if (!Playing || !ctrl) return;
            PlayKeys();
            if (_hits == null) return;
            try
            {
                scrPlayer player = ctrl.playerOne;
                while (_next < _hits.Count)
                {
                    Hit h = _hits[_next];
                    int floor = ctrl.currFloor.seqID;
                    if (floor > h.Floor)
                    {
                        StopPlaying(Loc.T("리플레이가 어긋나서 멈췄어요 (타일 ") + h.Floor + ")");
                        return;
                    }
                    if (floor < h.Floor || Turned(player) < h.Turned) return;
                    Force(ctrl, player, h);
                    _next++;
                }
                // a run that was left before it ended has no death to stop at (in no-fail mode it would go on forever)
                if (_armedInfo != null && !_armedInfo.Cleared && Playing)
                {
                    if (_hitsDoneAt < 0) _hitsDoneAt = Real;
                    if (ReplayExport.Active) ReplayExport.EndIn(2.5);
                    else if (Real - _hitsDoneAt > 3.0) StopPlaying(Loc.T("재생 끝"));
                }
            }
            catch (Exception e)
            {
                Main.LogError("Replay playback failed", e);
                StopPlaying(Loc.T("리플레이 재생 오류"));
            }
        }

        private static double _hitsDoneAt = -1.0;

        // how much of the replay has been played, 0..1
        public static float Done => _hits == null || _hits.Count == 0 ? 0f : Mathf.Clamp01(_next / (float)_hits.Count);

        // Puts the recorded state back and lets the game take the hit; it then judges it exactly as recorded.
        private static void Force(scrController ctrl, scrPlayer player, Hit h)
        {
            scrPlanet planet = player.planetarySystem.chosenPlanet;
            player.consecMultipressCounter = 0;
            ctrl.multipressPenalty = false;
            if (player.failBar != null) player.failBar.overloadCounter = h.Overload;
            ctrl.noFailInfiniteMargin = h.NoFail;
            player.midspinInfiniteMargin = h.Midspin;
            planet.SetTargetExitAngle(h.TargetExit);
            planet.angle = h.Angle;
            bool auto = RDC.auto;
            RDC.auto = h.RdcAuto;
            player.responsive = true;
            if (h.NoFail)
            {
                scrMissIndicator miss = planet.MarkFail();
                if (miss) miss.BlinkForSeconds(3f);
            }
            long? tick = null;
            if (h.HasTick && HitTakesTick) tick = TickAt(h.TickDiff, planet.currfloor);
            _forcing = true;
            try
            {
                CallHit(player, tick, h.IsAuto);
            }
            finally
            {
                _forcing = false;
                RDC.auto = auto;
                ctrl.noFailInfiniteMargin = false;
            }
        }

        // While hits are still to come the game must not mark misses on its own; the replay decides them.
        public static bool SuppressMiss => Playing && !_forcing && _hits != null && _next < _hits.Count;

        public static void StopPlaying(string why)
        {
            if (!Playing && _armedInfo == null) return;
            Playing = false;
            _forcing = false;
            ReleaseKeys();
            _armedInfo = null;
            _hits = null;
            _keys = null;
            _web = null;
            EndTail();
            _avEnd = -1.0;
            StopAv();
            Status = why ?? "";
            if (!string.IsNullOrEmpty(why)) Overlay.Instance?.ShowToast(why);
        }

        // ---- files ----

        public static string Arm(Info info)
        {
            try
            {
                List<Hit> hits;
                List<WebFrame> frames;
                List<KeyEvent> keys;
                StopAv();
                Info meta = Read(info.Path, true, out hits, out frames, out keys);
                if (meta == null || hits.Count == 0)
                {
                    StopAv();
                    return Loc.T("리플레이를 읽을 수 없어요");
                }
                ReleaseKeys();
                _hits = hits;
                _keys = keys;
                var byId = new Dictionary<string, List<WebFrame>>();
                foreach (WebFrame f in frames)
                {
                    if (!byId.TryGetValue(f.Id, out List<WebFrame> l)) byId[f.Id] = l = new List<WebFrame>();
                    l.Add(f); // already in time order per item (encoded in order)
                }
                _web = new Dictionary<string, WebPlayer>();
                foreach (KeyValuePair<string, List<WebFrame>> kv in byId) _web[kv.Key] = new WebPlayer(kv.Value);
                SetUpAv();
                _avEnd = AvEnd();
                foreach (WebFrame f in frames) _avEnd = Math.Max(_avEnd, f.Time);
                if (frames.Count > 0) _webFile = new FileStream(info.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
                _armedInfo = meta;
                Playing = false;
                Status = Loc.T("재생 준비 · ") + meta.Title + Loc.T(" 을(를) 타일 ") + meta.StartFloor + Loc.T("부터 시작하면 재생돼요");
                return null;
            }
            catch (Exception e)
            {
                Main.LogError("Replay load failed", e);
                return Loc.T("리플레이를 읽을 수 없어요");
            }
        }

        public static string Label(Info r) =>
            (string.IsNullOrEmpty(r.Title) ? r.Date.ToString("MM/dd HH:mm") + Loc.T(" 판") : r.Title) + " · " + (r.Cleared ? Loc.T("클리어 ") + Pct(r.XAcc) : Pct(r.Progress))
            + (r.HasCam ? Loc.T(" · 손캠") : "") + (r.HasMic ? Loc.T(" · 마이크") : "");

        private static string Pct(float v) => (Math.Round(v * 100f, 2)).ToString("0.00") + "%";

        private static List<Info> _list;
        private static float _listAt = -100f;

        // Newest first; re-read at most every few seconds.
        public static List<Info> List(bool refresh = false)
        {
            if (_list != null && !refresh && Math.Abs(Time.unscaledTime - _listAt) < 5f) return _list;
            _listAt = Time.unscaledTime;
            var list = new List<Info>();
            try
            {
                if (Directory.Exists(Folder))
                {
                    foreach (string f in Directory.GetFiles(Folder, "*.nrp"))
                    {
                        try
                        {
                            Info i = Header(f);
                            if (i != null) list.Add(i);
                        }
                        catch (Exception)
                        {
                            // broken file: skipped
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Main.LogError("Replay list failed", e);
            }
            list.Sort((a, b) => b.Date.CompareTo(a.Date));
            return _list = list;
        }

        // headers already read: a file is only opened again when it changed
        private static readonly Dictionary<string, KeyValuePair<long, Info>> Headers = new Dictionary<string, KeyValuePair<long, Info>>();

        private static Info Header(string path)
        {
            var fi = new FileInfo(path);
            long stamp = fi.Length * 31 + fi.LastWriteTimeUtc.Ticks;
            Info i;
            lock (Headers)
            {
                if (Headers.TryGetValue(path, out KeyValuePair<long, Info> kv) && kv.Key == stamp) i = kv.Value;
                else Headers[path] = new KeyValuePair<long, Info>(stamp, i = Read(path, false, out _, out _, out _));
            }
            if (i != null) i.Pinned = File.Exists(path + ".pin");
            return i;
        }

        public static void Delete(Info r)
        {
            try
            {
                if (_armedInfo != null && _armedInfo.Path == r.Path) StopPlaying(null); // its file is open while it plays
                File.Delete(r.Path);
                File.Delete(r.Path + ".pin");
            }
            catch (Exception e)
            {
                Main.LogError("Replay delete failed", e);
            }
            List(true);
        }

        // Pinned replays carry a ".pin" next to them and are never pruned.
        public static void SetPinned(Info r, bool pinned)
        {
            try
            {
                string pin = r.Path + ".pin";
                if (pinned) File.WriteAllText(pin, "");
                else if (File.Exists(pin)) File.Delete(pin);
                r.Pinned = pinned;
            }
            catch (Exception e)
            {
                Main.LogError("Replay pin failed", e);
            }
        }

        private static void Save(Take rec)
        {
            try
            {
                for (int i = 0; i < 600 && Volatile.Read(ref rec.Pending) > 0; i++) Thread.Sleep(25);
                Directory.CreateDirectory(Folder);
                string stem = rec.Meta.Date.ToString("yyyyMMdd_HHmmss") + "_" + Safe(rec.Meta.Title);
                string path = System.IO.Path.Combine(Folder, stem + ".nrp");
                for (int n = 2; File.Exists(path); n++) path = System.IO.Path.Combine(Folder, stem + "_" + n + ".nrp"); // never over another
                List<WebFrame> frames;
                lock (rec.Frames) frames = new List<WebFrame>(rec.Frames);
                using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
                using (var w = new BinaryWriter(fs))
                {
                    w.Write(Magic);
                    w.Write(Version);
                    Info m = rec.Meta;
                    w.Write(m.Title);
                    w.Write(m.Artist);
                    w.Write(m.HashKey);
                    w.Write(m.Difficulty);
                    w.Write(m.StartFloor);
                    w.Write(m.Speed);
                    w.Write(m.Date.Ticks);
                    w.Write(m.Cleared);
                    w.Write(m.Progress);
                    w.Write(m.XAcc);
                    w.Write(rec.Hits.Count);
                    w.Write(frames.Count);
                    w.Write(rec.Keys.Count);
                    List<CamFrame> cams;
                    lock (rec.Cams) cams = new List<CamFrame>(rec.Cams);
                    w.Write(cams.Count > 0);
                    w.Write(rec.Mic != null && rec.Mic.Samples > 0);
                    w.Write(m.NoFail);
                    w.Write(m.LevelPath ?? "");
                    foreach (Hit h in rec.Hits)
                    {
                        w.Write(h.Floor);
                        w.Write(h.Angle);
                        w.Write(h.TargetExit);
                        w.Write(h.Turned);
                        w.Write(h.HasTick);
                        w.Write(h.TickDiff);
                        w.Write(h.IsAuto);
                        w.Write(h.RdcAuto);
                        w.Write(h.Midspin);
                        w.Write(h.NoFail);
                        w.Write(h.Overload);
                    }
                    foreach (WebFrame f in frames)
                    {
                        w.Write(f.Id);
                        w.Write(f.Time);
                        w.Write(f.W);
                        w.Write(f.H);
                        w.Write(f.Key);
                        w.Write(f.Shift);
                        w.Write(f.X);
                        w.Write(f.Y);
                        w.Write(f.RW);
                        w.Write(f.RH);
                        w.Write(f.Deflated.Length);
                        w.Write(f.Deflated);
                    }
                    foreach (KeyEvent k in rec.Keys)
                    {
                        w.Write(k.Time);
                        w.Write(k.Vk);
                        w.Write(k.Down);
                    }
                    WriteAv(w, rec, cams);
                }
                Main.Log("Replay saved: " + System.IO.Path.GetFileName(path) + " (" + rec.Hits.Count + " hits" + (rec.Meta.Cleared ? ", cleared" : "") + ")");
                Prune();
                _listAt = -100f; // the list shows it at once
            }
            catch (Exception e)
            {
                Main.LogError("Replay save failed", e);
            }
            finally
            {
                CloseCamFile(rec);
            }
        }

        // Keeps the newest Settings.ReplayKeep files (pinned ones are not counted and never removed).
        private static void Prune()
        {
            foreach (string t in Directory.GetFiles(Folder, "*.camtmp"))
            {
                try
                {
                    if (DateTime.Now - File.GetLastWriteTime(t) > TimeSpan.FromHours(6)) File.Delete(t);
                }
                catch (Exception)
                {
                    // still in use
                }
            }
            foreach (string p in Directory.GetFiles(Folder, "*.nrp.pin"))
            {
                if (File.Exists(p.Substring(0, p.Length - 4))) continue;
                try
                {
                    File.Delete(p); // its replay is gone
                }
                catch (Exception)
                {
                    // next time
                }
            }
            // clears and the rest are counted apart: a pile of deaths never pushes a clear out
            var clears = new List<FileInfo>();
            var others = new List<FileInfo>();
            foreach (string f in Directory.GetFiles(Folder, "*.nrp"))
            {
                if (File.Exists(f + ".pin")) continue;
                bool cleared = false;
                try
                {
                    cleared = Header(f)?.Cleared ?? false;
                }
                catch (Exception)
                {
                    // unreadable: counted with the rest
                }
                (cleared ? clears : others).Add(new FileInfo(f));
            }
            int keep = Mathf.Max(1, Main.Settings.ReplayKeep);
            foreach (List<FileInfo> files in new[] { clears, others })
            {
                files.Sort((a, b) => b.Name.CompareTo(a.Name)); // names start with the date
                for (int i = keep; i < files.Count; i++)
                {
                    try
                    {
                        files[i].Delete();
                    }
                    catch (Exception)
                    {
                        // in use: next time
                    }
                }
            }
        }

        // full: also read the hits and web frames (otherwise only the header, for the list).
        private static Info Read(string path, bool full, out List<Hit> hits, out List<WebFrame> frames, out List<KeyEvent> keys)
        {
            hits = new List<Hit>();
            frames = new List<WebFrame>();
            keys = new List<KeyEvent>();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var r = new BinaryReader(fs))
            {
                int version;
                if (r.ReadInt32() != Magic || (version = r.ReadInt32()) > Version) return null;
                var m = new Info
                {
                    Path = path,
                    FileVersion = version,
                    Title = r.ReadString(),
                    Artist = r.ReadString(),
                    HashKey = r.ReadString(),
                    Difficulty = r.ReadString(),
                    StartFloor = r.ReadInt32(),
                    Speed = r.ReadSingle(),
                    Date = new DateTime(r.ReadInt64()),
                    Cleared = r.ReadBoolean(),
                    Progress = r.ReadSingle(),
                    XAcc = r.ReadSingle(),
                    Hits = r.ReadInt32(),
                    Frames = r.ReadInt32(),
                    Pinned = File.Exists(path + ".pin")
                };
                int keyCount = version >= 2 ? r.ReadInt32() : 0;
                if (version >= 4)
                {
                    m.HasCam = r.ReadBoolean();
                    m.HasMic = r.ReadBoolean();
                }
                if (version >= 5)
                {
                    m.NoFail = r.ReadBoolean();
                    m.LevelPath = r.ReadString();
                }
                if (!full)
                {
                    if (version < 5) m.NoFail = ForgivenMiss(r, m.Hits);
                    return m;
                }
                for (int i = 0; i < m.Hits; i++)
                {
                    hits.Add(new Hit
                    {
                        Floor = r.ReadInt32(),
                        Angle = r.ReadDouble(),
                        TargetExit = r.ReadDouble(),
                        Turned = r.ReadDouble(),
                        HasTick = r.ReadBoolean(),
                        TickDiff = r.ReadDouble(),
                        IsAuto = r.ReadBoolean(),
                        RdcAuto = r.ReadBoolean(),
                        Midspin = r.ReadBoolean(),
                        NoFail = r.ReadBoolean(),
                        Overload = r.ReadSingle()
                    });
                }
                for (int i = 0; i < m.Frames; i++)
                {
                    var f = new WebFrame { Id = r.ReadString(), Time = r.ReadDouble(), W = r.ReadInt32(), H = r.ReadInt32() };
                    if (version >= 3)
                    {
                        f.Key = r.ReadBoolean();
                        f.Shift = r.ReadInt32();
                        f.X = r.ReadInt32();
                        f.Y = r.ReadInt32();
                        f.RW = r.ReadInt32();
                        f.RH = r.ReadInt32();
                    }
                    else
                    {
                        f.Key = true; // older files: every frame is a whole page
                        f.RW = f.W;
                        f.RH = f.H;
                    }
                    // the pictures stay in the file until they are shown: a long chat recording can be gigabytes
                    f.Length = r.ReadInt32();
                    f.Offset = fs.Position;
                    fs.Seek(f.Length, SeekOrigin.Current);
                    frames.Add(f);
                }
                for (int i = 0; i < keyCount; i++) keys.Add(new KeyEvent { Time = r.ReadDouble(), Vk = r.ReadByte(), Down = r.ReadBoolean() });
                if (version >= 4) ReadAv(r, fs, path);
                return m;
            }
        }

        // Files from before version 5 do not say whether no-fail was on: a miss that was let through does.
        private static bool ForgivenMiss(BinaryReader r, int hits)
        {
            const int size = 45, at = 40; // one hit, and its NoFail byte (see Save)
            byte[] b = r.ReadBytes(hits * size);
            for (int i = at; i < b.Length; i += size)
            {
                if (b[i] != 0) return true;
            }
            return false;
        }

        private static string Safe(string s)
        {
            if (string.IsNullOrEmpty(s)) return "level";
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Length > 40 ? s.Substring(0, 40) : s;
        }

        private static byte[] Deflate(byte[] data)
        {
            using (var ms = new MemoryStream())
            {
                using (var d = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) d.Write(data, 0, data.Length);
                return ms.ToArray();
            }
        }

        public static byte[] Inflate(byte[] data, int size)
        {
            var output = new byte[size];
            using (var d = new DeflateStream(new MemoryStream(data), CompressionMode.Decompress))
            {
                int got = 0;
                while (got < size)
                {
                    int n = d.Read(output, got, size - got);
                    if (n <= 0) break;
                    got += n;
                }
            }
            return output;
        }
    }
}
