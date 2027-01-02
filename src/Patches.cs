using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MonsterLove.StateMachine;

namespace NowOverlayer
{
    // Same hook points as JipperResourcePack (Main.cs / Combo.cs) for r149+.
    public static class Patches
    {
        public static void Apply(Harmony harmony)
        {
            foreach (Type t in typeof(Patches).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
            {
                try
                {
                    harmony.CreateClassProcessor(t).Patch();
                }
                catch (Exception e)
                {
                    Main.LogError("Patch failed: " + t.Name, e);
                }
            }
        }

        private static IEnumerable<MethodBase> All(Type type, string name) =>
            AccessTools.GetDeclaredMethods(type).Where(m => m.Name == name);

        // While the overlay editor is open the game reads no input: no hits (async key queue emptied, not
        // replayed later), no Esc / shortcuts in the level or the level editor.
        [HarmonyPatch]
        private static class EditorInput
        {
            private static IEnumerable<MethodBase> TargetMethods() =>
                All(typeof(scrController), "Update").Concat(All(typeof(scnEditor), "Update"));

            private static bool Prefix() => !EditorScene.Blocking;
        }

        [HarmonyPatch(typeof(scrController), "UpdateInput")]
        private static class EditorAsyncInput
        {
            private static bool Prefix()
            {
                if (!EditorScene.Blocking) return true;
                AsyncInputManager.ClearKeys();
                return false;
            }
        }

        [HarmonyPatch(typeof(scnGame), "Play")]
        private static class GameStart
        {
            // a replay video starts at the replay's tile (the new scene has forgotten it by now)
            private static void Prefix(ref int seqID)
            {
                if (ReplayExport.StartTile >= 0) GCS.checkpointNum = seqID = ReplayExport.StartTile;
            }

            private static void Postfix(int seqID)
            {
                if (!GCS.practiceMode) Overlay.Instance?.Show(seqID);
            }
        }

        [HarmonyPatch(typeof(scrPressToStart), "ShowText")]
        private static class EditorOrPracticeStart
        {
            private static void Postfix()
            {
                if (GCS.practiceMode || !scnGame.instance)
                {
                    Overlay.Instance?.Show(scrController.instance.currentSeqID);
                }
            }
        }

        [HarmonyPatch(typeof(StateBehaviour), "ChangeState", typeof(Enum))]
        private static class StateChange
        {
            private static void Postfix(Enum newState)
            {
                if (!(newState is States s)) return;
                if (s == States.Fail2) Overlay.Instance?.Death();
                else if (s == States.Won) Overlay.Instance?.Clear();
            }
        }

        [HarmonyPatch]
        private static class GameStop
        {
            private static IEnumerable<MethodBase> TargetMethods() =>
                All(typeof(scrUIController), "WipeToBlack")
                    .Concat(All(typeof(scnEditor), "ResetScene"))
                    .Concat(All(typeof(scrController), "StartLoadingScene"))
                    .Concat(Loader());

            // since v3.4.0 leaving and restarting a level go straight to the scene loader (absent in older builds)
            private static IEnumerable<MethodBase> Loader()
            {
                Type t = AccessTools.TypeByName("scrLoader");
                return t == null ? Enumerable.Empty<MethodBase>() : All(t, "LoadSceneWithTransition").Concat(All(t, "LoadScene"));
            }

            private static void Postfix() => Overlay.Instance?.Hide();
        }

        private static bool TimingAvailable()
        {
            if (RDC.auto) return false;
            scrFloor f = scrController.instance ? scrController.instance.currFloor : null;
            return !f || !f.nextfloor || !f.nextfloor.auto;
        }

        // The game has judged hits in GetHitMarginInDeg / GetHitMarginInSec, then for a while in one GetHitMargin,
        // then in the first two again. Each patch below only applies when its method exists. 180 degrees = one beat.
        [HarmonyPatch]
        private static class TimingDeg
        {
            private static MethodBase TargetMethod() => AccessTools.Method(typeof(scrMisc), "GetHitMarginInDeg");

            private static bool Prepare() => TargetMethod() != null;

            private static void Postfix(float hitAngle, float refAngle, bool clockwise, float floorBpm, float conductorPitch)
            {
                if (!TimingAvailable()) return;
                float deg = (hitAngle - refAngle) * (clockwise ? 1f : -1f) * 57.29578f;
                Overlay.Instance?.OnTiming(deg / 180f / floorBpm / conductorPitch * 60000f);
            }
        }

        [HarmonyPatch]
        private static class TimingSec
        {
            private static MethodBase TargetMethod() => AccessTools.Method(typeof(scrMisc), "GetHitMarginInSec");

            private static bool Prepare() => TargetMethod() != null;

            private static void Postfix(double timeDiff)
            {
                if (TimingAvailable()) Overlay.Instance?.OnTiming((float)timeDiff * 1000f);
            }
        }

        [HarmonyPatch]
        private static class Timing
        {
            private static MethodBase TargetMethod() => AccessTools.Method(typeof(scrMisc), "GetHitMargin");

            private static bool Prepare() => TargetMethod() != null;

            private static void Postfix(float hitangle, float refangle, bool isCW, float bpmTimesSpeed, float conductorPitch)
            {
                if (!TimingAvailable()) return;
                float deg = (hitangle - refangle) * (isCW ? 1f : -1f) * 57.29578f;
                Overlay.Instance?.OnTiming(deg / 180f / bpmTimesSpeed / conductorPitch * 60000f);
            }
        }

        // ---- replays (Replay.cs) ----

        // Records player one's hits; during playback lets only the replay's own hits through.
        [HarmonyPatch(typeof(scrPlayer), "Hit")]
        private static class ReplayHit
        {
            // Hit(long? hitTick, bool isAuto) now, Hit(bool isAuto) on the older branch: read the arguments by position
            private static bool Prefix(scrPlayer __instance, object[] __args)
            {
                long? tick = __args.Length > 1 ? __args[0] as long? : null;
                bool isAuto = __args.Length > 0 && __args[__args.Length - 1] is bool b && b;
                return Replay.OnHit(__instance, tick, isAuto);
            }
        }

        // Fires the next recorded hits after the game's own per-frame player update.
        [HarmonyPatch]
        private static class ReplayDrive
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                foreach (string name in new[] { "PlayerControl_Update", "Countdown_Update", "Checkpoint_Update" })
                {
                    MethodBase m = AccessTools.Method(typeof(scrController), name);
                    if (m != null) yield return m;
                }
            }

