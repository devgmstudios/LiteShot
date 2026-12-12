using System.Numerics;
using System.Runtime.InteropServices;
using LiteShot.Core;

namespace LiteShot.Recording;

/// <summary>A face to hide, with the Shield blur made once from the keyframe it was found in.</summary>
internal sealed record FaceCover(Rectangle Area, ShieldPatch? Patch);

/// <summary>
/// A frame the detectors looked at, what they found in it, and its tile hashes: enough to tell, for any other frame,
/// which parts still show exactly what was checked.
/// </summary>
internal sealed class KeyFrame
{
    public required long Index { get; init; }
    /// <summary>Capture time, in 100 ns units since the recording started.</summary>
    public required long Time { get; init; }
    public required ulong[] Tiles { get; init; }
    /// <summary>The detectors failed on this frame, so nothing in it counts as checked.</summary>
    public bool Failed { get; init; }
    /// <summary>Not scanned: the frame was the same as the keyframe before it, whose findings it shares.</summary>
    public bool Reused { get; init; }
    /// <summary>Text to hide (names, emails, phone and card numbers, keywords), padded, in frame pixels.</summary>
    public List<Rectangle> Text { get; } = new();
    public List<FaceCover> Faces { get; } = new();
    /// <summary>
    /// Every line OCR read, widened to take in the words on either side. Whether a line is personal can depend on its
    /// neighbours (a card number is only one if it isn't part of a longer run of digits), so a change anywhere in a
    /// line's band means the keyframe's verdict on that line no longer holds.
    /// </summary>
    public List<Rectangle> Lines { get; } = new();
    public int Hidden => Text.Count + Faces.Count;
}

/// <summary>What to cover in one frame before it's encoded.</summary>
internal sealed class RedactionPlan
{
    public static readonly RedactionPlan None = new();
    public List<Rectangle> Text { get; } = new();
    public List<FaceCover> Faces { get; } = new();
    /// <summary>Areas no detector has seen as they are in this frame: blurred hard, to be safe.</summary>
    public List<Rectangle> Unsure { get; } = new();
    /// <summary>Blur the whole frame (nothing checked yet, or almost all of it changed).</summary>
    public bool Everything { get; set; }
    public bool IsEmpty => !Everything && Text.Count == 0 && Faces.Count == 0 && Unsure.Count == 0;
}

/// <summary>
/// Decides what to blur in each frame of a recording when only some frames (keyframes) can be read by OCR and the face
/// detector, which are far too slow to run on every frame.
///
/// Every frame is cut into 16 px tiles, each with a 64-bit hash. A frame is held back until a keyframe at or after it
/// has been checked; then it's judged against the keyframes either side of it:
///  • whatever either keyframe found is blurred, and so is text the keyframes from a second before to a second and a
///    half after it found (text being typed is hidden before it's long enough to be recognised), and anything found
///    in any nearby keyframe whose tiles are exactly as they were when it was found ("sticky" findings, which ride
///    out OCR missing a word now and then);
///  • a tile counts as checked if it's unchanged from one of the two keyframes, and so are its neighbours (two tiles
///    around) and every OCR line band it belongs to;
///  • every other tile is something no detector has seen, and is blurred hard. When most of the frame is like that
///    (scrolling, switching windows), the whole frame is blurred.
/// </summary>
internal sealed class VideoPrivacy
{
    public const int Tile = 16;
    /// <summary>How far a change makes the tiles around it unchecked too (glyphs and faces straddle tiles).</summary>
    const int Reach = 2;
    /// <summary>When more of the frame than this is unchecked, it's all blurred.</summary>
    const float EverythingShare = 0.55f;

    public int Width { get; }
    public int Height { get; }
    public int Cols { get; }
    public int Rows { get; }
    public int Count => Cols * Rows;

    public VideoPrivacy(Size size)
    {
        Width = size.Width;
        Height = size.Height;
        Cols = (Width + Tile - 1) / Tile;
        Rows = (Height + Tile - 1) / Tile;
    }

