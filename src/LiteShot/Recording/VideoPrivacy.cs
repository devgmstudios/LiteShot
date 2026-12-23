using System.Numerics;
using System.Runtime.InteropServices;
using LiteShot.Core;

namespace LiteShot.Recording;

/// <summary>
/// A face to hide, with the Shield blur made once from the keyframe it was found in. <see cref="Moved"/> is how far down
/// the face has gone since (scrolling), so the same blur is drawn that much lower. <see cref="Rows"/>, when set, says
/// which rows of the blur to draw: those that still show the face, when the rest of it has gone under something that
/// stays put (a page's header).
/// </summary>
internal sealed record FaceCover(Rectangle Area, ShieldPatch? Patch, int Moved = 0, bool[]? Rows = null)
{
    public FaceCover Shifted(int dy) => dy == 0 ? this : this with { Area = new Rectangle(Area.X, Area.Y + dy, Area.Width, Area.Height), Moved = Moved + dy };
}

/// <summary>
/// A frame's fingerprint. Every pixel row is cut into 16 px strips with a hash each, and every 16 × 16 tile gets a hash
/// made from its 16 strips. Tiles tell what changed in place; strips tell where things went when they moved (a page
/// scrolled), since they can be lined up at any height, not just a tile's.
/// </summary>
internal sealed class FrameHash
{
    public required ulong[] Tiles { get; init; }
    /// <summary>
    /// Strip hashes, column by column: column c, row y is at c × height + y. The lowest bit is set when the strip is a
    /// single colour. Null for made-up tiles in tests, which then can't move.
    /// </summary>
    public ulong[]? Strips { get; init; }
    /// <summary>Tiles whose rows are each a single colour (empty background): they fit anywhere, so they say nothing about where anything went.</summary>
    public bool[]? Flat { get; init; }
    /// <summary>A keyframe holds on to it, so its strips mustn't be reused for another frame. Guarded by the recorder's lock.</summary>
    public bool Kept { get; set; }

    Dictionary<ulong, int>? index;
    readonly object gate = new();

    public static implicit operator FrameHash(ulong[] tiles) => new() { Tiles = tiles };

    /// <summary>Built once, on whichever thread first needs it.</summary>
    internal Dictionary<ulong, int> Index(Func<FrameHash, Dictionary<ulong, int>> build)
    {
        lock (gate) return index ??= build(this);
    }
}

/// <summary>
/// A frame the detectors looked at, what they found in it, and its fingerprint: enough to tell, for any other frame,
/// which parts still show what was checked, whether where they were or moved.
/// </summary>
internal sealed class KeyFrame
{
    public required long Index { get; init; }
    /// <summary>Capture time, in 100 ns units since the recording started.</summary>
    public required long Time { get; init; }
    public required FrameHash Hash { get; init; }
    public ulong[] Tiles => Hash.Tiles;
    /// <summary>The detectors failed on this frame, so nothing in it counts as checked.</summary>
    public bool Failed { get; init; }
    /// <summary>The face detector failed (text was still read): nothing in it counts as checked while faces are blurred.</summary>
    public bool FacesFailed { get; init; }
    /// <summary>Not scanned: the frame was the same as the keyframe before it, whose findings it shares.</summary>
    public bool Reused { get; init; }
    /// <summary>Text to hide (names, emails, phone and card numbers, IP addresses, keywords), padded, in frame pixels.</summary>
    public List<Rectangle> Text { get; } = new();
    /// <summary>
    /// Lines cut off by an edge (<see cref="CutLines"/>), hidden like <see cref="Text"/> while text is: OCR can't vouch
    /// for what's left of them. Not counted in <see cref="Hidden"/>, which says how many personal details were found.
    /// </summary>
    public List<CutLine> Cut { get; } = new();
    public List<FaceCover> Faces { get; } = new();
    /// <summary>
    /// Every line OCR read, widened to take in the words on either side. Whether a line is personal can depend on its
    /// neighbours (a card number is only one if it isn't part of a longer run of digits), so a change anywhere in a
    /// line's band means the keyframe's verdict on that line no longer holds.
    /// </summary>
    public List<Rectangle> Lines { get; } = new();
    public int Hidden => Text.Count + Faces.Count;
    /// <summary>Anything to cover in the frames around it.</summary>
    public bool Covers => Hidden > 0 || Cut.Count > 0;
}