            private static void Postfix(scrController __instance) => Replay.Drive(__instance);
        }

        // ---- replay videos (ReplayExport.cs) ----

        // The game times key presses by the time of day; in a video that time follows the video's clock too.
        [HarmonyPatch(typeof(AsyncInputUtils), "UpdateOffsetTime")]
        private static class ExportInputClock
        {
            private static bool Prefix() => !ReplayExport.InputClock();
        }

        // ... and so do the keys the replay presses: they carry the real time they were sent at.
        [HarmonyPatch(typeof(scrController), "ProcessKeyInputs")]
        private static class ExportKeyTime
        {
            private static void Prefix(ref long eventTick)
            {
                if (ReplayExport.Active) eventTick = 0L; // = this frame's time
            }
        }

        // The song's clock moves by exactly one video frame per frame.
        [HarmonyPatch(typeof(scrConductor), "Update")]
        private static class ExportClock
        {
            private static void Prefix(scrConductor __instance, ref double ___lastReportedPlayheadPosition, ref double ___previousFrameTime) =>
                ReplayExport.Conductor(__instance, ref ___lastReportedPlayheadPosition, ref ___previousFrameTime);
        }

        // "press any key to start"
        [HarmonyPatch(typeof(scrPlayerManager), "AnyValidInputWasTriggered")]
        private static class ExportStart
        {
            private static void Postfix(ref bool __result)
            {
                if (ReplayExport.Active) __result = ReplayExport.PressStart;
            }
        }

        [HarmonyPatch(typeof(scrController), "TogglePauseGame")]
        private static class ExportPause
        {
            private static bool Prefix(scrController __instance, ref bool __result)
            {
                if (!ReplayExport.Active) return true;
                __result = __instance.paused;
                return false;
            }
        }

        // A streamed song can't keep up with a video made faster than real time: load it whole.
        [HarmonyPatch(typeof(AudioManager), "FindOrLoadAudioClipExternal")]
        private static class ExportSong
        {
            private static void Prefix(ref bool mp3Streaming, ref bool stream)
            {
                if (ReplayExport.Active) mp3Streaming = stream = false;
            }
        }

