using System.Drawing.Imaging;

namespace LiteShot;

/// <summary>
/// A second look at the text Windows OCR passed over. OCR now and then leaves out a word it can plainly see, most often
/// small underlined link text such as an email address in a list, and sometimes reads one in two pieces or only in part.
/// A page keeps the capture's pixels and the rows of text OCR read: <see cref="Unread"/> finds stretches of text in those
/// rows that no word covers, <see cref="ReadAgainAsync"/> reads them again, cleaned up (dark text on white, underlines
/// taken out, a margin around each, all at one text size) in one more OCR call, and <see cref="RunAround"/> gives the
/// unbroken run of characters some words sit in, so an address is blurred whole even when only part of it was read.
/// </summary>
internal sealed class SecondLook
{
    /// <summary>One row of text as OCR read it: the band its letters sit in and the words read there, left to right.</summary>
    internal sealed class Row
    {
        public float Top, Bottom, Height;
        public readonly List<OcrWord> Words = new();
        internal bool[]? ink;
    }

    // Brightness steps between a letter and what's behind it before a column counts as having writing in it.
    const int InkContrast = 40;
    // Text heights (pixels) the second look reads each stretch at: OCR misses differ from size to size, so it reads
    // each twice. And the most stretches it reads per capture.
    static readonly int[] ReadHeights = { 30, 22 };
    const int MaxStretches = 48;

    /// <summary>Test hook: each page the second look hands to OCR (grey, one byte a pixel), with its size.</summary>
    internal static Action<byte[], int, int>? Pages;

    readonly byte[] luma;
    readonly int width, height;
    public readonly List<Row> Rows;

    SecondLook(byte[] luma, int width, int height, List<Row> rows) { this.luma = luma; this.width = width; this.height = height; Rows = rows; }