/// <summary>What to cover in one frame before it's encoded.</summary>
internal sealed class RedactionPlan
{
    public static RedactionPlan None => new();
    public List<Rectangle> Text { get; } = new();
    public List<FaceCover> Faces { get; } = new();
    /// <summary>Areas no detector has seen as they are in this frame: blurred hard, to be safe.</summary>
    public List<Rectangle> Unsure { get; } = new();
    /// <summary>Lines cut off by an edge (<see cref="KeyFrame.Cut"/>): blurred as hard, as only a sliver may show.</summary>
    public List<Rectangle> Cut { get; } = new();
    /// <summary>Blur the whole frame (nothing checked yet, or almost all of it changed).</summary>
    public bool Everything { get; set; }
    public bool IsEmpty => !Everything && Text.Count == 0 && Faces.Count == 0 && Unsure.Count == 0 && Cut.Count == 0;
}

/// <summary>
/// Decides what to blur in each frame of a recording when only some frames (keyframes) can be read by OCR and the face
/// detector, which are far too slow to run on every frame.
///
/// Every frame is fingerprinted (<see cref="FrameHash"/>). A frame is held back until a keyframe at or after it has
/// been checked; then it's judged against the keyframes either side of it, allowing for content that moved up or down
/// (scrolling) since:
///  • first, the moves: rows of the frame are looked up in the keyframe, and the shifts many rows agree on are the ways
///    parts of the screen moved (a page under a fixed header, a chat beside it). Not moving is always one of them;
///  • a tile counts as checked if it shows what the keyframe showed, where it was or moved by one of those shifts, and
///    no tile around it (two tiles) is something the keyframe never showed, and no OCR line it belongs to is broken up;
///  • whatever either keyframe found is blurred where it is in this frame, and so is text the keyframes from a second
///    before to a second and a half after it found (text being typed is hidden before it's long enough to be
///    recognised), and anything found in any nearby keyframe that the frame still shows exactly ("sticky" findings,
///    which ride out OCR missing a word now and then);
///  • every other tile is something no detector has seen, and is blurred hard. When most of the frame is like that
///    (switching windows, scrolling faster than the detectors can keep up), the whole frame is blurred.
/// Only vertical moves are followed: sideways scrolling counts as change, and is blurred hard until it's checked.
/// </summary>
internal sealed class VideoPrivacy
{
    public const int Tile = 16;
    /// <summary>How far a change makes the tiles around it unchecked too (glyphs and faces straddle tiles).</summary>
    const int Reach = 2;
    /// <summary>When more of the frame than this is unchecked, it's all blurred.</summary>
    const float EverythingShare = 0.55f;
    /// <summary>Besides not moving, how many different moves are looked for between two frames.</summary>
    const int MaxMoves = 4;
    /// <summary>Which strips are looked up to find the moves: every 4th column, every 3rd row.</summary>
    const int VoteColumnStep = 4, VoteRowStep = 3;
    /// <summary>Rows that must agree on a move before it counts.</summary>
    const int MinVotes = 8;
    static readonly int[] Still = { 0 };
    /// <summary>Tests only: off, nothing counts as moved (how it worked before), to compare.</summary>
    internal static bool FollowMoves = true;

    public int Width { get; }
    public int Height { get; }
    public int Cols { get; }
    public int Rows { get; }
    public int Count => Cols * Rows;
    /// <summary>Length of a frame's strip array.</summary>
    public int StripCount => Cols * Height;

    public VideoPrivacy(Size size)
    {
        Width = size.Width;
        Height = size.Height;
        Cols = (Width + Tile - 1) / Tile;
        Rows = (Height + Tile - 1) / Tile;
    }

    // ───────────────────────────── fingerprints ─────────────────────────────

    /// <summary>
    /// The fingerprint of a frame given as top-down BGRA rows of Width × 4 bytes. The alpha byte is ignored.
    /// <paramref name="strips"/>, if given, is filled in rather than a new array (<see cref="StripCount"/> long).
    /// </summary>
    public FrameHash Hash(ReadOnlySpan<byte> bgra, ulong[]? strips = null)
    {
        strips ??= new ulong[StripCount];
        int stride = Width * 4, stripBytes = Tile * 4;
        for (int y = 0; y < Height; y++)
        {
            var row = bgra.Slice(y * stride, stride);
            for (int c = 0; c < Cols; c++)
            {
                int x0 = c * stripBytes;
                strips[c * Height + y] = Strip(row.Slice(x0, Math.Min(stripBytes, stride - x0)));
            }
        }
        var tiles = new ulong[Count];
        var flat = new bool[Count];
        for (int ty = 0; ty < Rows; ty++)
        {
            int y0 = ty * Tile, y1 = Math.Min(Height, y0 + Tile);
            for (int c = 0; c < Cols; c++)
            {
                ulong h = 0xCBF29CE484222325UL;
                bool allFlat = true;
                for (int y = y0; y < y1; y++)
                {
                    ulong v = strips[c * Height + y];
                    h = Step(h, v);
                    allFlat &= (v & 1) != 0;
                }
                tiles[ty * Cols + c] = h;
                flat[ty * Cols + c] = allFlat;
            }
        }
        return new FrameHash { Tiles = tiles, Strips = strips, Flat = flat };
    }

