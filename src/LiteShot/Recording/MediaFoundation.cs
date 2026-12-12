using System.Runtime.InteropServices;

namespace LiteShot.Recording;

/// <summary>
/// The few Media Foundation calls the recorder needs, made straight through each COM object's vtable: Windows' own H.264
/// encoder and MP4 writer, nothing downloaded or bundled. Slot numbers follow the interface order in the Windows SDK
/// (mfobjects.h, mfreadwrite.h); 0–2 are IUnknown's.
/// </summary>
internal static unsafe class MF
{
    const uint MfVersion = 0x00020070;

    public static readonly Guid MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static readonly Guid MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static readonly Guid MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    public static readonly Guid MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    public static readonly Guid MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    public static readonly Guid MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    public static readonly Guid MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    public static readonly Guid MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    public static readonly Guid MT_MPEG2_PROFILE = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    public static readonly Guid READWRITE_ENABLE_HARDWARE_TRANSFORMS = new("a634a91c-822b-41b9-a494-4de4643612b0");
    public static readonly Guid SOURCE_READER_ENABLE_VIDEO_PROCESSING = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    public static readonly Guid TRANSCODE_CONTAINERTYPE = new("150ff23f-4abc-478b-ac4f-e1916fba1cca");
    public static readonly Guid TranscodeContainerType_MPEG4 = new("dc6cd05d-b9d0-40ef-bd35-fa622c1ab28a");
    public static readonly Guid MediaType_Video = new("73646976-0000-0010-8000-00aa00389b71");
    public static readonly Guid VideoFormat_H264 = new("34363248-0000-0010-8000-00aa00389b71");
    public static readonly Guid VideoFormat_RGB32 = new("00000016-0000-0010-8000-00aa00389b71");
    static readonly Guid IID_IMF2DBuffer = new("7dc9d5f9-9ed9-44ec-9bbf-0600bb589fbb");

