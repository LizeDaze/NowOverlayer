using System;
using System.Diagnostics;
using UnityEngine;

namespace NowOverlayer
{
    // Small update card at the top right, sliding in like a Toss notification: "새 업데이트가 있습니다" while the new
    // version downloads, then it is applied to the running game (HotSwap) as soon as no level is being played, and the
    // new version says it is in. A restart button is shown only when the live update is not possible.
    // Releases are looked up every two minutes, also during a level (one small request). During a level it shows for a few seconds and slides away, and comes
    // back when the level is over; never over the editor. × hides it until the next new version.
    public class UpdateNotice : MonoBehaviour
    {
        private const float CheckEvery = 2f * 60f; // GitHub allows 60 lookups an hour
        private const float InPlaySeconds = 5f;
        private const float ShowBeforeSwap = 2f, DoneSeconds = 7f;
        private const float W = 380f, H = 92f, Margin = 28f;

        private string _done;      // just updated to this version
        private float _idleFor;

        private float _nextCheck; // set in Start: the clock already runs when the mod is loaded mid-game
        private string _dismissed, _seen;
        private float _seenAt = -100f;
        private float _a;     // 0 hidden .. 1 in place
        private bool _target;
        private float _moveT = 1f;
        private float _from;
        private GUIStyle _title, _sub, _go, _close, _icon;

        private string Tag => Updater.Ready ?? Updater.Found ?? _done;

        private void Start()
        {
            useGUILayout = false; // OnGUI draws with GUI only: skip the layout pass
            _nextCheck = Time.unscaledTime + CheckEvery;
            _done = HotSwap.TakeDone();
        }

        private void Update()
        {
            if (Time.unscaledTime >= _nextCheck)
            {
                _nextCheck = Time.unscaledTime + CheckEvery;
                if (Updater.Ready == null) Updater.Check(false);
            }

            string state = Tag == null ? null : (Updater.Ready != null ? "ready " : Updater.Found != null ? "found " : "done ") + Tag;
            if (state != _seen)
            {
                _seen = state;
                _seenAt = Time.unscaledTime;
            }
            bool playing = Overlay.Instance && Overlay.Instance.Playing;
            bool want = Tag != null && _dismissed != Tag && !OverlayEditor.Active &&
                        (!playing || Time.unscaledTime - _seenAt < InPlaySeconds);
            if (Updater.Ready == null && Updater.Found == null && Time.unscaledTime - _seenAt > DoneSeconds) want = false;

            // applied once the card has been up for a moment and nothing is going on
            _idleFor = Updater.Ready != null && HotSwap.Can(Updater.Ready) && HotSwap.Idle ? _idleFor + Time.unscaledDeltaTime : 0f;
            if (_idleFor >= ShowBeforeSwap)
            {
                _idleFor = 0f;
                HotSwap.Begin(Updater.Ready);
                return;
            }
            if (want != _target)
            {
                _target = want;
                _from = _a;
                _moveT = 0f;
            }
            if (_moveT < 1f)
            {
                _moveT = Mathf.Min(1f, _moveT + Time.unscaledDeltaTime / (_target ? 0.55f : 0.3f));
                _a = _target ? Mathf.LerpUnclamped(_from, 1f, BackOut(_moveT)) : Mathf.Lerp(_from, 0f, _moveT * _moveT);
            }
        }

        // ease-out with a small overshoot: the card slides past its spot and settles back
        private static float BackOut(float t)
        {
            const float c = 1.5f;
            t -= 1f;
            return 1f + (c + 1f) * t * t * t + c * t * t;
        }

        private void OnGUI()
        {
            if (_a <= 0.001f || Tag == null || Overlay.HidingForSnapshot || ReplayExport.Active) return;
            Ui.Init();
            InitStyles();
            GUI.depth = -2000;

            // laid out at 1080p, scaled to the window
            float s = Mathf.Clamp(Screen.height / 1080f, 0.6f, 2.5f);
            float sw = Screen.width / s;
            Matrix4x4 old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            Color tint = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(_a * 1.6f));