    static ulong Strip(ReadOnlySpan<byte> bytes)
    {
        const ulong NoAlpha = 0x00FFFFFF00FFFFFFUL;
        uint first = MemoryMarshal.Read<uint>(bytes) & 0x00FFFFFF;
        bool flat = true;
        ulong h = 0x84222325CBF29CE4UL;
        foreach (ulong word in MemoryMarshal.Cast<byte, ulong>(bytes))
        {
            ulong w = word & NoAlpha;
            h = Step(h, w);
            flat &= (uint)w == first && (uint)(w >> 32) == first;
        }
        if (bytes.Length % 8 != 0)   // an odd pixel at the right edge
        {
            uint last = MemoryMarshal.Read<uint>(bytes[^4..]) & 0x00FFFFFF;
            h = Step(h, last);
            flat &= last == first;
        }
        return (h & ~1UL) | (flat ? 1UL : 0UL);
    }

    static ulong Step(ulong h, ulong w) => BitOperations.RotateLeft(h ^ (w * 0x9E3779B97F4A7C15UL), 29) * 0xBF58476D1CE4E5B9UL;

    // ───────────────────────────── moves ─────────────────────────────

    /// <summary>
    /// How far down (in pixels; up is negative) parts of <paramref name="key"/> have moved to be where they are in
    /// <paramref name="now"/>: 0 first, then the shifts most rows agree on.
    /// </summary>
    public int[] Moves(FrameHash now, FrameHash key)
    {
        if (!FollowMoves || now.Strips == null || key.Strips == null || ReferenceEquals(now, key)) return Still;
        var index = key.Index(BuildIndex);
        var votes = new int[2 * Height - 1];
        for (int c = Math.Min(1, Cols - 1); c < Cols; c += VoteColumnStep)
            for (int y = 0; y < Height; y += VoteRowStep)
            {
                ulong v = now.Strips[c * Height + y];
                if ((v & 1) != 0) continue;   // a flat row fits anywhere
                if (index.TryGetValue(Key(v, c), out int at) && at >= 0) votes[y - at + Height - 1]++;
            }
        var found = new List<(int Dy, int Votes)>();
        for (int i = 0; i < votes.Length; i++)
            if (votes[i] >= MinVotes && i != Height - 1) found.Add((i - (Height - 1), votes[i]));
        if (found.Count == 0) return Still;
        var moves = new int[1 + Math.Min(MaxMoves, found.Count)];
        int n = 1;
        foreach (var (dy, _) in found.OrderByDescending(f => f.Votes).Take(MaxMoves)) moves[n++] = dy;
        return moves;
    }

    /// <summary>Where each sampled strip of a keyframe is: its row, or -1 when the same strip is in that column twice.</summary>
    Dictionary<ulong, int> BuildIndex(FrameHash key)
    {
        var index = new Dictionary<ulong, int>(Height * (Cols / VoteColumnStep + 1));
        for (int c = Math.Min(1, Cols - 1); c < Cols; c += VoteColumnStep)
            for (int y = 0; y < Height; y++)
            {
                ulong v = key.Strips![c * Height + y];
                if ((v & 1) != 0) continue;
                ulong k = Key(v, c);
                if (index.TryGetValue(k, out int at)) { if (at != y) index[k] = -1; }
                else index[k] = y;
            }
        return index;
    }

    static ulong Key(ulong strip, int column) => strip ^ ((ulong)(column + 1) * 0xD6E8FEB86659FD93UL);

