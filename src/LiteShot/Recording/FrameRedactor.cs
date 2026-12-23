using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using LiteShot.Core;
using LiteShot.Overlay;

namespace LiteShot.Recording;

/// <summary>
/// Burns a <see cref="RedactionPlan"/> into a frame's pixels, then draws the pointer. Text gets the same blur as in
/// screenshots (about a block per letter), faces their keyframe's Shield blur, and unchecked areas a much heavier one.
/// One per recording: it keeps a scratch copy of the frame between calls.
/// </summary>
internal sealed class FrameRedactor
{
    /// <summary>Block size for unchecked areas: bigger than any ordinary screen text, so none of it survives.</summary>
    public const int UnsureBlock = 20;

    readonly Size size;
    readonly byte[] original;

    public FrameRedactor(Size size)
    {
        this.size = size;
        original = new byte[size.Width * size.Height * 4];
    }

    public void Apply(byte[] pixels, RedactionPlan plan, PointerMark? pointer)
    {
        int w = size.Width, h = size.Height, stride = w * 4;
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var frame = new Bitmap(w, h, stride, PixelFormat.Format32bppRgb, pin.AddrOfPinnedObject());
            if (!plan.IsEmpty) Redact(frame, pixels, plan);
            if (pointer is { } p) DrawPointer(frame, p);
        }
        finally { pin.Free(); }
    }

    void Redact(Bitmap frame, byte[] pixels, RedactionPlan plan)
    {
        int w = size.Width, h = size.Height, stride = w * 4;
        Buffer.BlockCopy(pixels, 0, original, 0, w * h * 4);
        var pinOriginal = GCHandle.Alloc(original, GCHandleType.Pinned);
        try
        {
            using var source = new Bitmap(w, h, stride, PixelFormat.Format32bppRgb, pinOriginal.AddrOfPinnedObject());
            if (plan.Everything)
            {
                using var g = Graphics.FromImage(frame);
                Cover(g, source, new Rectangle(0, 0, w, h), Math.Max(UnsureBlock, Math.Min(w, h) / 30));
                return;
            }
            // Text first, then faces, then unchecked areas last: they're the heaviest blur, so nothing lighter is drawn over them.
            if (plan.Text.Count > 0)
            {
                using var g = Graphics.FromImage(frame);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                foreach (var r in plan.Text) Text(g, source, r);
            }
            foreach (var face in plan.Faces)
                if (face.Patch != null) Blend(face.Patch, face.Moved, face.Rows, pixels);
            if (plan.Unsure.Count > 0 || plan.Cut.Count > 0)
            {
                using var g = Graphics.FromImage(frame);
                foreach (var r in plan.Unsure.Concat(plan.Cut)) Cover(g, source, r, UnsureBlock);
            }
        }
        finally { pinOriginal.Free(); }
    }

    /// <summary>
    /// A face's Shield blur (source-over, straight alpha, as <see cref="ShieldBlur.Blend"/>), drawn <paramref name="dy"/>
    /// pixels lower than it was made, for a face that scrolled; whatever falls outside the frame is left out, and so are
    /// the patch's rows <paramref name="rows"/> leaves out (where something else now covers that part of the face).
    /// </summary>
    void Blend(ShieldPatch patch, int dy, bool[]? rows, byte[] bgra)
    {
        var a = patch.Area;
        int stride = size.Width * 4;
        for (int y = 0; y < a.Height; y++)
        {
            int fy = a.Y + y + dy;
            if (fy < 0 || fy >= size.Height) continue;
            if (rows != null && (y >= rows.Length || !rows[y])) continue;
            for (int x = 0; x < a.Width; x++)
            {
                int fx = a.X + x;
                if (fx < 0 || fx >= size.Width) continue;
                int p = (y * a.Width + x) * 4, o = fy * stride + fx * 4;
                int alpha = patch.Pixels[p + 3];
                if (alpha == 0) continue;
                for (int ch = 0; ch < 3; ch++) bgra[o + ch] = (byte)((patch.Pixels[p + ch] * alpha + bgra[o + ch] * (255 - alpha) + 127) / 255);
            }
        }
    }

    /// <summary>The blur screenshots use for text: blocks about a third of the line's height, rounded corners.</summary>
    static void Text(Graphics g, Bitmap source, Rectangle area)
    {
        var r = Rectangle.Intersect(area, new Rectangle(Point.Empty, source.Size));
        if (r.Width < 2 || r.Height < 2) return;
        // Sized for the whole line, also when only part of it is in the frame: a sliver blurred for its own height keeps
        // the shapes of its letters.
        float size = Math.Max(3, area.Height * 0.32f);
        using var blurred = BlurShape.Build(source, r, Math.Max(2, (int)MathF.Round(size)));
        var state = g.Save();
        using (var outline = Ui.RoundRect(r, Math.Min(Math.Min(r.Width, r.Height) / 2f, Math.Max(3, size)))) g.SetClip(outline, CombineMode.Intersect);
        g.DrawImage(blurred, r.X, r.Y, r.Width, r.Height);
        g.Restore(state);
    }

    /// <summary>A heavy blur filling the whole rectangle, square corners and all.</summary>
    static void Cover(Graphics g, Bitmap source, Rectangle area, int block)
    {
        var r = Rectangle.Intersect(area, new Rectangle(Point.Empty, source.Size));
        if (r.Width < 1 || r.Height < 1) return;
        using var blurred = BlurShape.Build(source, r, block);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(blurred, r.X, r.Y, r.Width, r.Height);
        g.CompositingMode = CompositingMode.SourceOver;
    }

    static void DrawPointer(Bitmap frame, PointerMark p)
    {
        using var g = Graphics.FromImage(frame);
        var hdc = g.GetHdc();
        try { Native.DrawIconEx(hdc, p.Location.X, p.Location.Y, p.Cursor, 0, 0, 0, IntPtr.Zero, 3 /* DI_NORMAL */); }
        finally { g.ReleaseHdc(hdc); }
    }
}