        // While recorded hits are still to come, misses are the replay's to decide.
        [HarmonyPatch(typeof(scrPlanet), "MarkFail")]
        private static class ReplayMiss
        {
            private static bool Prefix(ref scrMissIndicator __result)
            {
                if (!Replay.SuppressMiss) return true;
                __result = null;
                return false;
            }
        }

        // Same as Overlayer's HudVisibilityPatch: the game's level caption is a scrHUDText with isTitle; while an
        // overlay item shows the song (곡 정보, or {Title}/{Artist} in a custom text) keep its graphic off.
        [HarmonyPatch(typeof(scrHUDText), "Update")]
        private static class GameTitle
        {
            private static readonly HashSet<UnityEngine.UI.Graphic> Hidden = new HashSet<UnityEngine.UI.Graphic>();

            private static void Postfix(scrHUDText __instance)
            {
                if (!__instance.isTitle || !__instance.TryGetComponent(out UnityEngine.UI.Graphic g)) return;
                if (Overlay.ShowsSong)
                {
                    g.enabled = false;
                    Hidden.Add(g);
                }
                else if (Hidden.Remove(g) && g)
                {
                    g.enabled = true; // the switch was turned off: give the caption back
                }
            }
        }

        // The game sets its own Rich Presence ("Playing a custom level") from the same process, which hides ours.
        // While ours is on, clear the game's once and skip its updates; turning ours off lets the game set it again.
        [HarmonyPatch(typeof(DiscordController), "UpdatePresence")]
        private static class GamePresence
        {
            private static readonly FieldInfo SdkField = AccessTools.Field(typeof(DiscordController), "discord");
            private static bool _cleared;

            private static bool Prefix(DiscordController __instance)
            {
                Settings s = Main.Settings;
                if (!s.DiscordEnabled || !s.DiscordReplaceGame)
                {
                    _cleared = false;
                    return true;
                }
                if (!_cleared)
                {
                    _cleared = true;
                    try
                    {
                        // the Discord SDK wrapper lives in its own assembly, so go through reflection;
                        // the callback must be a real delegate (the SDK invokes it from native code)
                        object sdk = SdkField?.GetValue(__instance);
                        object am = sdk?.GetType().GetMethod("GetActivityManager")?.Invoke(sdk, null);
                        MethodInfo clear = am?.GetType().GetMethod("ClearActivity");
                        if (clear != null)
                        {
                            Type handler = clear.GetParameters()[0].ParameterType;
                            Type result = handler.GetMethod("Invoke").GetParameters()[0].ParameterType;
                            Delegate noop = System.Linq.Expressions.Expression.Lambda(handler, System.Linq.Expressions.Expression.Empty(),
                                System.Linq.Expressions.Expression.Parameter(result)).Compile();
                            clear.Invoke(am, new object[] { noop });
                        }
                    }
                    catch (Exception e)
                    {
                        Main.LogError("Clearing the game's Discord status failed", e);
                    }
                }
                DiscordController.shouldUpdatePresence = false;
                return false;
            }
        }

        // Called when our Discord setting changes, so the game's presence comes back (or is cleared) right away.
        public static void RefreshGamePresence() => DiscordController.shouldUpdatePresence = true;

        // feeds our 입력 계기판 copies with the numbers the game gives its own meter (also when that one is off)
        [HarmonyPatch(typeof(scrController), "UpdateHitErrorMeter")]
        private static class HitMeter
        {
            private static void Postfix(scrFloor __0, scrPlayer __1, scrPlanet __2)
            {
                try
                {
                    HitMeterView.Feed(__0, __1, __2);
                }
                catch (Exception e)
                {
                    Main.LogError("Hit meter feed failed", e);
                }
            }
        }

        [HarmonyPatch(typeof(scrMarginTracker), "AddHit")]
        private static class Hit
        {
            private static void Postfix(scrMarginTracker __instance, HitMargin hit)
            {
                var trackers = scrMistakesManager.marginTrackers;
                if (trackers != null && trackers.Length > 0 && trackers[0] != __instance) return;
                Overlay.Instance?.OnHit(hit);
            }
        }
    }
}