    /// <summary>True when tile <paramref name="t"/> of <paramref name="now"/> is exactly what the keyframe showed <paramref name="dy"/> pixels higher.</summary>
    bool Same(FrameHash now, FrameHash key, int t, int dy)
    {
        if (dy == 0) return now.Tiles[t] == key.Tiles[t];
        if (now.Strips == null || key.Strips == null) return false;
        int c = t % Cols, y0 = t / Cols * Tile, y1 = Math.Min(Height, y0 + Tile);
        if (y0 - dy < 0 || y1 - dy > Height) return false;
        int a = c * Height, b = c * Height - dy;
        for (int y = y0; y < y1; y++)
            if (now.Strips[a + y] != key.Strips[b + y]) return false;
        return true;
    }

    static bool IsFlat(FrameHash f, int t) => f.Flat != null && f.Flat[t];

    /// <summary>A frame set against one keyframe: the moves between them and, tile by tile, which of those it fits.</summary>
    sealed class Against
    {
        readonly VideoPrivacy p;
        readonly FrameHash now;
        public FrameHash Now => now;
        public readonly KeyFrame Key;
        public readonly int[] Moves;
        byte[]? fits;   // bit i: the tile is the keyframe's, moved by Moves[i]

        public Against(VideoPrivacy p, FrameHash now, KeyFrame key)
        {
            this.p = p;
            this.now = now;
            Key = key;
            Moves = p.Moves(now, key.Hash);
        }

        public bool Fits(int t, int i) => fits != null ? ((fits[t] >> i) & 1) != 0 : p.Same(now, Key.Hash, t, Moves[i]);

        public bool FitsAny(int t)
        {
            if (fits != null) return fits[t] != 0;
            for (int i = 0; i < Moves.Length; i++) if (p.Same(now, Key.Hash, t, Moves[i])) return true;
            return false;
        }

        public byte[] All()
        {
            if (fits != null) return fits;
            var all = new byte[p.Count];
            for (int t = 0; t < all.Length; t++)
                for (int i = 0; i < Moves.Length; i++)
                    if (p.Same(now, Key.Hash, t, Moves[i])) all[t] |= (byte)(1 << i);
            return fits = all;
        }
    }

    // ───────────────────────────── judging a frame ─────────────────────────────

    /// <summary>What to blur in frame <paramref name="now"/>, between keyframes <paramref name="before"/> and <paramref name="after"/>.</summary>
    /// <param name="held">Keyframes whose text findings are hidden in this frame wherever it can be (those just before and after it).</param>
    /// <param name="nearby">Keyframes whose findings are hidden where the frame still shows exactly what they found.</param>
    /// <param name="text">Hide personal details in text, for this frame.</param>
    /// <param name="faces">Blur faces, for this frame.</param>
    public RedactionPlan Plan(FrameHash now, KeyFrame? before, KeyFrame? after, IEnumerable<KeyFrame> held, IEnumerable<KeyFrame> nearby,
        bool text = true, bool faces = true)
    {
        var plan = new RedactionPlan();
        if (!text && !faces) return plan;   // switched off for this stretch: the frame is recorded as it is
        bool Usable(KeyFrame? k) => k is { Failed: false } && !(faces && k.FacesFailed);
        var b = Usable(before) ? new Against(this, now, before!) : null;
        var a = Usable(after) ? new Against(this, now, after!) : null;
        if (b == null && a == null)
        {
            plan.Everything = true;
            return plan;
        }

        var uncheckedBefore = Unchecked(now, b, text);
        var uncheckedAfter = Unchecked(now, a, text);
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
        void Take(Against m, bool textAlways, bool facesAlways)
        {
            if (text)
            {
                foreach (var r in m.Key.Text)
                    foreach (int dy in Place(m, r, textAlways))
                        if (seen.Add(Offset(r, dy))) plan.Text.Add(Offset(r, dy));
                // A cut line stays on its side of the edge that cut it: a header that stays put isn't blurred.
                foreach (var c in m.Key.Cut)
                    foreach (int dy in Place(m, c.Area, textAlways))
                        if (Rectangle.Intersect(Offset(c.Area, dy), c.Within) is { Width: > 0, Height: > 0 } at && seen.Add(at)) plan.Cut.Add(at);
            }
            if (faces)
                foreach (var f in m.Key.Faces)
                {
                    var places = Place(m, f.Area, facesAlways);
                    foreach (int dy in places)
                        if (seen.Add(Offset(f.Area, dy))) plan.Faces.Add(f.Shifted(dy));
                    // Not all of it where it should be: part of it may have gone under a header that stays put, and the
                    // keyframes either side, seeing only a slice, couldn't tell it was a face. The rows still showing it
                    // exactly are covered; nothing is drawn over what's in front of it.
                    if (places.Count == 0 && !facesAlways && Showing(m, f) is { } part && seen.Add(Offset(f.Area, part.Dy)))
                        plan.Faces.Add(f.Shifted(part.Dy) with { Rows = part.Rows });
                }
        }
        if (b != null) Take(b, textAlways: true, facesAlways: true);
        if (a != null) Take(a, textAlways: true, facesAlways: true);
        // Text found a little earlier or later is hidden even if the frame shows it differently (it may be half typed);
        // faces only where they are exactly as found. A face is recognisable as soon as it's on screen, and one drawn
        // where a face used to be just adds a face-shaped smudge.
        var heldOnes = new HashSet<KeyFrame>(held.Where(k => Usable(k) && k != before && k != after));
        foreach (var k in heldOnes)
            if (k.Covers) Take(new Against(this, now, k), textAlways: true, facesAlways: false);
        foreach (var k in nearby)
            if (k.Covers && Usable(k) && k != before && k != after && !heldOnes.Contains(k))
                Take(new Against(this, now, k), textAlways: false, facesAlways: false);
        return plan;
    }