    /// <summary>Takes the capture's brightness, pixel by pixel, and groups OCR's lines into rows on the screen.</summary>
    public static unsafe SecondLook Of(Bitmap image, IReadOnlyList<IReadOnlyList<OcrWord>> lines)
    {
        int w = image.Width, h = image.Height;
        var luma = new byte[w * h];
        var data = image.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            nint scan = data.Scan0;
            int stride = data.Stride;
            Parallel.For(0, h, y =>
            {
                byte* p = (byte*)scan + y * stride;
                for (int x = 0, o = y * w; x < w; x++, p += 4) luma[o + x] = (byte)((p[0] * 29 + p[1] * 150 + p[2] * 77) >> 8);
            });
        }
        finally { image.UnlockBits(data); }
        return new SecondLook(luma, w, h, RowsOf(lines));
    }

    /// <summary>
    /// OCR's lines put together into rows: lines side by side at the same height with letters of about the same size are
    /// one row (OCR often splits a row of a table or list into several lines). Dots and other tiny marks don't count
    /// toward a row's letter height.
    /// </summary>
    static List<Row> RowsOf(IReadOnlyList<IReadOnlyList<OcrWord>> lines)
    {
        var rows = new List<Row>();
        foreach (var line in lines)
        {
            if (line.Count == 0) continue;
            float tallest = line.Max(w => w.Bounds.Height);
            var letters = line.Where(w => w.Bounds.Height >= tallest * 0.45f).ToList();
            float top = Median(letters.Select(w => w.Bounds.Top)), bottom = Median(letters.Select(w => w.Bounds.Bottom));
            float size = bottom - top;
            if (size < 4) continue;
            var row = rows.FirstOrDefault(r => Math.Min(r.Bottom, bottom) - Math.Max(r.Top, top) >= 0.5f * Math.Min(r.Height, size)
                && Math.Max(r.Height, size) <= 1.6f * Math.Min(r.Height, size));
            if (row == null) rows.Add(row = new Row { Top = top, Bottom = bottom, Height = size });
            else
            {
                row.Top = Math.Min(row.Top, top);
                row.Bottom = Math.Max(row.Bottom, bottom);
                row.Height = Math.Max(row.Height, size);
            }
            row.Words.AddRange(line);
        }
        foreach (var row in rows) row.Words.Sort((a, b) => a.Bounds.X.CompareTo(b.Bounds.X));
        return rows;
    }

    static float Median(IEnumerable<float> values)
    {
        var v = values.OrderBy(x => x).ToList();
        return v.Count == 0 ? 0 : v[v.Count / 2];
    }

    /// <summary>The row whose band holds most of <paramref name="box"/>, if any holds at least half of it.</summary>
    public int RowOf(RectangleF box)
    {
        int best = -1;
        float most = box.Height * 0.5f;
        for (int i = 0; i < Rows.Count; i++)
        {
            float overlap = Math.Min(Rows[i].Bottom, box.Bottom) - Math.Max(Rows[i].Top, box.Top);
            if (overlap >= most) { most = overlap; best = i; }
        }
        return best;
    }

    /// <summary>For each column across the capture, whether the row's band has writing in it (enough contrast top to bottom).</summary>
    bool[] Ink(Row row) => row.ink ??= Ink(row.Top, row.Bottom);

    bool[] Ink(float top, float bottom, bool skipLines = false)
    {
        int y0 = Math.Clamp((int)MathF.Floor(top), 0, height - 1), y1 = Math.Clamp((int)MathF.Ceiling(bottom), y0, height - 1);
        var line = skipLines ? Lines(y0, y1) : new bool[y1 - y0 + 1];
        var ink = new bool[width];
        for (int x = 0; x < width; x++)
        {
            int lo = 255, hi = 0;
            for (int y = y0, o = y0 * width + x; y <= y1; y++, o += width)
            {
                if (line[y - y0]) continue;
                int v = luma[o];
                if (v < lo) lo = v;
                if (v > hi) hi = v;
            }
            ink[x] = hi - lo > InkContrast;
        }
        return ink;
    }

    /// <summary>
    /// Which pixel rows from <paramref name="y0"/> to <paramref name="y1"/> hold a ruled line: a thin stroke, set off from
    /// the pixels two rows above and below it, that runs on unbroken for three times the band's height. No letter has one.
    /// </summary>
    bool[] Lines(int y0, int y1)
    {
        var line = new bool[y1 - y0 + 1];
        int need = Math.Max(24, 3 * (y1 - y0 + 1));
        for (int y = y0; y <= y1; y++)
        {
            int at = y * width, up = Math.Max(0, y - 2) * width, down = Math.Min(height - 1, y + 2) * width;
            for (int x = 0, run = 0, gap = 0; x < width; x++)
            {
                int v = luma[at + x];
                if (Math.Abs(v - luma[up + x]) > InkContrast && Math.Abs(v - luma[down + x]) > InkContrast)
                {
                    gap = 0;
                    if (++run >= need) { line[y - y0] = true; break; }
                }
                else if (++gap > 2) run = gap = 0;
            }
        }
        return line;
    }

    /// <summary>
    /// The unbroken run of characters around <paramref name="box"/> in its row: writing to its left and right with no gap
    /// as wide as a space between words. An address read in pieces, or only partly, is all one such run.
    /// <paramref name="gap"/> is the widest gap inside the run, in text heights: an IP address in a fixed-width font has
    /// wide margins around its dots and colons, still narrower than a space.
    /// </summary>
    public RectangleF RunAround(RectangleF box, float gap = 0.25f)
    {
        int r = RowOf(box);
        if (r < 0) return box;
        var row = Rows[r];
        // The letters say where the address ends, not a ruled line through or under them: a table's line under the whole
        // row isn't part of the address. Underscores and underlines, down to just below the letters, still join its parts
        // over a short break.
        var ink = Ink(row.Top, row.Bottom, skipLines: true);
        var joins = Ink(row.Top, row.Bottom + row.Height * 0.35f);
        int space = Math.Max(2, (int)MathF.Round(row.Height * gap)), bridge = Math.Max(space, (int)MathF.Round(row.Height * 0.8f));
        // The last column with letters in it, going one way from a column: past gaps no wider than a space, or through a
        // stroke below them as long as a bridge (which may break off for a pixel or two, where an underline meets an
        // underscore or skips a descender).
        int Reach(int from, int step)
        {
            int end = from;
            for (int x = from + step, gap = 0, hole = 0; x >= 0 && x < width; x += step)
            {
                if (ink[x]) { end = x; gap = hole = 0; continue; }
                gap++;
                hole = joins[x] ? 0 : hole + 1;
                if (hole > space || gap > bridge) break;
            }
            return end;
        }
        int left = Reach(Math.Clamp((int)MathF.Floor(box.Left), 0, width - 1), -1);
        int right = Reach(Math.Clamp((int)MathF.Ceiling(box.Right) - 1, 0, width - 1), 1);
        return RectangleF.FromLTRB(Math.Min(box.Left, left), box.Top, Math.Max(box.Right, right + 1), box.Bottom);
    }

    /// <summary>
    /// Stretches of writing OCR left unread in the rows it read: columns with writing in them, no word of the row over or
    /// next to them, at least a couple of letters wide. Each comes with the row it's in, as the area to read again.
    /// </summary>
    public List<(int Row, Rectangle Area)> Unread()
    {
        var found = new List<(int Row, Rectangle Area, int Width)>();
        for (int r = 0; r < Rows.Count; r++)
        {
            var row = Rows[r];
            if (row.Height < 6 || row.Height > 120) continue;
            var ink = Ink(row);
            // Read is what any word at this height covers, whichever line OCR put it in.
            var read = new bool[width];
            float margin = row.Height * 0.3f;
            foreach (var w in Rows.SelectMany(o => o.Words))
            {
                float overlap = Math.Min(row.Bottom, w.Bounds.Bottom) - Math.Max(row.Top, w.Bounds.Top);
                if (overlap < 0.3f * Math.Min(w.Bounds.Height, row.Bottom - row.Top)) continue;
                for (int x = Math.Max(0, (int)(w.Bounds.Left - margin)); x < Math.Min(width, (int)MathF.Ceiling(w.Bounds.Right + margin)); x++) read[x] = true;
            }
            int join = (int)MathF.Ceiling(row.Height * 0.8f), least = (int)MathF.Ceiling(row.Height * 1.5f);
            for (int x = 0; x < width;)
            {
                if (!ink[x] || read[x]) { x++; continue; }
                int start = x, end = x, gap = 0;
                for (x++; x < width && !read[x] && gap <= join; x++)
                    if (ink[x]) { end = x; gap = 0; } else gap++;
                if (end - start + 1 < least) continue;
                float pad = row.Height * 0.35f;
                var area = Rectangle.Intersect(Rectangle.Round(RectangleF.FromLTRB(start - pad, row.Top - pad, end + 1 + pad, row.Bottom + pad)),
                    new Rectangle(0, 0, width, height));
                if (!area.IsEmpty) found.Add((r, area, end - start + 1));
            }
        }
        return found.OrderByDescending(f => f.Width).Take(MaxStretches).Select(f => (f.Row, f.Area)).ToList();
    }

    /// <summary>
    /// Reads <paramref name="areas"/> again in one OCR call: each cleaned up (<see cref="Clean"/>) at each of
    /// <see cref="ReadHeights"/>, stacked on a white page with room around it, and the words OCR finds put back where
    /// they are in the capture. Returns every reading: which area it is of, and its words.
    /// </summary>
    public async Task<List<(int Area, List<OcrWord> Words)>> ReadAgainAsync(IReadOnlyList<(int Row, Rectangle Area)> areas)
    {
        if (areas.Count == 0) return new();
        var pieces = (from size in ReadHeights
                      from i in Enumerable.Range(0, areas.Count)
                      select (Area: i, Piece: Clean(areas[i].Area, Rows[areas[i].Row].Height, size), Spread: (Func<float, float>?)null)).ToList();
        var read = await ReadAsync(areas, pieces).ConfigureAwait(false);
        // Windows OCR won't read a long run of hex groups between colons (an IPv6 address) at all, but reads the groups
        // when they stand apart. An area no reading made anything of, with colons in it, is read once more with each
        // colon cut out and a word's space opened in its place, and its colons are put back as words where they were.
        var blank = Enumerable.Range(0, areas.Count).Where(i => read.Where(r => r.Area == i).All(r => r.Words.Count == 0)).ToList();
        var split = new List<(int Area, (byte[] Gray, int Width, int Height, float Scale) Piece, Func<float, float>? Spread)>();
        var colons = new List<(int Area, RectangleF Box)>();
        foreach (int i in blank)
        {
            int size = ReadHeights[0];
            var piece = Clean(areas[i].Area, Rows[areas[i].Row].Height, size);
            var found = Colons(piece.Gray, piece.Width, piece.Height, size).OrderBy(c => c.X).ToList();
            if (found.Count < 2) continue;
            var area = areas[i].Area;
            foreach (var c in found) colons.Add((i, new RectangleF(area.X + c.X / piece.Scale, area.Y, c.Width / piece.Scale, area.Height)));
            var (gray, width, back) = Spread(piece.Gray, piece.Width, piece.Height, found, size);
            split.Add((i, (gray, width, piece.Height, piece.Scale), back));
        }
        if (split.Count == 0) return read;
        foreach (var (area, words) in await ReadAsync(areas, split).ConfigureAwait(false))
        {
            if (words.Count == 0) continue;
            words.AddRange(colons.Where(c => c.Area == area).Select(c => new OcrWord(":", c.Box)));
            read.Add((area, words.OrderBy(w => w.Bounds.X).ToList()));
        }
        return read;
    }

    /// <summary>
    /// A piece with the columns of each colon in <paramref name="cuts"/> (left to right) taken out and a white gap
    /// <paramref name="gap"/> wide put in, and the way back from its x to the piece's.
    /// </summary>
    static (byte[] Gray, int Width, Func<float, float> Back) Spread(byte[] gray, int w, int h, List<Rectangle> cuts, int gap)
    {
        // Kept stretches of columns: (where they start in the piece, where in the spread piece, how wide).
        var kept = new List<(int From, int To, int Width)>();
        int at = 0, to = 0;
        foreach (var c in cuts)
        {
            int left = Math.Max(at, c.Left);
            if (left > at) { kept.Add((at, to, left - at)); to += left - at; }
            to += gap;
            at = Math.Max(at, c.Right);
        }
        if (at < w) { kept.Add((at, to, w - at)); to += w - at; }
        int width = to;
        var spread = new byte[width * h];
        Array.Fill(spread, (byte)255);
        foreach (var (from, into, n) in kept)
            for (int y = 0; y < h; y++) Buffer.BlockCopy(gray, y * w + from, spread, y * width + into, n);
        float Back(float x)
        {
            foreach (var (from, into, n) in kept)
                if (x < into + n) return x < into ? from : from + (x - into);
            return w;
        }
        return (spread, width, Back);
    }

    /// <summary>The words OCR reads in cleaned pieces (one reading per piece), set on one page or a few, in capture pixels.</summary>
    async Task<List<(int Area, List<OcrWord> Words)>> ReadAsync(IReadOnlyList<(int Row, Rectangle Area)> areas,
        List<(int Area, (byte[] Gray, int Width, int Height, float Scale) Piece, Func<float, float>? Spread)> all)
    {
        var read = new List<(int Area, List<OcrWord> Words)>();
        int pad = ReadHeights.Max();
        int limit = (int)Windows.Media.Ocr.OcrEngine.MaxImageDimension;
        // Each reading gets a slot: its piece with a white margin all round. Pieces too wide for OCR are left out.
        var pieces = all.Where(p => p.Piece.Width + 2 * pad <= limit && p.Piece.Height + 2 * pad <= limit).ToList();
        foreach (var (area, _, _) in pieces) read.Add((area, new List<OcrWord>()));
        // One page, or a few if they'd be taller than OCR takes.
        for (int at = 0; at < pieces.Count;)
        {
            var slots = new List<(int Index, int Top)>();
            int pageHeight = 0, pageWidth = 0;
            for (; at < pieces.Count && pageHeight + pieces[at].Piece.Height + 2 * pad <= limit; at++)
            {
                var p = pieces[at].Piece;
                slots.Add((at, pageHeight + pad));
                pageHeight += p.Height + 2 * pad;
                pageWidth = Math.Max(pageWidth, p.Width + 2 * pad);
            }
            var page = new byte[pageWidth * pageHeight];
            Array.Fill(page, (byte)255);
            foreach (var (i, top) in slots)
            {
                var p = pieces[i].Piece;
                for (int row = 0; row < p.Height; row++) Buffer.BlockCopy(p.Gray, row * p.Width, page, (top + row) * pageWidth + pad, p.Width);
            }
            Pages?.Invoke(page, pageWidth, pageHeight);
            foreach (var line in await OcrService.RecognizeGrayAsync(page, pageWidth, pageHeight).ConfigureAwait(false))
                foreach (var w in line)
                {
                    float cy = w.Bounds.Top + w.Bounds.Height / 2;
                    int s = slots.FindLastIndex(slot => slot.Top - pad <= cy);
                    if (s < 0) continue;
                    var (i, top) = slots[s];
                    var p = pieces[i].Piece;
                    var area = areas[pieces[i].Area].Area;
                    // Back to the piece's own columns first, if it was spread out.
                    var back = pieces[i].Spread ?? (x => x);
                    float left = back(w.Bounds.Left - pad), right = back(w.Bounds.Right - pad);
                    read[i].Words.Add(new OcrWord(w.Text, new RectangleF(
                        area.X + left / p.Scale, area.Y + (w.Bounds.Y - top) / p.Scale,
                        Math.Max(1, right - left) / p.Scale, w.Bounds.Height / p.Scale)));
                }
        }
        return read;
    }

    /// <summary>
    /// The colons in a cleaned piece (dark on white, letters <paramref name="size"/> pixels tall): two small round dots,
    /// one above the other. Each as the box around its two dots.
    /// </summary>
    internal static List<Rectangle> Colons(byte[] gray, int w, int h, int size)
    {
        // Blobs of dark pixels, with their boxes.
        var label = new int[w * h];
        var blobs = new List<Rectangle>();
        var stack = new Stack<int>();
        for (int start = 0; start < w * h; start++)
        {
            if (gray[start] >= 128 || label[start] != 0) continue;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            label[start] = blobs.Count + 1;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int o = stack.Pop(), x = o % w, y = o / w;
                x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                foreach (int n in new[] { o - 1, o + 1, o - w, o + w })
                {
                    if (n < 0 || n >= w * h || (n % w == 0 && o % w == w - 1) || (o % w == 0 && n % w == w - 1)) continue;
                    if (gray[n] < 128 && label[n] == 0) { label[n] = blobs.Count + 1; stack.Push(n); }
                }
            }
            blobs.Add(Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1));
        }
        float most = 0.3f * size;
        var dots = blobs.Where(b => b.Width <= most && b.Height <= most && b.Width * 2 >= b.Height && b.Height * 2 >= b.Width).ToList();
        var colons = new List<Rectangle>();
        foreach (var top in dots)
            foreach (var bottom in dots)
            {
                if (bottom.Top <= top.Bottom) continue;
                float apart = bottom.Top + bottom.Height / 2f - (top.Top + top.Height / 2f);
                if (Math.Abs(bottom.Left + bottom.Width / 2f - (top.Left + top.Width / 2f)) > 0.15f * size || apart < 0.25f * size || apart > 0.75f * size) continue;
                colons.Add(Rectangle.Intersect(Rectangle.Inflate(Rectangle.Union(top, bottom), 1, 1), new Rectangle(0, 0, w, h)));
            }
        return colons;
    }

    /// <summary>
    /// One area made easy to read: underlines and other long lines taken out (OCR often drops underlined words), scaled
    /// so its letters are <paramref name="size"/> pixels tall, grey, dark text on white (light text on a dark page turned
    /// around), and contrast stretched from the writing to the background.
    /// </summary>
    internal (byte[] Gray, int Width, int Height, float Scale) Clean(Rectangle area, float textHeight, int size)
    {
        int aw = area.Width, ah = area.Height;
        var src = new byte[aw * ah];
        for (int y = 0; y < ah; y++) Buffer.BlockCopy(luma, (area.Y + y) * width + area.X, src, y * aw, aw);
        // The background is what the edges of the area mostly are.
        var edge = new List<byte>(2 * (aw + ah));
        for (int x = 0; x < aw; x++) { edge.Add(src[x]); edge.Add(src[(ah - 1) * aw + x]); }
        for (int y = 0; y < ah; y++) { edge.Add(src[y * aw]); edge.Add(src[y * aw + aw - 1]); }
        edge.Sort();
        byte back = edge[edge.Count / 2];
        EraseLines(src, aw, ah, back, textHeight);

        float scale = size / Math.Max(4f, textHeight);
        int w = Math.Max(1, (int)MathF.Round(aw * scale)), h = Math.Max(1, (int)MathF.Round(ah * scale));
        var g = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            float sy = Math.Clamp((y + 0.5f) / scale - 0.5f, 0, ah - 1);
            int y0 = (int)sy, y1 = Math.Min(y0 + 1, ah - 1);
            float fy = sy - y0;
            for (int x = 0; x < w; x++)
            {
                float sx = Math.Clamp((x + 0.5f) / scale - 0.5f, 0, aw - 1);
                int x0 = (int)sx, x1 = Math.Min(x0 + 1, aw - 1);
                float fx = sx - x0;
                float top = src[y0 * aw + x0] * (1 - fx) + src[y0 * aw + x1] * fx;
                float bottom = src[y1 * aw + x0] * (1 - fx) + src[y1 * aw + x1] * fx;
                g[y * w + x] = (byte)(top * (1 - fy) + bottom * fy + 0.5f);
            }
        }

        // Light on dark turned around, then the darkest writing stretched to black and the background to white.
        int white = back;
        if (white < 128)
        {
            for (int i = 0; i < g.Length; i++) g[i] = (byte)(255 - g[i]);
            white = 255 - white;
        }
        var counts = new int[256];
        foreach (var v in g) counts[v]++;
        int ink = 0;
        for (int seen = 0, want = g.Length / 50; ink < 255 && seen + counts[ink] <= want; ink++) seen += counts[ink];
        if (white - ink >= 24)
            for (int i = 0; i < g.Length; i++) g[i] = (byte)Math.Clamp((g[i] - ink) * 255 / (white - ink), 0, 255);
        return (g, w, h, scale);
    }

    /// <summary>
    /// Takes long straight lines (underlines, rules) out of one area at the capture's own pixels, painting them over with
    /// the background. A line is a thin band, one to three rows, with writing (anything off the background) along much
    /// more than letters are tall, between rows with much less: at most two thirds as much on either side (where a line
    /// touches the bottoms of letters) and at most a third on one. No row of letters looks like that, since on one side
    /// or the other there are more letters. Browsers break an underline around the letters that hang below it
    /// (g, j, p, y), which doesn't matter here. The band is painted over end to end, the bits of letters crossing it too,
    /// then in the faint rows that soften its edges whatever is close to their usual shade (not the bottoms of letters).
    /// </summary>
    static void EraseLines(byte[] a, int w, int h, byte back, float textHeight)
    {
        var count = new int[h];
        var first = new int[h];
        var last = new int[h];
        for (int y = 0; y < h; y++)
        {
            first[y] = -1;
            for (int x = 0, o = y * w; x < w; x++)
                if (Math.Abs(a[o + x] - back) >= 24) { count[y]++; if (first[y] < 0) first[y] = x; last[y] = x; }
        }
        int longest = (int)(textHeight * 2.2f);
        for (int y0 = 1; y0 < h - 1; y0++)
            for (int thick = 1; thick <= 3 && y0 + thick < h; thick++)
            {
                int y1 = y0 + thick - 1, least = int.MaxValue;
                for (int y = y0; y <= y1; y++) least = Math.Min(least, count[y]);
                int above = count[y0 - 1], below = count[y1 + 1];
                if (least < longest || Math.Max(above, below) > least * 0.65f || Math.Min(above, below) > least * 0.35f) continue;
                int from = Enumerable.Range(y0, thick).Min(y => first[y]), to = Enumerable.Range(y0, thick).Max(y => last[y]) + 1;
                for (int y = y0; y <= y1; y++) Array.Fill(a, back, y * w + from, to - from);
                foreach (int ny in new[] { y0 - 1, y1 + 1 })
                {
                    var shades = new byte[to - from];
                    Array.Copy(a, ny * w + from, shades, 0, shades.Length);
                    Array.Sort(shades);
                    int usual = shades[shades.Length / 2];
                    if (Math.Abs(usual - back) < 8) continue;
                    for (int x = from, o = ny * w; x < to; x++) if (Math.Abs(a[o + x] - usual) <= 24) a[o + x] = back;
                }
                y0 = y1;
                break;
            }
    }
}
