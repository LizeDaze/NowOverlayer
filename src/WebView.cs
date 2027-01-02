using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NowOverlayer
{
    // Shows a web page. Web\NowOverlayer.Web.exe hosts Edge WebView2 off-screen and streams PNG frames
    // over stdout: int32 length, then int32 width, int32 height and raw BGRA rows bottom-up (decoded in the helper,
    // so the game only uploads bytes; unchanged pages send nothing). Commands go over stdin.
    public class WebView : ElementView
    {
        private readonly RawImage _image;
        private readonly TextMeshProUGUI _status;
        private Texture2D _tex;
        private bool _replaying; // showing a replay's recorded page
        private float _unwantedSince = -1f;
        private const float QuitAfter = 60f; // seconds out of sight before the helper process is closed

        private Process _proc;
        private Thread _reader;
        private readonly object _lock = new object();
        private byte[] _frame;
        private int _frameW, _frameH;
        private bool _gotFrame, _failed, _paused;
        private string _error;
        private string _url;
        private float _w, _h, _fps;
        private bool _muted;

        public WebView(ElementConfig cfg, Transform parent, Overlay o)
        {
            Cfg = cfg;
            Root = NewRect("Web", parent);

            RectTransform img = NewRect("Image", Root);
            img.anchorMin = Vector2.zero;
            img.anchorMax = Vector2.one;
            img.offsetMin = img.offsetMax = Vector2.zero;
            _image = img.gameObject.AddComponent<RawImage>();
            _image.raycastTarget = false;
            _image.color = new Color(1f, 1f, 1f, 0f);

            RectTransform st = NewRect("Status", Root);
            st.anchorMin = Vector2.zero;
            st.anchorMax = Vector2.one;
            st.offsetMin = st.offsetMax = Vector2.zero;
            _status = NewText(st, o, 20f);
            _status.alignment = TextAlignmentOptions.Center;
            _status.textWrappingMode = TextWrappingModes.Normal;
            _status.color = new Color(1f, 1f, 1f, 0.7f);
            _status.text = Loc.T("채팅창 불러오는 중…");
        }

        // ImageConversion is looked up at runtime: its module targets netstandard 2.1, which net48 can't reference.
        private static readonly System.Reflection.MethodInfo LoadImageMethod =
            Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule")
                ?.GetMethod("LoadImage", new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });

        public const string WeflabChatSettings = "https://weflab.com/chat";

        // A pasted link or weflab key into a URL: "abc123" -> https://weflab.com/page/abc123, "weflab.com/..." -> https://...
        public static string NormalizeUrl(string raw)
        {
            string u = (raw ?? "").Trim();
            if (u.Length == 0) return "";
            if (u.Contains("://")) return u;
            if (u.IndexOf('.') < 0 && u.IndexOf('/') < 0 && u.IndexOf(' ') < 0) return "https://weflab.com/page/" + u;
            return "https://" + u;
        }

        public static bool LoadImageBytes(Texture2D tex, byte[] data) =>
            LoadImageMethod != null && (bool)LoadImageMethod.Invoke(null, new object[] { tex, data, false });

        private static string ExePath => Path.Combine(Path.Combine(Main.Mod.Path, "Web"), "NowOverlayer.Web.exe");

        protected override void ApplyStyle()
        {
            Root.sizeDelta = new Vector2(Cfg.Width, Cfg.Height);
            if (_proc == null || _proc.HasExited) return;
            if (Cfg.Url != _url)
            {
                _url = Cfg.Url;
                _gotFrame = false;
                Send("url " + _url);
            }
            if (Cfg.Width != _w || Cfg.Height != _h)
            {
                _w = Cfg.Width;
                _h = Cfg.Height;
                Send("size " + (int)_w + " " + (int)_h);
            }
            if (Cfg.Fps != _fps)
            {
                _fps = Cfg.Fps;
                Send("fps " + _fps.ToString(CultureInfo.InvariantCulture));
            }
            if (Cfg.Muted != _muted)
            {
                _muted = Cfg.Muted;
                Send("mute " + (_muted ? 1 : 0));
            }
        }

        public void Reload()
        {
            _failed = false;
            _error = null;
            if (_proc != null && !_proc.HasExited) Send("reload");
        }

        public override void Render(Snapshot s) { }

        public override void Tick(float dt)
        {
            bool want = Cfg.Visible && Overlay.Instance && Overlay.Instance.IsVisible && !string.IsNullOrEmpty(Cfg.Url);
            if (want && !_failed && (_proc == null || _proc.HasExited)) Start();
            // out of sight for a while (menus, overlay hidden): close the browser process instead of keeping it paused
            if (want) _unwantedSince = -1f;
            else if (_proc != null)
            {
                if (_unwantedSince < 0f) _unwantedSince = Time.unscaledTime;
                else if (Time.unscaledTime - _unwantedSince > QuitAfter)
                {
                    Dispose();
                    _gotFrame = false;
                    _unwantedSince = -1f;
                }
            }
            if (_proc != null && !_proc.HasExited && want == _paused)
            {
                _paused = !want;
                Send(_paused ? "pause" : "resume");
            }

            byte[] frame = null;
            int fw = 0, fh = 0;
            lock (_lock)
            {
                if (_frame != null)
                {
                    frame = _frame;
                    fw = _frameW;
                    fh = _frameH;
                    _frame = null;
                }
            }
            // during a replay the page shows what it showed back then, in time with the song
            Replay.WebPlayer rec = Replay.WebFor(Cfg.Id);
            bool hide = ReplayExport.Active && rec == null; // in a video: only what was recorded, not the page as it is now
            if (_image.enabled == hide) _image.enabled = _status.enabled = !hide;
            if (rec != null)
            {
                _replaying = true;
                try
                {
                    byte[] img = rec.At(scrConductor.instance ? scrConductor.instance.songposition_minusi : 0.0, out int rw, out int rh, out bool changed);
                    if (changed && img != null) Upload(img, rw, rh);
                }
                catch (Exception e)
                {
                    Main.LogError("Replay web frame failed", e);
                }
            }
            else
            {
                if (_replaying)
                {
                    _replaying = false;
                    Send("reload"); // ask for a fresh live frame
                }
                if (frame != null)
                {
                    Upload(frame, fw, fh);
                    Replay.OnWebFrame(Cfg.Id, fw, fh, frame);
                }
            }

            string status = string.IsNullOrEmpty(Cfg.Url) ? Loc.T("채팅창 주소가 비어 있어요\n화면 편집 → 채팅창에서 weflab 링크를 넣어 주세요")
                : _failed ? Loc.T("채팅창을 불러오지 못했어요\n") + _error
                : !_gotFrame ? Loc.T("채팅창 불러오는 중…") : "";
            if (_status.text != status) _status.text = status;
            if (!_gotFrame) _image.color = new Color(1f, 1f, 1f, 0f);
        }

        private void Upload(byte[] bgra, int w, int h)
        {
            if (!_tex || _tex.width != w || _tex.height != h)
            {
                if (_tex) UnityEngine.Object.Destroy(_tex);
                _tex = new Texture2D(w, h, TextureFormat.BGRA32, false) { hideFlags = HideFlags.HideAndDontSave };
            }
            _tex.LoadRawTextureData(bgra);
            _tex.Apply(false, false);
            _image.texture = _tex;
            _image.color = Color.white;
            _gotFrame = true;
        }

        private void Start()
        {
            Dispose();
            try
            {
                if (!File.Exists(ExePath)) throw new FileNotFoundException(Loc.T("Web\\NowOverlayer.Web.exe 없음"));
                _url = Cfg.Url;
                _w = Cfg.Width;
                _h = Cfg.Height;
                _fps = Cfg.Fps;
                _muted = Cfg.Muted;
                var psi = new ProcessStartInfo
                {
                    FileName = ExePath,
                    Arguments = Quote(_url) + " " + (int)_w + " " + (int)_h + " " +
                                _fps.ToString(CultureInfo.InvariantCulture) + " " + (_muted ? 1 : 0),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardInput = true,
                    WorkingDirectory = Path.GetDirectoryName(ExePath)
                };
                _proc = Process.Start(psi);
                _paused = false;
                Process p = _proc;
                _reader = new Thread(() => ReadLoop(p)) { IsBackground = true, Name = "NowOverlayer.Web" };
                _reader.Start();
            }
            catch (Exception e)
            {
                _failed = true;
                _error = e.Message;
                Main.LogError("Web helper start failed", e);
            }
        }

        private void ReadLoop(Process p)
        {
            try
            {
                Stream s = p.StandardOutput.BaseStream;
                var head = new byte[4];
                while (true)
                {
                    if (!ReadFull(s, head, 4)) break;
                    int len = BitConverter.ToInt32(head, 0);
                    if (len <= 0 || len > 64 * 1024 * 1024) break;
                    if (len < 8 || !ReadFull(s, head, 4)) break;
                    int w = BitConverter.ToInt32(head, 0);
                    if (!ReadFull(s, head, 4)) break;
                    int h = BitConverter.ToInt32(head, 0);
                    var data = new byte[len - 8];
                    if (!ReadFull(s, data, data.Length)) break;
                    if (w <= 0 || h <= 0 || data.Length != w * h * 4) continue;
                    lock (_lock)
                    {
                        _frame = data;
                        _frameW = w;
                        _frameH = h;
                    }
                }
            }
            catch (Exception)
            {
                // process ended
            }
            if (p == _proc && !_gotFrame)
            {
                _failed = true;
                _error = Loc.T("Edge WebView2 런타임을 확인해 주세요");
            }
        }

        private static bool ReadFull(Stream s, byte[] buf, int n)
        {
            int got = 0;
            while (got < n)
            {
                int r = s.Read(buf, got, n - got);
                if (r <= 0) return false;
                got += r;
            }
            return true;
        }

        private void Send(string line)
        {
            try
            {
                _proc.StandardInput.WriteLine(line);
                _proc.StandardInput.Flush();
            }
            catch (Exception)
            {
                // helper gone; Tick restarts it
            }
        }

        private static string Quote(string s) => "\"" + (s ?? "").Replace("\"", "%22") + "\"";

        public override void Dispose()
        {
            Process p = _proc;
            _proc = null;
            if (p == null) return;
            try
            {
                if (!p.HasExited)
                {
                    p.StandardInput.WriteLine("quit");
                    p.StandardInput.Flush();
                    if (!p.WaitForExit(800)) p.Kill();
                }
            }
            catch (Exception)
            {
                // already exiting
            }
        }
    }
}
