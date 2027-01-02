using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace NowOverlayer
{
    // Writes an MP4 (H.264 or HEVC + AAC) with Windows' own Media Foundation: no ffmpeg needed. Pictures are handed over
    // as Direct3D 11 textures and never leave the graphics card: the card's own encoder (NVIDIA / AMD / Intel) reads
    // them there. Without such an encoder Windows falls back to its software one. Knows nothing about Unity.
    public sealed unsafe class VideoWriter : IDisposable
    {
        [DllImport("mfplat.dll")] private static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out IntPtr attrs, int size);
        [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IntPtr type);
        [DllImport("mfplat.dll")] private static extern int MFCreateSample(out IntPtr sample);
        [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(int max, out IntPtr buffer);
        [DllImport("mfplat.dll")] private static extern int MFCreateDXGIDeviceManager(out int token, out IntPtr manager);
        [DllImport("mfplat.dll")] private static extern int MFCreateVideoSampleAllocatorEx(ref Guid riid, out IntPtr allocator);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] private static extern int MFCreateSinkWriterFromURL(string url, IntPtr stream, IntPtr attrs, out IntPtr writer);
        [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, int model);

        private static Guid G(string s) => new Guid(s);
        private static Guid Fcc(uint v) => new Guid((int)v, 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71);

        private static readonly Guid
            MajorType = G("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), SubType = G("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
            Bitrate = G("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Interlace = G("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"),
            FrameSize = G("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = G("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"),
            PixelAspect = G("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Profile = G("ad76a80b-2d5c-4e0b-b375-64e520137036"),
            YuvMatrix = G("3e23d450-2c75-4d25-a00e-b91670d12327"), NominalRange = G("c21b8ee5-b956-4071-8daf-325edf5cab11"),
            Primaries = G("dbfbe4d7-0740-4ee0-8192-850ab0e21935"), Transfer = G("5fb0fce9-be5c-4935-a811-ec838f8eed93"),
            Stride = G("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"), Independent = G("c9173739-5e56-461c-b713-46fb995cb95f"),
            Channels = G("37e48bf5-645e-4c5b-89de-ada9e29b696a"), SampleRate = G("5faeeae7-0290-4c31-9e8a-c534f68d9dba"),
            ByteRate = G("1aab75c8-cfef-451c-ab95-ac034b8e1731"), BlockAlign = G("322de230-9eeb-43bd-ab7a-ff412251541d"),
            BitsPerSample = G("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"),
            Hardware = G("a634a91c-822b-41b9-a494-4de4643612b0"), D3DManager = G("ec822da2-e1e9-4b29-a0d8-563c719f5269"),
            BindFlags = G("eacf97ad-065c-4408-bee3-fdcbfd128be2"),
            RateControl = G("1c0608e9-370c-4710-8a58-cb6181c42423"), MeanBitrate = G("f7222374-2144-4815-b550-a37f8e12ee52"),
            QualityVsSpeed = G("98332df8-03cd-476b-89fa-3f9e442dec9f"), GopSize = G("95f31b26-95a4-41aa-9303-246a7fc6eef1"),
            IidAllocatorEx = G("545b3a48-3283-4f62-866f-a62d8f598f9f"), IidDxgiBuffer = G("e7174cfa-1c9e-48b1-8866-626226bfc258"),
            IidTexture2D = G("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), IidMultithread = G("9B7E4E00-342C-4106-A19F-4F2704F689F0");

        // ---- COM through the vtable: works the same on .NET and on the game's Mono ----

        private static void* Fn(IntPtr o, int slot) => (*(void***)o)[slot];

        private static int Release(ref IntPtr o)
        {
            if (o == IntPtr.Zero) return 0;
            IntPtr p = o;
            o = IntPtr.Zero;
            return Marshal.Release(p);
        }

        private static void Check(int hr, string what)
        {
            if (hr < 0) throw new InvalidOperationException(what + " (0x" + hr.ToString("X8") + ")");
        }

        private static void Set(IntPtr a, Guid k, uint v) =>
            Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)Fn(a, 21))(a, &k, v), "SetUINT32");

        private static void Set(IntPtr a, Guid k, uint hi, uint lo) =>
            Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)Fn(a, 22))(a, &k, ((ulong)hi << 32) | lo), "SetUINT64");

        private static void Set(IntPtr a, Guid k, Guid v) =>
            Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Fn(a, 24))(a, &k, &v), "SetGUID");

        private static void SetObject(IntPtr a, Guid k, IntPtr v) =>
            Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr, int>)Fn(a, 27))(a, &k, v), "SetUnknown");

        // ---- the file ----

        private readonly int _w, _h, _fps, _rate;
        private IntPtr _writer, _manager, _allocator, _context;
        private int _video, _audio;
        private long _audioFrames;
        // sound (main thread) and pictures (render thread) go in side by side: the encoder makes the one that is ahead
        // wait for the other, so they must not wait for each other here. Only closing needs the writer for itself.
        private readonly System.Threading.ReaderWriterLockSlim _lock = new System.Threading.ReaderWriterLockSlim(System.Threading.LockRecursionPolicy.SupportsRecursion);

        public readonly string Path;

        // The native device a texture belongs to (caller releases it).
        public static IntPtr DeviceOf(IntPtr texture)
        {
            IntPtr dev;
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)Fn(texture, 3))(texture, &dev);
            return dev;
        }

        // device: the Direct3D 11 device the pictures come from; zero = pictures come from memory (WriteMemory).
        // audioRate must be 44100 or 48000 (stereo, 16-bit).
        public VideoWriter(string path, int w, int h, int fps, int bitrate, bool hevc, int audioRate, IntPtr device, bool hardware = true)
        {
            Path = path;
            _w = w;
            _h = h;
            _fps = fps;
            _rate = audioRate;
            Exception error = null;
            // Media Foundation wants a COM thread of its own kind; the game's threads are left alone
            var t = new Thread(() =>
            {
                try
                {
                    CoInitializeEx(IntPtr.Zero, 0);
                    Open(bitrate, hevc, device, hardware);
                }
                catch (Exception e)
                {
                    error = e;
                    Dispose();
                }
            }) { IsBackground = true, Name = "NowOverlayer.VideoOpen" };
            t.Start();
            t.Join();
            if (error != null) throw error;
        }

        private void Open(int bitrate, bool hevc, IntPtr device, bool hardware)
        {
            Check(MFStartup(0x00020070, 0), "MFStartup");
            Check(MFCreateAttributes(out IntPtr at, 4), "MFCreateAttributes");
            IntPtr vt = IntPtr.Zero, vi = IntPtr.Zero, au = IntPtr.Zero, ai = IntPtr.Zero, enc = IntPtr.Zero;
            try
            {
                Set(at, Hardware, hardware ? 1u : 0u);
                if (device != IntPtr.Zero)
                {
                    // the encoder's threads use the same device as the game
                    Guid iid = IidMultithread;
                    if (Marshal.QueryInterface(device, ref iid, out IntPtr mt) >= 0)
                    {
                        ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Fn(mt, 5))(mt, 1);
                        Marshal.Release(mt);
                    }
                    Check(MFCreateDXGIDeviceManager(out int token, out _manager), "MFCreateDXGIDeviceManager");
                    Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int>)Fn(_manager, 7))(_manager, device, token), "ResetDevice");
                    SetObject(at, D3DManager, _manager);
                    IntPtr ctx;
                    ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)Fn(device, 40))(device, &ctx);
                    _context = ctx;
                }
                Check(MFCreateSinkWriterFromURL(Path, IntPtr.Zero, at, out _writer), "MFCreateSinkWriterFromURL");

                Check(MFCreateMediaType(out vt), "MFCreateMediaType");
                Set(vt, MajorType, Fcc(0x73646976));
                Set(vt, SubType, Fcc(hevc ? 0x43564548u : 0x34363248u));
                Set(vt, Bitrate, (uint)bitrate);
                if (!hevc) Set(vt, Profile, 100); // High
                VideoShape(vt);
                int s;
                Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int*, int>)Fn(_writer, 3))(_writer, vt, &s), "AddStream video");
                _video = s;

                Check(MFCreateMediaType(out vi), "MFCreateMediaType");
                Set(vi, MajorType, Fcc(0x73646976));
                Set(vi, SubType, Fcc(0x15)); // ARGB32: its textures are B8G8R8A8, what the copy below needs
                VideoShape(vi);
                Set(vi, NominalRange, 1); // 0..255
                Set(vi, Independent, 1);
                Set(vi, Stride, (uint)(_w * 4));
                Check(MFCreateAttributes(out enc, 4), "MFCreateAttributes");
                Set(enc, RateControl, 2); // variable, no hard ceiling
                Set(enc, MeanBitrate, (uint)bitrate);
                Set(enc, GopSize, (uint)(_fps * 2));
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, IntPtr, int>)Fn(_writer, 4))(_writer, _video, vi, enc);
                if (hr < 0) hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, IntPtr, int>)Fn(_writer, 4))(_writer, _video, vi, IntPtr.Zero);
                Check(hr, "SetInputMediaType video");

                Check(MFCreateMediaType(out au), "MFCreateMediaType");
                Set(au, MajorType, Fcc(0x73647561));
                Set(au, SubType, Fcc(0x1610)); // AAC
                Set(au, BitsPerSample, 16);
                Set(au, SampleRate, (uint)_rate);
                Set(au, Channels, 2);
                Set(au, ByteRate, 24000); // 192 kbit/s, the most this encoder does
                Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int*, int>)Fn(_writer, 3))(_writer, au, &s), "AddStream audio");
                _audio = s;
                Check(MFCreateMediaType(out ai), "MFCreateMediaType");
                Set(ai, MajorType, Fcc(0x73647561));
                Set(ai, SubType, Fcc(1)); // PCM
                Set(ai, BitsPerSample, 16);
                Set(ai, SampleRate, (uint)_rate);
                Set(ai, Channels, 2);
                Set(ai, BlockAlign, 4);
                Set(ai, ByteRate, (uint)(_rate * 4));
                Check(((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, IntPtr, int>)Fn(_writer, 4))(_writer, _audio, ai, IntPtr.Zero), "SetInputMediaType audio");

                if (device != IntPtr.Zero)
                {
                    Guid iid = IidAllocatorEx;
                    Check(MFCreateVideoSampleAllocatorEx(ref iid, out _allocator), "MFCreateVideoSampleAllocatorEx");
                    Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Fn(_allocator, 3))(_allocator, _manager), "SetDirectXManager");
                    Check(MFCreateAttributes(out IntPtr aa, 1), "MFCreateAttributes");
                    Set(aa, BindFlags, 0x28); // render target + shader resource
                    hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, int, IntPtr, IntPtr, int>)Fn(_allocator, 7))(_allocator, 4, 12, aa, vi);
                    Marshal.Release(aa);
                    Check(hr, "InitializeSampleAllocatorEx");
                }
                Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(_writer, 5))(_writer), "BeginWriting");
            }
            finally
            {
                Release(ref at);
                Release(ref vt);
                Release(ref vi);
                Release(ref au);
                Release(ref ai);
                Release(ref enc);
            }
        }

        private void VideoShape(IntPtr t)
        {
            Set(t, FrameSize, (uint)_w, (uint)_h);
            Set(t, FrameRate, (uint)_fps, 1);
            Set(t, PixelAspect, 1, 1);
            Set(t, Interlace, 2); // progressive
            Set(t, YuvMatrix, 1);  // BT.709
            Set(t, Primaries, 2);  // BT.709
            Set(t, Transfer, 5);   // BT.709
        }

        // Copies the picture (BGRA, top row first, same size) on the graphics card and queues it. Call it on the thread
        // that owns the device's immediate context (Unity's render thread). Waits while the encoder is behind.
        public void WriteTexture(IntPtr texture, long frame)
        {
            IntPtr sample = IntPtr.Zero, buffer = IntPtr.Zero, dxgi = IntPtr.Zero, tex = IntPtr.Zero;
            try
            {
                for (int i = 0; ; i++)
                {
                    int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Fn(_allocator, 6))(_allocator, &sample);
                    if (hr >= 0) break;
                    if (hr != unchecked((int)0xC00D4A3E) || i > 10000) Check(hr, "AllocateSample"); // all in use: wait for the encoder
                    Thread.Sleep(1);
                }
                Check(((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Fn(sample, 40))(sample, 0, &buffer), "GetBufferByIndex");
                Guid iid = IidDxgiBuffer;
                Check(Marshal.QueryInterface(buffer, ref iid, out dxgi), "IMFDXGIBuffer");
                iid = IidTexture2D;
                int sub;
                Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Fn(dxgi, 3))(dxgi, &iid, &tex), "GetResource");
                Check(((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Fn(dxgi, 4))(dxgi, &sub), "GetSubresourceIndex");
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int, int, int, IntPtr, int, IntPtr, void>)Fn(_context, 46))(_context, tex, sub, 0, 0, 0, texture, 0, IntPtr.Zero);
                Check(((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Fn(buffer, 6))(buffer, _w * _h * 4), "SetCurrentLength");
                WriteVideo(sample, frame);
            }
            finally
            {
                Release(ref tex);
                Release(ref dxgi);
                Release(ref buffer);
                Release(ref sample);
            }
        }

        // The same from memory: BGRA, top row first, tightly packed.
        public void WriteMemory(IntPtr bgra, long frame)
        {
            int size = _w * _h * 4;
            Check(MFCreateMemoryBuffer(size, out IntPtr buffer), "MFCreateMemoryBuffer");
            IntPtr sample = IntPtr.Zero;
            try
            {
                Fill(buffer, (byte*)bgra, size);
                Check(MFCreateSample(out sample), "MFCreateSample");
                Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Fn(sample, 42))(sample, buffer), "AddBuffer");
                WriteVideo(sample, frame);
            }
            finally
            {
                Release(ref sample);
                Release(ref buffer);
            }
        }

        private static void Fill(IntPtr buffer, byte* from, int size)
        {
            byte* p;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, int*, int*, int>)Fn(buffer, 3))(buffer, &p, null, null), "Lock");
            Buffer.MemoryCopy(from, p, size, size);
            ((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(buffer, 4))(buffer);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Fn(buffer, 6))(buffer, size), "SetCurrentLength");
        }

        private void WriteVideo(IntPtr sample, long frame)
        {
            long a = frame * 10000000L / _fps, b = (frame + 1) * 10000000L / _fps;
            Write(sample, _video, a, b - a);
        }

        private void Write(IntPtr sample, int stream, long time, long duration)
        {
            Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Fn(sample, 36))(sample, time), "SetSampleTime");
            Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Fn(sample, 38))(sample, duration), "SetSampleDuration");
            _lock.EnterReadLock();
            try
            {
                if (_writer == IntPtr.Zero) return;
                Check(((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, int>)Fn(_writer, 6))(_writer, stream, sample), "WriteSample");
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }

        // Interleaved stereo; frames = samples per channel. Any thread.
        public void WriteAudio(short[] pcm, int frames)
        {
            if (frames <= 0) return;
            Check(MFCreateMemoryBuffer(frames * 4, out IntPtr buffer), "MFCreateMemoryBuffer");
            IntPtr sample = IntPtr.Zero;
            try
            {
                fixed (short* p = pcm) Fill(buffer, (byte*)p, frames * 4);
                Check(MFCreateSample(out sample), "MFCreateSample");
                Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Fn(sample, 42))(sample, buffer), "AddBuffer");
                long a = _audioFrames * 10000000L / _rate;
                _audioFrames += frames;
                Write(sample, _audio, a, _audioFrames * 10000000L / _rate - a);
            }
            finally
            {
                Release(ref sample);
                Release(ref buffer);
            }
        }

        // Waits for the encoder and completes the file (not on the game's main thread: it can take a moment).
        public void Finish()
        {
            CoInitializeEx(IntPtr.Zero, 0);
            _lock.EnterWriteLock();
            try
            {
                if (_writer == IntPtr.Zero) return;
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(_writer, 11))(_writer);
                Dispose();
                Check(hr, "Finalize");
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }

        public void Dispose()
        {
            _lock.EnterWriteLock();
            try
            {
                Release(ref _writer);
                Release(ref _allocator);
                Release(ref _manager);
                Release(ref _context);
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }
    }
}