    [DllImport("mfplat.dll")] static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfplat.dll")] static extern int MFCreateAttributes(out IntPtr attributes, uint initialSize);
    [DllImport("mfplat.dll")] static extern int MFCreateMemoryBuffer(uint maxLength, out IntPtr buffer);
    [DllImport("mfplat.dll")] static extern int MFCreateSample(out IntPtr sample);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes, out IntPtr writer);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IntPtr reader);
    [DllImport("ole32.dll")] static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    static int started;

    /// <summary>Starts Media Foundation once for the process (it stays up; MFShutdown would break a later recording).</summary>
    public static void Startup()
    {
        // The calling thread needs COM; a thread that already chose an apartment keeps it.
        CoInitializeEx(IntPtr.Zero, 0 /* COINIT_MULTITHREADED */);
        if (Interlocked.Exchange(ref started, 1) == 1) return;
        int hr = MFStartup(MfVersion, 0);
        if (hr < 0) { started = 0; Fail(hr, "Starting Media Foundation"); }
    }

    public static void Check(int hr, string what) { if (hr < 0) Fail(hr, what); }

    static void Fail(int hr, string what) => throw new COMException($"{what} failed (0x{hr:X8}).", hr);

    public static void Release(ref IntPtr p)
    {
        if (p != IntPtr.Zero) Marshal.Release(p);
        p = IntPtr.Zero;
    }

    static void* Slot(IntPtr obj, int index) => (*(void***)obj)[index];

    // ── IMFAttributes (also the base of IMFMediaType and IMFSample) ──

    public static IntPtr CreateAttributes()
    {
        Check(MFCreateAttributes(out var a, 4), "MFCreateAttributes");
        return a;
    }

    public static IntPtr CreateMediaType()
    {
        Check(MFCreateMediaType(out var t), "MFCreateMediaType");
        return t;
    }

    public static void SetUInt32(IntPtr a, Guid key, uint value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)Slot(a, 21))(a, &key, value), "SetUINT32");

    public static void SetUInt64(IntPtr a, Guid key, ulong value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)Slot(a, 22))(a, &key, value), "SetUINT64");

    public static void SetGuid(IntPtr a, Guid key, Guid value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Slot(a, 24))(a, &key, &value), "SetGUID");

    public static bool TryGetUInt32(IntPtr a, Guid key, out uint value)
    {
        uint v = 0;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint*, int>)Slot(a, 7))(a, &key, &v);
        value = v;
        return hr >= 0;
    }

    public static ulong GetUInt64(IntPtr a, Guid key)
    {
        ulong v = 0;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong*, int>)Slot(a, 8))(a, &key, &v), "GetUINT64");
        return v;
    }

    // ── IMFSample ──

    public static IntPtr CreateSample()
    {
        Check(MFCreateSample(out var s), "MFCreateSample");
        return s;
    }

    public static void SetSampleTime(IntPtr s, long time) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Slot(s, 36))(s, time), "SetSampleTime");

    public static void SetSampleDuration(IntPtr s, long duration) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Slot(s, 38))(s, duration), "SetSampleDuration");

    public static IntPtr GetBufferByIndex(IntPtr s, uint index)
    {
        IntPtr b;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(s, 40))(s, index, &b), "GetBufferByIndex");
        return b;
    }

    public static IntPtr ConvertToContiguousBuffer(IntPtr s)
    {
        IntPtr b;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(s, 41))(s, &b), "ConvertToContiguousBuffer");
        return b;
    }

    public static void AddBuffer(IntPtr s, IntPtr buffer) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(s, 42))(s, buffer), "AddBuffer");

    // ── IMFMediaBuffer, IMF2DBuffer ──

    public static IntPtr CreateMemoryBuffer(int length)
    {
        Check(MFCreateMemoryBuffer((uint)length, out var b), "MFCreateMemoryBuffer");
        return b;
    }

    public static byte* Lock(IntPtr b, out int maxLength, out int currentLength)
    {
        byte* data;
        uint max, current;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)Slot(b, 3))(b, &data, &max, &current), "Lock");
        maxLength = (int)max;
        currentLength = (int)current;
        return data;
    }

    public static void Unlock(IntPtr b) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(b, 4))(b);

    public static void SetCurrentLength(IntPtr b, int length) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Slot(b, 6))(b, (uint)length), "SetCurrentLength");

    /// <summary>The buffer's first row and the step to the next (negative for bottom-up), or false if it isn't a 2-D buffer.</summary>
    public static bool TryLock2D(IntPtr b, out IntPtr buffer2D, out byte* scan0, out int pitch)
    {
        var iid = IID_IMF2DBuffer;
        scan0 = null;
        pitch = 0;
        if (Marshal.QueryInterface(b, ref iid, out buffer2D) < 0 || buffer2D == IntPtr.Zero) return false;
        byte* s;
        int p;
        if (((delegate* unmanaged[Stdcall]<IntPtr, byte**, int*, int>)Slot(buffer2D, 3))(buffer2D, &s, &p) < 0)
        {
            Release(ref buffer2D);
            return false;
        }
        scan0 = s;
        pitch = p;
        return true;
    }

    public static void Unlock2D(ref IntPtr buffer2D)
    {
        ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(buffer2D, 4))(buffer2D);
        Release(ref buffer2D);
    }

    // ── IMFSinkWriter ──

    public static IntPtr CreateSinkWriter(string path, IntPtr attributes)
    {
        Check(MFCreateSinkWriterFromURL(path, IntPtr.Zero, attributes, out var w), "MFCreateSinkWriterFromURL");
        return w;
    }

    public static uint AddStream(IntPtr w, IntPtr type)
    {
        uint index;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, int>)Slot(w, 3))(w, type, &index), "AddStream");
        return index;
    }

    public static void SetInputMediaType(IntPtr w, uint stream, IntPtr type) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Slot(w, 4))(w, stream, type, IntPtr.Zero), "SetInputMediaType");

    public static void BeginWriting(IntPtr w) => Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(w, 5))(w), "BeginWriting");

    public static void WriteSample(IntPtr w, uint stream, IntPtr sample) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int>)Slot(w, 6))(w, stream, sample), "WriteSample");

    public static void FinalizeWriter(IntPtr w) => Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(w, 11))(w), "Finalize");

    // ── IMFSourceReader ──

    public const uint FirstVideoStream = 0xFFFFFFFC, AllStreams = 0xFFFFFFFE;
    public const uint ReaderEndOfStream = 0x2, ReaderCurrentMediaTypeChanged = 0x20;

    public static IntPtr CreateSourceReader(string path, IntPtr attributes)
    {
        Check(MFCreateSourceReaderFromURL(path, attributes, out var r), "MFCreateSourceReaderFromURL");
        return r;
    }

    public static void SetStreamSelection(IntPtr r, uint stream, bool selected) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, int, int>)Slot(r, 4))(r, stream, selected ? 1 : 0), "SetStreamSelection");

    public static IntPtr GetCurrentMediaType(IntPtr r, uint stream)
    {
        IntPtr t;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(r, 6))(r, stream, &t), "GetCurrentMediaType");
        return t;
    }

    public static void SetCurrentMediaType(IntPtr r, uint stream, IntPtr type) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, uint*, IntPtr, int>)Slot(r, 7))(r, stream, null, type), "SetCurrentMediaType");

    public static IntPtr ReadSample(IntPtr r, uint stream, out uint flags, out long time)
    {
        uint actual, f;
        long t;
        IntPtr sample;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)Slot(r, 9))(r, stream, 0, &actual, &f, &t, &sample), "ReadSample");
        flags = f;
        time = t;
        return sample;
    }
}