    // ───────────────────────────── hashing ─────────────────────────────

    /// <summary>One hash per tile of a frame given as top-down BGRA rows of Width × 4 bytes. The alpha byte is ignored.</summary>
    public ulong[] Hash(ReadOnlySpan<byte> bgra)
    {
        var tiles = new ulong[Count];
        Array.Fill(tiles, 0xCBF29CE484222325UL);
        int stride = Width * 4, tileBytes = Tile * 4;
        for (int y = 0; y < Height; y++)
        {
            int rowTiles = y / Tile * Cols;
            var row = bgra.Slice(y * stride, stride);
            for (int tx = 0; tx < Cols; tx++)
            {
                int x0 = tx * tileBytes;
                ref ulong h = ref tiles[rowTiles + tx];
                h = Mix(h, row.Slice(x0, Math.Min(tileBytes, stride - x0)));
            }
        }
        return tiles;
    }

    static ulong Mix(ulong h, ReadOnlySpan<byte> bytes)
    {
        const ulong NoAlpha = 0x00FFFFFF00FFFFFFUL;
        var words = MemoryMarshal.Cast<byte, ulong>(bytes);
        foreach (ulong w in words) h = BitOperations.RotateLeft((h ^ ((w & NoAlpha) * 0x9E3779B97F4A7C15UL)), 29) * 0xBF58476D1CE4E5B9UL;
        if (bytes.Length % 8 != 0)   // an odd pixel at the right edge
        {
            uint last = MemoryMarshal.Read<uint>(bytes[^4..]) & 0x00FFFFFF;
            h = BitOperations.RotateLeft(h ^ (last * 0x9E3779B97F4A7C15UL), 29) * 0xBF58476D1CE4E5B9UL;
        }
        return h;
    }

    // ───────────────────────────── judging a frame ─────────────────────────────

    /// <summary>What to blur in a frame with tile hashes <paramref name="tiles"/>, between keyframes <paramref name="before"/> and <paramref name="after"/>.</summary>
    /// <param name="held">Keyframes whose text findings are hidden in this frame whatever it shows (those just before and after it).</param>
    /// <param name="nearby">Keyframes whose findings are hidden where the frame still shows what they found.</param>
    public RedactionPlan Plan(ulong[] tiles, KeyFrame? before, KeyFrame? after, IEnumerable<KeyFrame> held, IEnumerable<KeyFrame> nearby)
    {
        var plan = new RedactionPlan();
        if (before == null && after == null)
        {
            plan.Everything = true;
            return plan;
        }

        var uncheckedBefore = Unchecked(tiles, before);
        var uncheckedAfter = Unchecked(tiles, after);
        var dirty = new bool[Count];
        int dirtyCount = 0;
        for (int t = 0; t < Count; t++)
            if (uncheckedBefore[t] && uncheckedAfter[t]) { dirty[t] = true; dirtyCount++; }
        if (dirtyCount > Count * EverythingShare)
        {
            plan.Everything = true;
            return plan;
        }
        plan.Unsure.AddRange(Merge(dirty));

        var seen = new HashSet<Rectangle>();
        void Take(KeyFrame k, bool text, bool faces)
        {
            foreach (var r in k.Text)
                if ((text || Unchanged(tiles, k, r)) && seen.Add(r)) plan.Text.Add(r);
            foreach (var f in k.Faces)
                if ((faces || Unchanged(tiles, k, f.Area)) && seen.Add(f.Area)) plan.Faces.Add(f);
        }
        if (before is { Failed: false }) Take(before, text: true, faces: true);
        if (after is { Failed: false }) Take(after, text: true, faces: true);
        // Text found a little earlier or later is hidden whatever the frame shows there (it may be half typed); faces
        // only where they still are. A face is recognisable as soon as it's on screen, and one drawn where a face used
        // to be just adds a face-shaped smudge.
        var held2 = new HashSet<KeyFrame>(held.Where(k => !k.Failed && k != before && k != after));
        foreach (var k in held2) Take(k, text: true, faces: false);
        foreach (var k in nearby)
            if (!k.Failed && k != before && k != after && !held2.Contains(k)) Take(k, text: false, faces: false);
        return plan;
    }

