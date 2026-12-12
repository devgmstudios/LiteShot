using System.Runtime.InteropServices;

namespace LiteShot.Recording;

/// <summary>The mouse pointer in one frame: which cursor, and where its top-left corner goes (frame pixels).</summary>
internal readonly record struct PointerMark(IntPtr Cursor, Point Location);

/// <summary>Where the recorder's frames come from: the screen, or a synthetic animation in the checks.</summary>
internal interface IFrameSource : IDisposable
{
    /// <summary>The frame size; even, as H.264 needs.</summary>
    Size Size { get; }

    /// <summary>
    /// Writes the current picture into <paramref name="bgra"/> as top-down rows of Size.Width × 4 bytes, without the
    /// pointer: the pointer is drawn after the privacy blur, so moving the mouse doesn't count as the screen changing.
    /// </summary>
    void Grab(byte[] bgra, out PointerMark? pointer);
}

/// <summary>
/// Grabs an area of the screen (physical pixels) with GDI, as screenshots do. Areas bigger than 4K are scaled down
/// to fit, so Windows' H.264 encoders accept them.
/// </summary>
internal sealed class ScreenFrameSource : IFrameSource
{
    const int MaxWidth = 3840, MaxHeight = 2160;

    readonly Rectangle area;
    readonly IntPtr screenDc, memoryDc, dib, oldBitmap, bits;
    readonly bool scaled;
    readonly Dictionary<IntPtr, Point> hotspots = new();

    public Size Size { get; }
    public Rectangle Area => area;

    public ScreenFrameSource(Rectangle screenArea)
    {
        area = screenArea;
        float scale = Math.Min(1f, Math.Min((float)MaxWidth / area.Width, (float)MaxHeight / area.Height));
        int w = Math.Max(2, (int)(area.Width * scale) & ~1), h = Math.Max(2, (int)(area.Height * scale) & ~1);
        Size = new Size(w, h);
        scaled = scale < 1f;

        screenDc = GetDC(IntPtr.Zero);
        memoryDc = CreateCompatibleDC(screenDc);
        var info = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = w,
            biHeight = -h,   // top-down
            biPlanes = 1,
            biBitCount = 32,
        };
        dib = CreateDIBSection(screenDc, ref info, 0, out bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero)
        {
            DeleteDC(memoryDc);
            ReleaseDC(IntPtr.Zero, screenDc);
            throw new InvalidOperationException("Couldn't set up screen capture for recording.");
        }
        oldBitmap = SelectObject(memoryDc, dib);
        if (scaled) SetStretchBltMode(memoryDc, 4 /* HALFTONE */);
    }

    public void Grab(byte[] bgra, out PointerMark? pointer)
    {
        int w = Size.Width, h = Size.Height;
        // CAPTUREBLT is left out as in screenshots: it makes the pointer flicker on some PCs.
        bool ok = scaled
            ? StretchBlt(memoryDc, 0, 0, w, h, screenDc, area.X, area.Y, area.Width, area.Height, SRCCOPY)
            : BitBlt(memoryDc, 0, 0, w, h, screenDc, area.X, area.Y, SRCCOPY);
        GdiFlush();
        if (ok) Marshal.Copy(bits, bgra, 0, w * h * 4);
        else Array.Clear(bgra, 0, w * h * 4);   // the secure desktop (UAC) can't be read: record black, not stale pixels
        pointer = Pointer();
    }

    PointerMark? Pointer()
    {
        var ci = new Native.CURSORINFO { cbSize = Marshal.SizeOf<Native.CURSORINFO>() };
        if (!Native.GetCursorInfo(ref ci) || (ci.flags & 1) == 0 || ci.hCursor == IntPtr.Zero) return null;
        if (!hotspots.TryGetValue(ci.hCursor, out var hot))
        {
            if (Native.GetIconInfo(ci.hCursor, out var ii))
            {
                hot = new Point(ii.xHotspot, ii.yHotspot);
                if (ii.hbmMask != IntPtr.Zero) Native.DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) Native.DeleteObject(ii.hbmColor);
            }
            hotspots[ci.hCursor] = hot;
        }
        float sx = (float)Size.Width / area.Width, sy = (float)Size.Height / area.Height;
        var at = new Point((int)((ci.ptScreenPos.X - hot.X - area.X) * sx), (int)((ci.ptScreenPos.Y - hot.Y - area.Y) * sy));
        // Only when it's over the area (or partly).
        if (at.X > Size.Width || at.Y > Size.Height || at.X < -64 || at.Y < -64) return null;
        return new PointerMark(ci.hCursor, at);
    }

    public void Dispose()
    {
        SelectObject(memoryDc, oldBitmap);
        DeleteObject(dib);
        DeleteDC(memoryDc);
        ReleaseDC(IntPtr.Zero, screenDc);
    }

    const int SRCCOPY = 0x00CC0020;

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, int rop);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
}
