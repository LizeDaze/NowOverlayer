using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;

namespace NowOverlayer
{
    // While a replay video is made, one frame stands for exactly 1/fps of a second however long it takes to draw.
    // Unity does that for Time.time (captureDeltaTime) but not for its "unscaled" and "realtime" clocks, which our
    // overlay, key viewers and the game's planets use. Those five properties are redirected to the video's clock for
    // as long as it runs: the first bytes of each are replaced by a jump, and put back afterwards.
    public static unsafe class ReplayClock
    {
        [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr at, UIntPtr size, uint protect, out uint old);
        [DllImport("kernel32.dll")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr at, UIntPtr size);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();

        private const int Len = 12; // mov rax, target; jmp rax

        private class Hook
        {
            public IntPtr At;
            public byte[] Old;
        }

        private static readonly List<Hook> Hooks = new List<Hook>();
        private static double _now;
        private static float _delta;

        public static bool On { get; private set; }

        public static void Set(double now, float delta)
        {
            _now = now;
            _delta = delta;
        }

        [MethodImpl(MethodImplOptions.NoInlining)] private static float NowF() => (float)_now;
        [MethodImpl(MethodImplOptions.NoInlining)] private static double NowD() => _now;
        [MethodImpl(MethodImplOptions.NoInlining)] private static float DeltaF() => _delta;

        public static bool Install()
        {
            if (On) return true;
            if (IntPtr.Size != 8) return false;
            try
            {
                Redirect("unscaledTime", nameof(NowF));
                Redirect("unscaledTimeAsDouble", nameof(NowD));
                Redirect("unscaledDeltaTime", nameof(DeltaF));
                Redirect("realtimeSinceStartup", nameof(NowF));
                Redirect("realtimeSinceStartupAsDouble", nameof(NowD));
                On = true;
                double keep = _now;
                _now = 1234.5;
                bool works = Time.unscaledTimeAsDouble == 1234.5 && Time.unscaledTime == 1234.5f && Time.realtimeSinceStartup == 1234.5f;
                _now = keep;
                if (works) return true;
                Main.Log("Video clock: the redirect has no effect here");
            }
            catch (Exception e)
            {
                Main.LogError("Video clock failed", e);
            }
            Remove();
            return false;
        }

        private static void Redirect(string property, string to)
        {
            MethodInfo from = typeof(Time).GetProperty(property, BindingFlags.Static | BindingFlags.Public)?.GetGetMethod();
            MethodInfo target = typeof(ReplayClock).GetMethod(to, BindingFlags.Static | BindingFlags.NonPublic);
            if (from == null) return;
            RuntimeHelpers.PrepareMethod(target.MethodHandle);
            IntPtr a = from.MethodHandle.GetFunctionPointer(), b = target.MethodHandle.GetFunctionPointer();
            var old = new byte[Len];
            Marshal.Copy(a, old, 0, Len);
            var jump = new byte[Len];
            jump[0] = 0x48;
            jump[1] = 0xB8;
            BitConverter.GetBytes(b.ToInt64()).CopyTo(jump, 2);
            jump[10] = 0xFF;
            jump[11] = 0xE0;
            Hooks.Add(new Hook { At = a, Old = old });
            Put(a, jump);
        }

        private static void Put(IntPtr at, byte[] code)
        {
            if (!VirtualProtect(at, (UIntPtr)(uint)Len, 0x40, out uint was)) throw new InvalidOperationException("VirtualProtect");
            Marshal.Copy(code, 0, at, Len);
            VirtualProtect(at, (UIntPtr)(uint)Len, was, out _);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)(uint)Len);
        }

        public static void Remove()
        {
            for (int i = Hooks.Count - 1; i >= 0; i--)
            {
                try
                {
                    Put(Hooks[i].At, Hooks[i].Old);
                }
                catch (Exception e)
                {
                    Main.LogError("Video clock restore failed", e);
                }
            }
            Hooks.Clear();
            On = false;
        }
    }
}