    /// <summary>Tiles of the frame the keyframe can't vouch for: changed ones, the tiles around them, and lines with a change in them.</summary>
    bool[] Unchecked(ulong[] tiles, KeyFrame? key)
    {
        var result = new bool[Count];
        if (key == null || key.Failed)
        {
            Array.Fill(result, true);
            return result;
        }
        var changed = new bool[Count];
        bool any = false;
        for (int t = 0; t < Count; t++)
        {
            if (tiles[t] == key.Tiles[t]) continue;
            changed[t] = true;
            any = true;
            int tx = t % Cols, ty = t / Cols;
            for (int y = Math.Max(0, ty - Reach); y <= Math.Min(Rows - 1, ty + Reach); y++)
                for (int x = Math.Max(0, tx - Reach); x <= Math.Min(Cols - 1, tx + Reach); x++)
                    result[y * Cols + x] = true;
        }
        if (!any) return result;
        foreach (var band in key.Lines)
        {
            var (x0, y0, x1, y1) = TilesOf(band);
            bool touched = false;
            for (int y = y0; y <= y1 && !touched; y++)
                for (int x = x0; x <= x1; x++)
                    if (changed[y * Cols + x]) { touched = true; break; }
            if (!touched) continue;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    result[y * Cols + x] = true;
        }
        return result;
    }

    /// <summary>True when two frames' tiles under <paramref name="area"/> are all the same.</summary>
    public bool SameUnder(ulong[] a, ulong[] b, Rectangle area)
    {
        var (x0, y0, x1, y1) = TilesOf(area);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                if (a[y * Cols + x] != b[y * Cols + x]) return false;
        return true;
    }

    /// <summary>True when every tile under <paramref name="area"/> is the same as in the keyframe.</summary>
    bool Unchanged(ulong[] tiles, KeyFrame key, Rectangle area) => SameUnder(tiles, key.Tiles, area);

    (int X0, int Y0, int X1, int Y1) TilesOf(Rectangle r)
    {
        r = Rectangle.Intersect(r, new Rectangle(0, 0, Width, Height));
        if (r.Width <= 0 || r.Height <= 0) return (0, 0, -1, -1);
        return (r.Left / Tile, r.Top / Tile, (r.Right - 1) / Tile, (r.Bottom - 1) / Tile);
    }

    /// <summary>Marked tiles as few rectangles: runs along each row, stacked where rows repeat them.</summary>
    List<Rectangle> Merge(bool[] marked)
    {
        var done = new List<Rectangle>();
        var open = new Dictionary<(int, int), Rectangle>();
        for (int y = 0; y <= Rows; y++)
        {
            var runs = new HashSet<(int, int)>();
            if (y < Rows)
                for (int x = 0; x < Cols; x++)
                {
                    if (!marked[y * Cols + x]) continue;
                    int start = x;
                    while (x + 1 < Cols && marked[y * Cols + x + 1]) x++;
                    runs.Add((start, x));
                }
            foreach (var key in open.Keys.ToList())
                if (!runs.Contains(key)) { done.Add(open[key]); open.Remove(key); }
            foreach (var run in runs)
            {
                if (open.TryGetValue(run, out var r)) open[run] = new Rectangle(r.X, r.Y, r.Width, r.Height + 1);
                else open[run] = new Rectangle(run.Item1, y, run.Item2 - run.Item1 + 1, 1);
            }
        }
        return done.Select(r => Rectangle.Intersect(new Rectangle(r.X * Tile, r.Y * Tile, r.Width * Tile, r.Height * Tile), new Rectangle(0, 0, Width, Height))).ToList();
    }
}