    /// <summary>
    /// How far a keyframe's finding has moved to be where this frame shows it: every move that puts it where some of what's
    /// under it, with detail, is what the keyframe had under the finding (all of it, unless <paramref name="always"/>).
    /// Each is covered. Where the page repeats itself (one card number on several rows, the same avatar down a list), more
    /// than one move fits, and the real one isn't always the one that fits best: a line half under a header that stays
    /// put has fewer tiles left to match than a copy of it lower down. Empty if it isn't in this frame. A finding that's
    /// nowhere to be seen but <paramref name="always"/> is kept where it was if something changed there that no move
    /// explains while what's around it stayed put: text being typed, say. Otherwise its spot shows something else, and
    /// blurring it would only lag behind the scroll.
    /// </summary>
    List<int> Place(Against m, Rectangle r, bool always)
    {
        var places = new List<int>();
        for (int i = 0; i < m.Moves.Length; i++)
        {
            var (x0, y0, x1, y1) = TilesOf(Offset(r, m.Moves[i]));
            if (x1 < x0) continue;
            int score = 0;
            bool all = true;
            for (int y = y0; y <= y1 && (all || always); y++)
                for (int x = x0; x <= x1; x++)
                {
                    int t = y * Cols + x;
                    if (m.Fits(t, i)) { if (!IsFlat(m.Now, t)) score++; }
                    else { all = false; if (!always) break; }
                }
            if (!always && !all) continue;
            if (score > 0) places.Add(m.Moves[i]);
        }
        if (places.Count > 0 || !always) return places;
        var (a0, b0, a1, b1) = TilesOf(r);
        if (a1 < a0) return places;
        bool changed = false;
        for (int y = b0; y <= b1 && !changed; y++)
            for (int x = a0; x <= a1 && !changed; x++)
                changed = !m.FitsAny(y * Cols + x);
        if (!changed) return places;
        // …but only where what's around it hasn't moved since that keyframe: text being typed sits still in its field.
        // Around a finding that scrolled out of sight everything moved, and keeping it would leave a blur behind.
        int ring = 0, still = 0;
        for (int y = Math.Max(0, b0 - Reach); y <= Math.Min(Rows - 1, b1 + Reach); y++)
            for (int x = Math.Max(0, a0 - Reach); x <= Math.Min(Cols - 1, a1 + Reach); x++)
            {
                if (x >= a0 && x <= a1 && y >= b0 && y <= b1) continue;
                int t = y * Cols + x;
                if (IsFlat(m.Now, t)) continue;
                ring++;
                if (m.Fits(t, 0)) still++;
            }
        if (ring == 0 || still * 2 >= ring) places.Add(0);
        return places;
    }