/// <summary>
/// Writes 32-bit frames (top-down rows) to an H.264 MP4 with Windows' sink writer. It tries a hardware encoder first and
/// falls back to Microsoft's software one. Frames are only ever held in memory before they reach the encoder.
/// </summary>
internal sealed unsafe class Mp4Writer : IDisposable
{
    readonly int width, height;
    IntPtr writer;
    uint stream;
    long lastTime = -1;
    bool finished;

    public Mp4Writer(string path, int width, int height, int fps)
    {
        if (width % 2 != 0 || height % 2 != 0) throw new ArgumentException("H.264 needs an even width and height.");
        this.width = width;
        this.height = height;
        MF.Startup();
        try { Open(path, fps, hardware: true); }
        catch
        {
            MF.Release(ref writer);
            try { File.Delete(path); } catch { /* the software encoder writes it again */ }
            Open(path, fps, hardware: false);
        }
    }

    /// <summary>Bits per second: about 0.2 bit per pixel per frame, enough for crisp screen text.</summary>
    public static uint Bitrate(int width, int height, int fps) =>
        (uint)Math.Clamp((long)width * height * fps / 5, 1_000_000, 40_000_000);

    void Open(string path, int fps, bool hardware)
    {
        IntPtr attributes = MF.CreateAttributes(), output = IntPtr.Zero, input = IntPtr.Zero;
        try
        {
            MF.SetUInt32(attributes, MF.READWRITE_ENABLE_HARDWARE_TRANSFORMS, hardware ? 1u : 0u);
            MF.SetGuid(attributes, MF.TRANSCODE_CONTAINERTYPE, MF.TranscodeContainerType_MPEG4);
            writer = MF.CreateSinkWriter(path, attributes);

            ulong size = (ulong)width << 32 | (uint)height, rate = (ulong)fps << 32 | 1, square = 1UL << 32 | 1;
            output = MF.CreateMediaType();
            MF.SetGuid(output, MF.MT_MAJOR_TYPE, MF.MediaType_Video);
            MF.SetGuid(output, MF.MT_SUBTYPE, MF.VideoFormat_H264);
            MF.SetUInt32(output, MF.MT_AVG_BITRATE, Bitrate(width, height, fps));
            MF.SetUInt32(output, MF.MT_INTERLACE_MODE, 2 /* progressive */);
            MF.SetUInt32(output, MF.MT_MPEG2_PROFILE, 100 /* High */);
            MF.SetUInt64(output, MF.MT_FRAME_SIZE, size);
            MF.SetUInt64(output, MF.MT_FRAME_RATE, rate);
            MF.SetUInt64(output, MF.MT_PIXEL_ASPECT_RATIO, square);
            stream = MF.AddStream(writer, output);

            input = MF.CreateMediaType();
            MF.SetGuid(input, MF.MT_MAJOR_TYPE, MF.MediaType_Video);
            MF.SetGuid(input, MF.MT_SUBTYPE, MF.VideoFormat_RGB32);
            MF.SetUInt32(input, MF.MT_INTERLACE_MODE, 2);
            MF.SetUInt32(input, MF.MT_DEFAULT_STRIDE, (uint)(width * 4));   // positive: the first row is the top
            MF.SetUInt64(input, MF.MT_FRAME_SIZE, size);
            MF.SetUInt64(input, MF.MT_FRAME_RATE, rate);
            MF.SetUInt64(input, MF.MT_PIXEL_ASPECT_RATIO, square);
            MF.SetInputMediaType(writer, stream, input);
            MF.BeginWriting(writer);
        }
        finally
        {
            MF.Release(ref input);
            MF.Release(ref output);
            MF.Release(ref attributes);
        }
    }

    /// <summary>Encodes one frame shown from <paramref name="time"/> (100 ns units since the start) for <paramref name="duration"/>.</summary>
    public void Write(ReadOnlySpan<byte> bgra, int stride, long time, long duration)
    {
        if (finished) throw new InvalidOperationException("The recording is already finished.");
        time = Math.Max(time, lastTime + 1);
        lastTime = time;
        int row = width * 4, length = row * height;
        IntPtr buffer = MF.CreateMemoryBuffer(length), sample = IntPtr.Zero;
        try
        {
            byte* dest = MF.Lock(buffer, out _, out _);
            try
            {
                for (int y = 0; y < height; y++)
                    bgra.Slice(y * stride, row).CopyTo(new Span<byte>(dest + y * row, row));
            }
            finally { MF.Unlock(buffer); }
            MF.SetCurrentLength(buffer, length);
            sample = MF.CreateSample();
            MF.AddBuffer(sample, buffer);
            MF.SetSampleTime(sample, time);
            MF.SetSampleDuration(sample, Math.Max(1, duration));
            MF.WriteSample(writer, stream, sample);
        }
        finally
        {
            MF.Release(ref sample);
            MF.Release(ref buffer);
        }
    }