            // top right, sliding in from past the right edge
            float x = sw - Margin - W + (1f - _a) * (W + Margin + 20f);
            var card = new Rect(x, Margin, W, H);
            GUI.Box(card, GUIContent.none, Ui.Card);
            bool ready = Updater.Ready != null, live = ready && HotSwap.Can(Updater.Ready);
            bool done = !ready && Updater.Found == null, restart = ready && !live;
            if (Event.current.type == EventType.Repaint)
            {
                Ui.DrawRect(new Rect(card.x, card.y + 16f, 3f, H - 32f), Ui.Accent); // red side tick
            }

            // icon: a red circle with an arrow, pulsing while it downloads
            var icon = new Rect(card.x + 20f, card.y + (H - 40f) / 2f, 40f, 40f);
            float pulse = done || restart ? 1f : 0.65f + 0.35f * Mathf.Sin(Time.unscaledTime * 5f);
            Color ic = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, ic.a * pulse);
            GUI.Label(icon, done ? "✓" : "↓", _icon);
            GUI.color = ic;

            float tx = icon.xMax + 14f, tw = card.xMax - tx - (restart ? 112f : 44f);
            GUI.Label(new Rect(tx, card.y + 20f, tw, 26f), done ? Loc.T("업데이트 완료") : Loc.T("새 업데이트가 있습니다"), _title);
            GUI.Label(new Rect(tx, card.y + 48f, tw, 22f), "v" + Tag + (
                done ? Loc.T(" · 바로 적용됐어요") :
                restart ? Loc.T(" · 재시작하면 적용돼요") :
                !live ? Loc.T(" 받는 중…") :
                HotSwap.Idle ? Loc.T(" 적용하는 중…") : Loc.T(" · 레벨에서 나가면 바로 적용돼요")), _sub);

            if (restart && GUI.Button(new Rect(card.xMax - 116f, card.y + (H - 38f) / 2f, 76f, 38f), Loc.T("재시작"), _go)) Restart();
            if (GUI.Button(new Rect(card.xMax - 36f, card.y + 8f, 28f, 28f), "×", _close)) _dismissed = Tag;

            GUI.color = tint;
            GUI.matrix = old;
        }

        private void InitStyles()
        {
            if (_title != null) return;
            _title = new GUIStyle(Ui.Body) { fontSize = 18, fontStyle = FontStyle.Normal, clipping = TextClipping.Clip };
            _title.normal.textColor = Ui.TextColor;
            _sub = new GUIStyle(Ui.Sub) { fontSize = 14, clipping = TextClipping.Clip };
            _go = new GUIStyle(Ui.Primary) { fontSize = 15, fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleCenter };
            _close = new GUIStyle(Ui.Ghost) { fontSize = 16, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 2) };
            _icon = new GUIStyle(Ui.AccentBox) { fontSize = 20, fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleCenter };
            _icon.normal.textColor = Color.white;
        }

        // Save, start a hidden helper that waits for this process to end and launches the game again, then quit.
        // A Steam install goes through Steam (steam://rungameid) so the game starts the way it normally does.
        private static void Restart()
        {
            try
            {
                Main.Settings.Save(Main.Mod);
                PlayCount.Save();
            }
            catch (Exception e)
            {
                Main.LogError("Save before restart failed", e);
            }
            try
            {
                Process me = Process.GetCurrentProcess();
                string exe = me.MainModule.FileName;
                string target = exe.IndexOf("steamapps", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "steam://rungameid/977950"
                    : exe;
                string cmd = "Wait-Process -Id " + me.Id + " -ErrorAction SilentlyContinue; Start-Process '" + target.Replace("'", "''") + "'";
                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -WindowStyle Hidden -Command \"" + cmd + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
            }
            catch (Exception e)
            {
                Main.LogError("Restart helper failed", e);
                Overlay.Instance?.ShowToast(Loc.T("자동 재시작 실패 · 게임을 직접 다시 켜 주세요"));
                return;
            }
            Application.Quit();
        }
    }
}