    /// <summary>
    /// For a face only partly where a move would put it: the move, and which rows of its blur (rows of
    /// <see cref="ShieldPatch.Area"/>, or of the face's area without a patch) show exactly what the keyframe showed
    /// there, with some detail. Null when fewer than <see cref="MinFaceRows"/> do.
    /// </summary>
    (int Dy, bool[] Rows)? Showing(Against m, FaceCover f)
    {
        var now = m.Now.Strips;
        var key = m.Key.Hash.Strips;
        if (now == null || key == null) return null;
        // Where the blur's rows are in the keyframe.
        var r = f.Patch is { } patch ? new Rectangle(patch.Area.X, patch.Area.Y + f.Moved, patch.Area.Width, patch.Area.Height) : f.Area;
        int c0 = Math.Max(0, r.X / Tile), c1 = Math.Min(Cols - 1, (r.Right - 1) / Tile);
        if (c1 < c0 || r.Height <= 0) return null;
        (int Dy, bool[] Rows)? best = null;
        int bestCount = 0;
        foreach (int dy in m.Moves)
        {
            var rows = new bool[r.Height];
            int count = 0;
            for (int j = 0; j < r.Height; j++)
            {
                int ky = r.Y + j, y = ky + dy;
                if (ky < 0 || ky >= Height || y < 0 || y >= Height) continue;
                bool detail = false, same = true;
                for (int c = c0; c <= c1 && same; c++)
                {
                    ulong a = now[c * Height + y];
                    if (a != key[c * Height + ky]) same = false;
                    else if ((a & 1) == 0) detail = true;   // a single-colour strip matches anything
                }
                if (!same || !detail) continue;
                rows[j] = true;
                // Only the face's own rows count: the blur's margin alone still showing means the face has gone.
                if (ky >= f.Area.Top && ky < f.Area.Bottom) count++;
            }
            if (count > bestCount) { bestCount = count; best = (dy, rows); }
        }
        return bestCount >= MinFaceRows ? best : null;
    }

    /// <summary>Fewer rows of a face than this showing aren't worth a blur (and could match by chance).</summary>
    const int MinFaceRows = 4;

    /// <summary>
    /// Tiles of the frame the keyframe can't vouch for: ones it never showed, the tiles around them, and lines of
    /// its text that are broken up in this frame (partly changed, or partly moved differently).
    /// </summary>
    bool[] Unchecked(FrameHash now, Against? m, bool lines)
    {
        var result = new bool[Count];
        if (m == null)
        {
            Array.Fill(result, true);
            return result;
        }
        var fits = m.All();
        for (int t = 0; t < Count; t++)
        {
            if (fits[t] != 0) continue;
            int tx = t % Cols, ty = t / Cols;
            for (int y = Math.Max(0, ty - Reach); y <= Math.Min(Rows - 1, ty + Reach); y++)
                for (int x = Math.Max(0, tx - Reach); x <= Math.Min(Cols - 1, tx + Reach); x++)
                    result[y * Cols + x] = true;
        }
        if (!lines) return result;
        foreach (var band in m.Key.Lines)
            for (int i = 0; i < m.Moves.Length; i++)
            {
                var (x0, y0, x1, y1) = TilesOf(Offset(band, m.Moves[i]));
                if (x1 < x0) continue;
                bool there = false, whole = true;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int t = y * Cols + x;
                        bool fit = ((fits[t] >> i) & 1) != 0;
                        if (fit && !IsFlat(now, t)) there = true;
                        if (!fit) whole = false;
                    }
                if (!there || whole) continue;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        result[y * Cols + x] = true;
            }
        return result;
    }

    /// <summary>
    /// A face the keyframe before already had, as it is in a new keyframe (moved, or not): the new keyframe reuses its
    /// blur, so a video never shows many different blurs of one face that could be averaged back towards it.
    /// </summary>
    public FaceCover? SameFace(FrameHash now, KeyFrame previous, Rectangle area)
    {
        if (previous.Faces.Count == 0) return null;
        var m = new Against(this, now, previous);
        foreach (var f in previous.Faces)
            for (int i = 0; i < m.Moves.Length; i++)
            {
                var moved = Offset(f.Area, m.Moves[i]);
                if (Overlap(moved, area) <= 0.7f) continue;
                var (x0, y0, x1, y1) = TilesOf(Rectangle.Union(moved, area));
                bool same = x1 >= x0;
                for (int y = y0; y <= y1 && same; y++)
                    for (int x = x0; x <= x1 && same; x++)
                        same = m.Fits(y * Cols + x, i);
                if (same) return f.Shifted(m.Moves[i]);
            }
        return null;
    }

    internal static float Overlap(Rectangle a, Rectangle b)
    {
        var i = Rectangle.Intersect(a, b);
        return i.IsEmpty ? 0 : (float)i.Width * i.Height / Math.Max(1, Math.Max(a.Width * a.Height, b.Width * b.Height));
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

    static Rectangle Offset(Rectangle r, int dy) => dy == 0 ? r : new Rectangle(r.X, r.Y + dy, r.Width, r.Height);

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