    /// <summary>Flushes the encoder and writes the MP4's index. Without this the file won't play.</summary>
    public void Finish()
    {
        if (finished) return;
        finished = true;
        MF.FinalizeWriter(writer);
    }

    public void Dispose()
    {
        if (!finished && lastTime >= 0)
        {
            try { Finish(); } catch { /* the file is incomplete either way */ }
        }
        finished = true;
        MF.Release(ref writer);
    }
}

/// <summary>Decodes a video back into 32-bit frames (for checks: did the blur make it into the file?).</summary>
internal sealed unsafe class Mp4Reader : IDisposable
{
    IntPtr reader;
    public int Width { get; private set; }
    public int Height { get; private set; }
    int defaultStride;

    public Mp4Reader(string path)
    {
        MF.Startup();
        IntPtr attributes = MF.CreateAttributes(), type = IntPtr.Zero;
        try
        {
            MF.SetUInt32(attributes, MF.SOURCE_READER_ENABLE_VIDEO_PROCESSING, 1);
            reader = MF.CreateSourceReader(path, attributes);
            MF.SetStreamSelection(reader, MF.AllStreams, false);
            MF.SetStreamSelection(reader, MF.FirstVideoStream, true);
            type = MF.CreateMediaType();
            MF.SetGuid(type, MF.MT_MAJOR_TYPE, MF.MediaType_Video);
            MF.SetGuid(type, MF.MT_SUBTYPE, MF.VideoFormat_RGB32);
            MF.SetCurrentMediaType(reader, MF.FirstVideoStream, type);
        }
        finally
        {
            MF.Release(ref type);
            MF.Release(ref attributes);
        }
        ReadFormat();
    }

    void ReadFormat()
    {
        IntPtr current = MF.GetCurrentMediaType(reader, MF.FirstVideoStream);
        try
        {
            ulong size = MF.GetUInt64(current, MF.MT_FRAME_SIZE);
            Width = (int)(size >> 32);
            Height = (int)(size & 0xFFFFFFFF);
            defaultStride = MF.TryGetUInt32(current, MF.MT_DEFAULT_STRIDE, out uint s) ? unchecked((int)s) : Width * 4;
        }
        finally { MF.Release(ref current); }
    }

    /// <summary>The next frame and its time (100 ns units), or null at the end.</summary>
    public Bitmap? Next(out long time)
    {
        while (true)
        {
            IntPtr sample = MF.ReadSample(reader, MF.FirstVideoStream, out uint flags, out time);
            if ((flags & MF.ReaderCurrentMediaTypeChanged) != 0) ReadFormat();
            if (sample == IntPtr.Zero)
            {
                if ((flags & MF.ReaderEndOfStream) != 0) return null;
                continue;
            }
            try { return ToBitmap(sample); }
            finally { MF.Release(ref sample); }
        }
    }

    Bitmap ToBitmap(IntPtr sample)
    {
        var bitmap = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, Width, Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, bitmap.PixelFormat);
        IntPtr buffer = MF.GetBufferByIndex(sample, 0);
        try
        {
            int row = Width * 4;
            if (MF.TryLock2D(buffer, out var buffer2D, out byte* scan0, out int pitch))
            {
                try
                {
                    for (int y = 0; y < Height; y++)
                        new ReadOnlySpan<byte>(scan0 + (long)y * pitch, row).CopyTo(new Span<byte>((byte*)data.Scan0 + y * data.Stride, row));
                }
                finally { MF.Unlock2D(ref buffer2D); }
            }
            else
            {
                MF.Release(ref buffer);
                buffer = MF.ConvertToContiguousBuffer(sample);
                byte* bytes = MF.Lock(buffer, out _, out _);
                try
                {
                    int stride = Math.Abs(defaultStride);
                    for (int y = 0; y < Height; y++)
                    {
                        int source = defaultStride < 0 ? (Height - 1 - y) * stride : y * stride;
                        new ReadOnlySpan<byte>(bytes + source, row).CopyTo(new Span<byte>((byte*)data.Scan0 + y * data.Stride, row));
                    }
                }
                finally { MF.Unlock(buffer); }
            }
        }
        finally
        {
            MF.Release(ref buffer);
            bitmap.UnlockBits(data);
        }
        return bitmap;
    }

    public void Dispose() => MF.Release(ref reader);
}
