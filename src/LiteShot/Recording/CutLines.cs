using System.Drawing.Imaging;

namespace LiteShot.Recording;

/// <summary>
/// A line cut off by an edge, padded a little, and the part of the frame on its side of that edge: wherever a scroll moves
/// it, its blur stays in there (off a header that stays put).
/// </summary>
internal sealed record CutLine(Rectangle Area, Rectangle Within);

/// <summary>
/// Lines of text cut off by an edge: the top or bottom of the frame, or a bar across it that the page scrolls under (a
/// fixed header or footer). A person reads what's left of such a line easily; OCR often can't (it drops the letters whose
/// tops are cut, the @ first), so what it says about the line can't be trusted. Recording blurs them all: they're half
/// out of sight already, and while a page scrolls each one is only there for a moment.
/// </summary>
internal static class CutLines
{
    /// <summary>A pixel this far from its row's background is ink.</summary>
    const int Contrast = 40;
    /// <summary>An edge across the frame: this share of a row's pixels differ sharply from the row next to it.</summary>
    const float EdgeShare = 0.5f;
    /// <summary>A cut line ends within this many rows of its edge; ink that goes on is a picture, not a line of text.</summary>
    const int MaxHeight = 64;
    /// <summary>Ink this close together (pixels across) is one line.</summary>
    const int Join = 24;

    /// <summary>The cut lines in a frame, in frame pixels.</summary>
    public static List<CutLine> Find(Bitmap frame)
    {
        int w = frame.Width, h = frame.Height;
        var luma = Luma(frame);
        var found = new List<CutLine>();
        void Add(List<Rectangle> lines, Rectangle within) { foreach (var r in lines) found.Add(new CutLine(r, within)); }
        // The frame's own top and bottom, then every edge across it, each looked at from both sides.
        var all = new Rectangle(0, 0, w, h);
        Add(Side(luma, w, h, 0, 1), all);
        Add(Side(luma, w, h, h - 1, -1), all);
        for (int y = 1; y < h; y++)
        {
            int differ = 0;
            for (int x = 0, a = (y - 1) * w, b = y * w; x < w; x++)
                if (Math.Abs(luma[a + x] - luma[b + x]) > Contrast) differ++;
            if (differ < w * EdgeShare) continue;
            Add(Side(luma, w, h, y, 1), Rectangle.FromLTRB(0, y, w, h));
            Add(Side(luma, w, h, y - 1, -1), Rectangle.FromLTRB(0, 0, w, y));
        }
        return found;
    }

    /// <summary>
    /// Lines of text that start at row <paramref name="first"/> (just past an edge) and go on in direction
    /// <paramref name="step"/>: ink in the first rows, ending in a clear row before <see cref="MaxHeight"/>.
    /// </summary>
    static List<Rectangle> Side(byte[] luma, int w, int h, int first, int step)
    {
        var found = new List<Rectangle>();
        var background = new Dictionary<int, int>();
        int Back(int y) => background.TryGetValue(y, out int b) ? b : background[y] = Median(luma, w, y);
        bool Ink(int x, int y) => Math.Abs(luma[y * w + x] - Back(y)) > Contrast;

        // Letters the edge cuts have ink in the row right next to it; a line that ends a pixel short of it is whole.
        var touching = new bool[w];
        bool any = false;
        for (int x = 0; x < w; x++)
            if (Ink(x, first)) { touching[x] = true; any = true; }
        if (!any) return found;

        for (int x = 0; x < w;)
        {
            if (!touching[x]) { x++; continue; }
            // A stretch of touching ink, joined over gaps up to a word space: a sliver of a line shows only the tops of its
            // tall letters, far apart.
            int x0 = x, x1 = x;
            for (int gap = 0; x < w && gap <= Join; x++)
                if (touching[x]) { x1 = x; gap = 0; } else gap++;
            // Away from the edge until a row with no ink over the stretch: that's where the line ends.
            int rows = 0;
            bool ends = false;
            for (int k = 0; k < MaxHeight; k++)
            {
                int y = first + k * step;
                if (y < 0 || y >= h) { ends = true; break; }
                bool inked = false;
                for (int xx = Math.Max(0, x0 - 4); xx <= Math.Min(w - 1, x1 + 4) && !inked; xx++) inked = Ink(xx, y);
                if (!inked) { ends = true; break; }
                rows++;
            }
            if (!ends || rows < 3) continue;
            int top = step > 0 ? first : first - rows + 1;
            // The whole line, not just the letters that reach the edge: ink along the band, over the same gaps or its height.
            int left = x0, right = x1, space = Math.Max(Join, rows);
            bool InkAt(int xx)
            {
                for (int y = top; y < top + rows; y++) if (Ink(xx, y)) return true;
                return false;
            }
            for (int xx = x0 - 1, gap = 0; xx >= 0 && gap <= space; xx--) if (InkAt(xx)) { left = xx; gap = 0; } else gap++;
            for (int xx = x1 + 1, gap = 0; xx < w && gap <= space; xx++) if (InkAt(xx)) { right = xx; gap = 0; } else gap++;
            // …and as deep as any of it goes: a descender away from the letters that reach the edge ("y" in "Avery").
            for (int y = first + rows * step; rows < MaxHeight && y >= 0 && y < h; y += step, rows++)
            {
                bool inked = false;
                for (int xx = left; xx <= right && !inked; xx++) inked = Ink(xx, y);
                if (!inked) break;
            }
            if (step < 0) top = first - rows + 1;
            if (right - left + 1 < Math.Max(16, rows)) continue;   // a scrollbar's end, a lone mark
            var line = Rectangle.FromLTRB(left - 4, top - 2, right + 5, top + rows + 2);
            found.Add(Rectangle.Intersect(line, new Rectangle(0, 0, w, h)));
            x = Math.Max(x, right + 1);
        }
        return found;
    }

    static int Median(byte[] luma, int w, int y)
    {
        var counts = new int[256];
        int n = 0;
        for (int x = 0, o = y * w; x < w; x += 2, n++) counts[luma[o + x]]++;
        for (int v = 0, seen = 0; v < 256; v++)
            if ((seen += counts[v]) * 2 >= n) return v;
        return 255;
    }

    static unsafe byte[] Luma(Bitmap frame)
    {
        int w = frame.Width, h = frame.Height;
        var luma = new byte[w * h];
        var data = frame.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            Parallel.For(0, h, y =>
            {
                byte* p = (byte*)data.Scan0 + (long)y * data.Stride;
                for (int x = 0, o = y * w; x < w; x++, p += 4)
                    luma[o + x] = (byte)((p[0] * 29 + p[1] * 150 + p[2] * 77) >> 8);
            });
        }
        finally { frame.UnlockBits(data); }
        return luma;
    }
}
