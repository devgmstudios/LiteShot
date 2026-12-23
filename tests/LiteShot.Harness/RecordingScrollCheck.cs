using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using LiteShot.Recording;

namespace LiteShot.Harness;

/// <summary>
/// Screen recording, continued: blur that follows scrolling, and the Faces / Text switches on the recording bar.
/// </summary>
internal static partial class RecordingCheck
{
    // ───────────────────────────── the judge, with real pixels ─────────────────────────────

    /// <summary>A page under a fixed header, scrolled between two keyframes: what they found goes where it is now.</summary>
    static void Moves(Action<bool, string> check)
    {
        var view = new Size(320, 240);
        var grid = new VideoPrivacy(view);
        using var page = TallPage(new Size(view.Width, 900));
        FrameHash Frame(int scroll)
        {
            using var shot = View(page, scroll, view, header: 32);
            return grid.Hash(Pixels(shot));
        }
        var secret = new Rectangle(40, 120, 160, 18);   // a "name", where keyframe 0 saw it
        var faceArea = new Rectangle(220, 150, 60, 60);
        var k0 = new KeyFrame { Index = 0, Time = 0, Hash = Frame(0) };
        k0.Text.Add(secret);
        k0.Faces.Add(new FaceCover(faceArea, null));
        var k1 = new KeyFrame { Index = 10, Time = 10_000, Hash = Frame(60) };
        k1.Text.Add(Shift(secret, -60));
        var now = Frame(37);
        var all = new[] { k0, k1 };

        var plan = grid.Plan(now, k0, k1, all, all);
        bool follows = plan.Text.Contains(Shift(secret, -37));
        bool lags = plan.Text.Contains(secret) || plan.Text.Contains(Shift(secret, -60));
        var face = plan.Faces.FirstOrDefault();
        bool faceFollows = face != null && face.Area == Shift(faceArea, -37) && face.Moved == -37;
        check(follows && !lags && faceFollows && !plan.Everything,
            $"recording: after scrolling, a name and a face are blurred where they are now, not where the keyframes saw them " +
            $"(text at {string.Join(", ", plan.Text.Select(r => r.Y))}; face at {face?.Area.Y})");
        int unsure = plan.Unsure.Sum(r => r.Width * r.Height);
        check(unsure == 0, $"recording: a page that only scrolled between two keyframes isn't blurred as unchecked ({unsure} px² were)");
        // A keyframe further off (held: a second or so away) saw the name where this frame now shows other lines, and the
        // name itself scrolled out of sight: no blur is left behind on those lines.
        var away = new KeyFrame { Index = 20, Time = 20_000, Hash = Frame(520) };
        away.Text.Add(new Rectangle(40, 100, 160, 18));
        var withAway = grid.Plan(now, k0, k1, new[] { k0, k1, away }, new[] { k0, k1, away });
        check(!withAway.Text.Any(t => t.Y == 100),
            $"recording: a name that scrolled out of sight leaves no blur on the lines that took its place (text at {string.Join(", ", withAway.Text.Select(t => t.Y))})");
        // But an email still being typed, in a field that doesn't move, is covered where it's going to be.
        var typing = new Rectangle(40, 160, 160, 18);
        FrameHash Blanked(Rectangle area)
        {
            using var shot = View(page, 0, view, header: 32);
            using (var g = Graphics.FromImage(shot)) g.FillRectangle(Brushes.White, area);
            return grid.Hash(Pixels(shot));
        }
        var before = new KeyFrame { Index = 0, Time = 0, Hash = Blanked(typing) };
        var finished = new KeyFrame { Index = 30, Time = 15_000, Hash = Frame(0) };
        finished.Text.Add(typing);
        var typed = grid.Plan(Blanked(typing), before, before, new[] { before, finished }, new[] { before, finished });
        check(typed.Text.Contains(typing), "recording: …while an address being typed in a field that stays put is covered before it's finished");
        // A face gone half under the header (which stays put), the keyframes either side seeing only a slice of it, too
        // little to find: the keyframe that saw it whole still covers the rows that show it, and nothing over the header.
        var sliceBefore = new KeyFrame { Index = 40, Time = 40_000, Hash = Frame(150) };
        var sliceAfter = new KeyFrame { Index = 41, Time = 41_000, Hash = Frame(160) };
        var ks = new[] { k0, sliceBefore, sliceAfter };
        var halfUnder = grid.Plan(Frame(150), sliceBefore, sliceAfter, ks, ks);
        var slice = halfUnder.Faces.FirstOrDefault(f => f.Area == Shift(faceArea, -150));
        var shown = slice?.Rows;
        int firstShown = shown == null ? -1 : Array.IndexOf(shown, true), rowsShown = shown?.Count(r => r) ?? 0;
        check(shown != null && firstShown == 32 && rowsShown == faceArea.Height - 32,
            $"recording: a face half under a header that stays put is blurred where it shows, not over the header " +
            $"(rows {firstShown} on, {rowsShown} of {faceArea.Height}; header ends at 32)");
        // The same line twice on a page (one card number on several rows), a keyframe finding it, then the page scrolled so
        // the first copy is half under the header. Both copies are blurred: the copy lower down fits better (all of it
        // shows), and covering only the best fit left the half under the header readable.
        using var twice = TallPage(new Size(view.Width, 900));
        using (var g = Graphics.FromImage(twice))
        using (var row = twice.Clone(new Rectangle(0, 100, view.Width, 20), twice.PixelFormat))
            g.DrawImage(row, new Rectangle(0, 180, view.Width, 20));
        FrameHash Twice(int scroll)
        {
            using var shot = View(twice, scroll, view, header: 32);
            return grid.Hash(Pixels(shot));
        }
        var line = new Rectangle(6, 102, 220, 18);
        var sawIt = new KeyFrame { Index = 50, Time = 50_000, Hash = Twice(0) };
        sawIt.Text.Add(line);
        var scrolled = grid.Plan(Twice(80), sawIt, null, new[] { sawIt }, new[] { sawIt });
        check(scrolled.Text.Contains(Shift(line, -80)) && scrolled.Text.Contains(line),
            $"recording: a line that's on the page twice is blurred where it's half under a header too, not only on the copy " +
            $"that shows whole (text at {string.Join(", ", scrolled.Text.Select(t => t.Y))}; half under the header at {line.Y - 80})");
        var gone = grid.Plan(Frame(260), new KeyFrame { Index = 40, Time = 40_000, Hash = Frame(260) }, null, new[] { k0 }, new[] { k0 });
        check(gone.Faces.Count == 0, $"recording: …and once it has gone under the header entirely, there's no blur left ({gone.Faces.Count})");
        // A page that scrolled past anything either keyframe showed is still blurred hard.
        var far = Frame(500);
        var farPlan = grid.Plan(far, k0, k1, all, all);
        check(farPlan.Everything || farPlan.Unsure.Sum(r => r.Width * r.Height) > view.Width * (view.Height - 32) * 0.8,
            "recording: …but one that scrolled to something no keyframe showed is blurred hard");

        // The switches: each kind only while it's on; nothing at all with both off.
        var textOnly = grid.Plan(now, k0, k1, all, all, text: true, faces: false);
        var facesOnly = grid.Plan(now, k0, k1, all, all, text: false, faces: true);
        var neither = grid.Plan(now, k0, k1, all, all, text: false, faces: false);
        check(textOnly.Text.Count > 0 && textOnly.Faces.Count == 0 && facesOnly.Text.Count == 0 && facesOnly.Faces.Count > 0 && neither.IsEmpty,
            "recording: with Text or Faces switched off, only the other is blurred; with both off, nothing is");
        var noFaces = new KeyFrame { Index = 0, Time = 0, Hash = k0.Hash, FacesFailed = true };
        var none = Array.Empty<KeyFrame>();
        check(grid.Plan(k0.Hash, noFaces, null, none, none).Everything && !grid.Plan(k0.Hash, noFaces, null, none, none, text: true, faces: false).Everything,
            "recording: a keyframe the face detector failed on counts as unchecked only while faces are blurred");
    }

    static Rectangle Shift(Rectangle r, int dy) => new(r.X, r.Y + dy, r.Width, r.Height);

    /// <summary>A long page of distinct lines of text, with a noisy square standing in for a photo.</summary>
    static Bitmap TallPage(Size size)
    {
        var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        using var font = new Font("Segoe UI", 13f, GraphicsUnit.Pixel);
        for (int i = 0, y = 4; y < size.Height - 16; i++, y += 20)
            g.DrawString($"Row {i}: order {(i * 7919) % 1000} shipped to depot {(i * 31) % 97}", font, Brushes.Black, 6, y);
        var random = new Random(7);
        for (int y = 150; y < 210; y++)
            for (int x = 220; x < 280; x++)
                bmp.SetPixel(x, y, Color.FromArgb(random.Next(256), random.Next(256), random.Next(256)));
        return bmp;
    }

    static Bitmap View(Bitmap page, int scroll, Size view, int header)
    {
        var bmp = new Bitmap(view.Width, view.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.DrawImage(page, new Rectangle(0, 0, view.Width, view.Height), new Rectangle(0, scroll, view.Width, view.Height), GraphicsUnit.Pixel);
        using (var bar = new SolidBrush(Color.FromArgb(36, 40, 52))) g.FillRectangle(bar, 0, 0, view.Width, header);
        using (var font = new Font("Segoe UI Semibold", 14f, GraphicsUnit.Pixel)) g.DrawString("Orders", font, Brushes.White, 8, 6);
        return bmp;
    }

    static byte[] Pixels(Bitmap b)
    {
        var bytes = new byte[b.Width * b.Height * 4];
        var data = b.LockBits(new Rectangle(Point.Empty, b.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < b.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * b.Width * 4, b.Width * 4);
        }
        finally { b.UnlockBits(data); }
        return bytes;
    }

    // ───────────────────────────── scrolling up and down quickly ─────────────────────────────

    /// <summary>
    /// A support inbox scrolled up and down quickly (750 px a second) through the real recorder: no name, email, card or
    /// phone number, or face is readable in any frame; and the ordinary lines in between stay readable more often than
    /// when nothing follows the scroll (the blur used to lag behind, landing on the wrong lines).
    /// </summary>
    static void ScrollClip(string outDir, Action<bool, string> check)
    {
        using var face = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Faces", "site", "maya.jpg"));   // AI-generated
        if (Scene.FaceInPhoto.IsEmpty)
            using (var photo = Scene.Photo(face))
            {
                var boxes = Task.Run(() => FaceFinder.FindAsync(photo)).GetAwaiter().GetResult();
                if (boxes.Count > 0) Scene.FaceInPhoto = Rectangle.Inflate(boxes[0], -boxes[0].Width / 5, -boxes[0].Height / 5);
            }

        (double Clear, int Checked, List<string> Leaks, int Frames, RecordingResult? Result) Run(bool follow, string file, double speed = 1, Size? size = null, int slower = 0)
        {
            VideoPrivacy.FollowMoves = follow;
            try
            {
                string path = Path.Combine(outDir, file);
                File.Delete(path);
                var source = new InboxSource(face, speed, size);
                var judged = new Dictionary<long, string>();
                ScreenRecorder.Judged = (i, before, after, held, plan) =>
                {
                    int Scroll(long n) { lock (source.Scenes) return n < source.Scenes.Count ? source.Scenes[(int)n].Scroll : -1; }
                    string K(KeyFrame? k) => k == null ? "none" : $"#{k.Index} (scroll {Scroll(k.Index)}) text at [{string.Join(" ", k.Text.Select(r => $"{r.Y}-{r.Bottom}"))}]";
                    lock (judged)
                        judged[i] = $"before {K(before)}, after {K(after)}, held {string.Join(", ", held.Select(h => $"#{h.Index} ({Scroll(h.Index)})"))}; " +
                            $"blurred text at [{string.Join(" ", plan.Text.Select(r => $"{r.Y}-{r.Bottom}"))}], unsure {plan.Unsure.Count}, everything {plan.Everything}";
                };
                // What the encoder was given, frame by frame (every 4th pixel, grey): what each decoded frame shows is the
                // written frame it's closest to.
                var viewSize = size ?? ClipSize;
                var wrote = new List<(long Index, byte[] Grey)>();
                ScreenRecorder.Wrote = (index, pixels) => { var g = Grey(pixels, viewSize.Width, viewSize); lock (wrote) wrote.Add((index, g)); };
                var options = new RecordingOptions { Fps = Fps };
                // A slow PC: every scan takes this much longer, so keyframes come further apart.
                var detect = ScreenRecorder.DefaultDetector(options);
                Detector? slow = slower == 0 ? null : async frame => { var found = await detect(frame).ConfigureAwait(false); await Task.Delay(slower).ConfigureAwait(false); return found; };
                var recorder = new ScreenRecorder(source, path, options, slow);
                recorder.Start();
                Thread.Sleep(TimeSpan.FromSeconds(InboxScene.Length));
                var result = recorder.StopAsync().GetAwaiter().GetResult();
                var leaks = new List<string>();
                int clear = 0, total = 0, n = 0, other = 0;
                using var reader = new Mp4Reader(path);
                var scenes = source.Scenes;
                while (reader.Next(out _) is { } decoded)
                    using (decoded)
                    {
                        int at = n++;
                        if (at >= scenes.Count) break;
                        // A busy encoder (the GPU's, under load) can skip a frame and show another one again, blurred for
                        // its own scene: each decoded frame is measured against the scene of the written frame it shows.
                        var grey = Grey(Pixels(decoded), decoded.Width, viewSize);
                        int i = at;
                        double best = double.MaxValue;
                        lock (wrote)
                            for (int k = Math.Max(0, at - 2); k <= Math.Min(wrote.Count - 1, at + 2); k++)
                            {
                                double diff = 0;
                                for (int p = 0; p < grey.Length; p++) diff += Math.Abs(grey[p] - wrote[k].Grey[p]);
                                if (diff < best) { best = diff; i = (int)wrote[k].Index; }
                            }
                        if (i != at) other++;
                        using var original = scenes[i].Draw(out var secrets, out var plain);
                        if (follow)
                        {
                            string text = Task.Run(() => OcrService.RecognizeAsync(decoded)).GetAwaiter().GetResult().ToLowerInvariant();
                            foreach (var s in secrets)
                            {
                                if (text.Contains(s.Tell)) leaks.Add($"frame {i} ({scenes[i].Time:F2} s): OCR reads \"{s.Tell}\" ({s.Label})");
                                int cell = s.Label == "face" ? 4 : 1;
                                double kept = Detail(decoded, s.Area, cell) / Math.Max(1, Detail(original, s.Area, cell));
                                if (kept > 0.45)
                                {
                                    leaks.Add($"frame {i} ({scenes[i].Time:F2} s): the {s.Label} keeps {kept:P0} of its detail");
                                    lock (judged)
                                        Console.WriteLine($"    LEAK frame {i}, scroll {scenes[i].Scroll}, {s.Label} at {s.Area.Y}-{s.Area.Bottom}: " +
                                            (judged.TryGetValue(i, out var why) ? why : "not judged"));
                                    // How the move finder lines this frame up with frames at other scrolls.
                                    var grid = new VideoPrivacy(scenes[i].View ?? ClipSize);
                                    FrameHash HashOf(InboxScene sc) { using var bmp = sc.Draw(out _, out _); return grid.Hash(Pixels(bmp)); }
                                    var nowHash = HashOf(scenes[i]);
                                    foreach (int k in new[] { i - 15, i - 12, i - 9, i - 6, i - 3, i + 3 }.Where(k => k >= 0 && k < scenes.Count))
                                        Console.WriteLine($"      vs frame {k} (scroll {scenes[k].Scroll}, expected move {scenes[k].Scroll - scenes[i].Scroll}): " +
                                            $"moves found {string.Join(" ", grid.Moves(nowHash, HashOf(scenes[k])))}");
                                }
                            }
                        }
                        foreach (var p in plain)
                        {
                            total++;
                            if (Detail(decoded, p, 1) >= 0.8 * Detail(original, p, 1)) clear++;
                        }
                        if (follow && speed == 1 && i % 10 == 5) decoded.Save(Path.Combine(outDir, $"52-scroll-frame-{i:000}.png"), ImageFormat.Png);
                    }
                lock (wrote)
                    if (other > 0 || wrote.Count != n)
                        Console.WriteLine($"    {file}: {wrote.Count} frames written, {n} decoded; {other} decoded frames show another written frame (the encoder skipped some)");
                return (total == 0 ? 0 : clear / (double)total, total, leaks, n, result);
            }
            catch (Exception ex)
            {
                check(false, $"recording: the scrolling clip records ({ex.GetType().Name}: {ex.Message})");
                return (0, 0, new List<string>(), 0, null);
            }
            finally { VideoPrivacy.FollowMoves = true; ScreenRecorder.Judged = null; ScreenRecorder.Wrote = null; }
        }

        CutOff(face, check);
        var with = Run(follow: true, "50-scroll.mp4");
        if (with.Result is not { } r) return;
        Console.WriteLine($"    scrolling clip: {r.Frames} frames, {r.Keyframes} keyframes at {r.AverageScan.TotalMilliseconds:F0} ms, " +
            $"{r.BlurredWhole} blurred whole, {r.PartlyUnchecked} partly, {r.Skipped} skipped");
        check(with.Leaks.Count == 0, with.Leaks.Count == 0
            ? $"recording: scrolling up and down quickly, no frame shows a name, email, card or phone number, or the face ({with.Frames} frames)"
            : $"recording: scrolling quickly, {with.Leaks.Count} leaks, first: {string.Join("; ", with.Leaks.Take(4))}");
        // A full-HD screen scrolled three times as fast (2250 px a second): still nothing readable, and following the scroll is
        // what keeps the lines in between sharp (on the small clip, scans are now quick enough that even not following does).
        var fullHd = new Size(1920, 1080);
        var fast = Run(follow: true, "50-scroll-fast.mp4", speed: 3, size: fullHd);
        if (fast.Result is not { } f) return;
        Console.WriteLine($"    fast scrolling clip: {f.Frames} frames, {f.Keyframes} keyframes at {f.AverageScan.TotalMilliseconds:F0} ms, " +
            $"{f.BlurredWhole} blurred whole, {f.PartlyUnchecked} partly, {f.Skipped} skipped");
        check(fast.Leaks.Count == 0, fast.Leaks.Count == 0
            ? $"recording: a full-HD screen scrolling three times as fast, no frame shows a name, email, card or phone number, or the face ({fast.Frames} frames)"
            : $"recording: scrolling fast, {fast.Leaks.Count} leaks, first: {string.Join("; ", fast.Leaks.Take(4))}");
        // The same on a slow or busy PC: every scan 250 ms slower, so keyframes come half as often or less, and lines cut
        // off under the header or at the bottom of the screen are often seen only cut (OCR can't read those).
        var slowPc = Run(follow: true, "50-scroll-slow-pc.mp4", speed: 3, size: fullHd, slower: 250);
        if (slowPc.Result is { } sp)
        {
            Console.WriteLine($"    slow PC: {sp.Frames} frames, {sp.Keyframes} keyframes at {sp.AverageScan.TotalMilliseconds:F0} ms, {sp.BlurredWhole} blurred whole, {sp.PartlyUnchecked} partly");
            check(slowPc.Leaks.Count == 0, slowPc.Leaks.Count == 0
                ? $"recording: …and on a slow PC (scans 250 ms slower, {sp.Keyframes} keyframes), still no frame shows any of them ({slowPc.Frames} frames)"
                : $"recording: scrolling fast on a slow PC, {slowPc.Leaks.Count} leaks, first: {string.Join("; ", slowPc.Leaks.Take(4))}");
        }
        var without = Run(follow: false, "51-scroll-not-followed.mp4", speed: 3, size: fullHd);
        Console.WriteLine($"    ordinary lines left sharp: {with.Clear:P0} of {with.Checked} scrolling at 750 px/s; full HD at 2250 px/s, " +
            $"{fast.Clear:P0} of {fast.Checked} following the scroll, {without.Clear:P0} of {without.Checked} without");
        check(fast.Clear >= without.Clear + 0.10,
            $"recording: scrolling fast, following the scroll leaves ordinary lines sharp more often ({fast.Clear:P0} against {without.Clear:P0})");
    }

    /// <summary>
    /// The inbox in full HD, stopped at every scroll from 0 to 600 (3 px apart): each row whose letters are cut off under
    /// the header or by the bottom of the screen is found as a cut line, all of its ink, and nothing in between is.
    /// </summary>
    /// <summary>On its own (harness --cut): with the inbox's photo.</summary>
    internal static void CutOff(string outDir, Action<bool, string> check)
    {
        using var face = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Faces", "site", "maya.jpg"));   // AI-generated
        CutOff(face, check, outDir);
    }

    static void CutOff(Bitmap face, Action<bool, string> check, string? outDir = null)
    {
        const int Header = 64, Bottom = 1080;
        var problems = new List<string>();
        int cutRows = 0;
        for (int scroll = 0; scroll <= 600; scroll += 3)
        {
            var scene = new InboxScene(1.6 * scroll / 1200, face, 1, new Size(1920, Bottom));
            using var frame = scene.Draw(out _, out _);
            var px = Pixels(frame);
            bool Dark(int x, int y) { int i = (y * frame.Width + x) * 4; return (px[i] * 29 + px[i + 1] * 150 + px[i + 2] * 77) >> 8 < 160; }
            var cut = CutLines.Find(frame).Select(c => c.Area).ToList();
            // Rows start at 76 + 40 × row − scroll; their ink, label and value, is measured on the frame.
            for (int row = 0; row < 40; row++)
            {
                int y0 = 76 + 40 * row - scroll, y1 = y0 + 26;
                int from = Math.Max(y0, Header), to = Math.Min(y1, Bottom);
                if (to - from < 2 || (y0 >= Header && y1 <= Bottom)) continue;
                // Each piece (the label, the value; the photo from 584 is not text) on its own: columns with ink, apart by more than a few letters.
                var inked = Enumerable.Range(20, 560).Where(x => Enumerable.Range(from, to - from).Any(y => Dark(x, y))).ToList();
                var pieces = new List<(int Left, int Right)>();
                foreach (int x in inked)
                    if (pieces.Count > 0 && x - pieces[^1].Right <= 20) pieces[^1] = (pieces[^1].Left, x);
                    else pieces.Add((x, x));
                foreach (var (left, right) in pieces)
                {
                    var rowsInked = Enumerable.Range(from, to - from).Where(y => Enumerable.Range(left, right - left + 1).Any(x => Dark(x, y))).ToList();
                    int top = rowsInked.Min(), bottom = rowsInked.Max();
                    // Only letters the edge cuts (ink in the row next to it), with enough of them showing to read: 5 px of
                    // them, more than the tip of one tall letter (16 px across).
                    bool cutOff = y0 < Header ? top == Header : bottom == Bottom - 1;
                    if (!cutOff || bottom - top + 1 < 5 || right - left + 1 < 16) continue;
                    cutRows++;
                    var ink = Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
                    // Covered when the cut lines found, together, take in all of its ink.
                    var over = cut.Where(r => r.IntersectsWith(ink)).ToList();
                    bool whole = Enumerable.Range(ink.Left, ink.Width).All(x => Enumerable.Range(ink.Top, ink.Height).All(y => !Dark(x, y) || over.Any(r => r.Contains(x, y))));
                    if (!whole && problems.Count < 8)
                    {
                        problems.Add($"scroll {scroll}, row {row} ink {ink.Left}-{ink.Right} × {ink.Top}-{ink.Bottom}: found {string.Join(", ", cut.Select(r => $"{r.Left}-{r.Right} × {r.Top}-{r.Bottom}"))}");
                        if (outDir != null) frame.Save(Path.Combine(outDir, $"54-cut-lines-missed-{scroll}.png"), ImageFormat.Png);
                    }
                }
            }
            var stray = cut.Where(r => r.Top > 120 && r.Bottom < 1020).ToList();
            if (stray.Count > 0 && problems.Count < 4) problems.Add($"scroll {scroll}: found {string.Join(", ", stray.Select(r => $"{r.Left}-{r.Right} × {r.Top}-{r.Bottom}"))} mid-page");
        }
        check(problems.Count == 0 && cutRows > 0, $"recording: lines cut off under the header or by the bottom of the screen are found whole, at every scroll ({cutRows} cut rows), and nothing mid-page" +
            (problems.Count > 0 ? $" ({string.Join("; ", problems)})" : ""));
    }

    /// <summary>
    /// Every 4th pixel of the top left <paramref name="size"/> of BGRA pixels <paramref name="w"/> wide, in grey (a decoded
    /// frame can be taller: 1088 rows for 1080).
    /// </summary>
    static byte[] Grey(byte[] px, int w, Size size)
    {
        int cols = Math.Min(w, size.Width) / 4, rows = Math.Min(px.Length / 4 / w, size.Height) / 4;
        var g = new byte[(size.Width / 4) * (size.Height / 4)];
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                int o = y * (size.Width / 4) + x, i = ((y * 4) * w + x * 4) * 4;
                g[o] = (byte)((px[i] * 29 + px[i + 1] * 150 + px[i + 2] * 77) >> 8);
            }
        return g;
    }

    /// <summary>A support inbox: fixed header, then 40 rows that scroll up and down 600 px, back and forth, until 4 s.</summary>
    /// <summary>
    /// <paramref name="Speed"/> 1 scrolls 750 px a second; 3 is a quick flick of the wheel, faster than scans used to keep
    /// up with. <paramref name="View"/> is the recorded area (ClipSize unless given).
    /// </summary>
    sealed record InboxScene(double Time, Bitmap Face, double Speed = 1, Size? View = null)
    {
        Size ClipSize => View ?? RecordingCheck.ClipSize;
        public const double Length = 4.6;
        const int Top = 64, RowHeight = 40;
        static readonly string[] Names = { "Jordan Avery", "Riley Chen", "Morgan Patel", "Casey Novak", "Jamie Ortiz", "Drew Larsen", "Robin Hale", "Alex Moreno", "Sam Whitley", "Avery Quinn" };
        static readonly string[] Topics = { "Printer offline on floor 3", "Invoice needs a second approval", "VPN drops every hour",
            "Renewal quote for next year", "Laptop battery swelling", "Shared drive is full", "New starter needs access", "Meeting room screen flickers" };

        public int Scroll
        {
            get
            {
                double t = Math.Min(Time, 4.0), cycle = 1.6 / Speed, phase = t % cycle / cycle;
                return (int)Math.Round((phase < 0.5 ? phase * 2 : 2 - phase * 2) * 600);
            }
        }

        public Bitmap Draw(out List<Secret> secrets, out List<Rectangle> plain)
        {
            var found = new List<Secret>();
            var ordinary = new List<Rectangle>();
            secrets = found;
            plain = ordinary;
            var bmp = new Bitmap(ClipSize.Width, ClipSize.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.FromArgb(250, 250, 252));
            using var label = new Font("Segoe UI", 15f, GraphicsUnit.Pixel);
            using var value = new Font("Segoe UI Semibold", 18f, GraphicsUnit.Pixel);
            using var ink = new SolidBrush(Color.FromArgb(28, 28, 34));
            using var soft = new SolidBrush(Color.FromArgb(96, 100, 112));
            var content = new Rectangle(0, Top, ClipSize.Width, ClipSize.Height - Top);
            var state = g.Save();
            g.SetClip(content);
            int scroll = Scroll;
            for (int i = 0; i < 40; i++)
            {
                int y = Top + 12 + i * RowHeight - scroll;
                if (y < Top - RowHeight || y > ClipSize.Height) continue;
                string name, text;
                string? kind = null, tell = null;
                switch (i % 4)
                {
                    case 1:
                        name = "Customer"; text = Names[i / 4 % Names.Length]; kind = "name"; tell = text.Split(' ')[1].ToLowerInvariant();
                        break;
                    case 3:
                        var person = Names[i / 4 % Names.Length].ToLowerInvariant().Split(' ');
                        (name, text, kind, tell) = (i / 4 % 3) switch
                        {
                            0 => ("Email", $"{person[0]}.{person[1]}@example.com", "email", "@example"),
                            1 => ("Card", i % 8 == 3 ? "4242 4242 4242 4242" : "5555 5555 5555 4444", "card number", i % 8 == 3 ? "4242" : "5555"),
                            _ => ("Phone", $"(646) 555-01{10 + i}", "phone number", "555-01"),
                        };
                        break;
                    default:
                        name = $"#{2400 + i}"; text = Topics[i % Topics.Length];
                        break;
                }
                g.DrawString(name, label, soft, 32, y + 2);
                g.DrawString(text, value, ink, 150, y);
                var size = g.MeasureString(text, value);
                var area = Rectangle.FromLTRB(150, y, 150 + (int)size.Width, y + (int)size.Height);
                var seen = Rectangle.Intersect(area, content);
                if (kind != null)
                {
                    if (seen.Height > 8) found.Add(new Secret(kind, text, tell!, seen));
                }
                else if (seen == area) ordinary.Add(Rectangle.Inflate(area, -2, -3));
            }
            // A photo partway down, on the right.
            var photo = new Rectangle(584, Top + 12 + 7 * RowHeight - scroll, 168, 210);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            using (var picture = Scene.Photo(Face)) g.DrawImage(picture, photo);
            var faceArea = Rectangle.Intersect(new Rectangle(photo.X + Scene.FaceInPhoto.X, photo.Y + Scene.FaceInPhoto.Y, Scene.FaceInPhoto.Width, Scene.FaceInPhoto.Height), content);
            if (faceArea.Height > 24) found.Add(new Secret("face", "", "\u0000", faceArea));
            g.Restore(state);
            using (var bar = new SolidBrush(Color.FromArgb(36, 40, 52))) g.FillRectangle(bar, 0, 0, ClipSize.Width, Top);
            using (var title = new Font("Segoe UI Semibold", 22f, GraphicsUnit.Pixel)) g.DrawString("Support inbox", title, Brushes.White, 28, 16);
            return bmp;
        }
    }

    sealed class InboxSource : IFrameSource
    {
        readonly Bitmap face;
        readonly double speed;
        readonly Stopwatch clock = new();
        public List<InboxScene> Scenes { get; } = new();
        public Size Size { get; }

        public InboxSource(Bitmap face, double speed = 1, Size? size = null) => (this.face, this.speed, Size) = (face, speed, size ?? ClipSize);

        public void Grab(byte[] bgra, out PointerMark? pointer)
        {
            pointer = null;
            if (!clock.IsRunning) clock.Start();
            var scene = new InboxScene(clock.Elapsed.TotalSeconds, face, speed, Size);
            lock (Scenes) Scenes.Add(scene);
            using var bmp = scene.Draw(out _, out _);
            var data = bmp.LockBits(new Rectangle(Point.Empty, Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < Size.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, bgra, y * Size.Width * 4, Size.Width * 4);
            }
            finally { bmp.UnlockBits(data); }
        }

        public void Dispose() { }
    }

    // ───────────────────────────── the switches ─────────────────────────────

    /// <summary>
    /// Text off at 1.6 s, faces off too at 2.4 s, both back on at 3.2 s, on the first clip: each switch counts from the
    /// frames captured after it. Then the bar's own switches, drawn.
    /// </summary>
    static void Switches(string outDir, Action<bool, string> check)
    {
        using var face = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Faces", "site", "maya.jpg"));
        string path = Path.Combine(outDir, "53-switches.mp4");
        File.Delete(path);
        var source = new SceneSource(face);
        var recorder = new ScreenRecorder(source, path, new RecordingOptions { Fps = Fps, Keywords = new[] { "Project Falcon" } });
        try
        {
            recorder.Start();
            var clock = Stopwatch.StartNew();
            void At(double seconds) { while (clock.Elapsed.TotalSeconds < seconds) Thread.Sleep(5); }
            At(1.6); recorder.SetPrivacy(text: false, faces: true);
            At(2.4); recorder.SetPrivacy(text: false, faces: false);
            At(3.2); recorder.SetPrivacy(text: true, faces: true);
            At(Length);
            recorder.StopAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            check(false, $"recording: the clip with switches records ({ex.GetType().Name}: {ex.Message})");
            return;
        }

        int textOffRead = 0, textOffFrames = 0, onLeaks = 0, faceOffSharp = 0, faceOffFrames = 0, faceOnLeaks = 0;
        var problems = new List<string>();
        using (var reader = new Mp4Reader(path))
        {
            int i = 0;
            while (reader.Next(out _) is { } decoded)
                using (decoded)
                {
                    if (i >= source.Scenes.Count) break;
                    var scene = source.Scenes[i];
                    double t = scene.Time;
                    using var original = scene.Draw(out var secrets);
                    bool nameRead = Task.Run(() => OcrService.RecognizeAsync(decoded)).GetAwaiter().GetResult().ToLowerInvariant().Contains("avery");
                    var faceSecret = secrets.FirstOrDefault(s => s.Label == "face");
                    double faceKept = faceSecret == null ? 0 : Detail(decoded, faceSecret.Area, 4) / Math.Max(1, Detail(original, faceSecret.Area, 4));
                    // Away from the switches by a few frames either way (the two clocks start a frame or two apart).
                    if (t > 1.8 && t < 3.0) { textOffFrames++; if (nameRead) textOffRead++; }
                    if ((t < 1.4 || t > 3.45) && nameRead) { onLeaks++; problems.Add($"name read at {t:F2} s"); }
                    if (faceSecret != null && t > 2.6 && t < 3.0) { faceOffFrames++; if (faceKept > 0.6) faceOffSharp++; }
                    if (faceSecret != null && (t < 2.25 || t > 3.45) && faceKept > 0.45) { faceOnLeaks++; problems.Add($"face kept {faceKept:P0} at {t:F2} s"); }
                    i++;
                }
        }
        check(textOffFrames > 0 && textOffRead >= textOffFrames * 0.8 && onLeaks == 0,
            $"recording: Text switched off shows names from then on ({textOffRead} of {textOffFrames} frames), and switched back on hides them again" +
            (problems.Count > 0 ? $" ({string.Join("; ", problems.Take(3))})" : ""));
        check(faceOffFrames > 0 && faceOffSharp >= faceOffFrames * 0.8 && faceOnLeaks == 0,
            $"recording: Faces switched off shows the face from then on ({faceOffSharp} of {faceOffFrames} frames), and blurred again after");

        // The bar: its switches change the recorder, and are drawn on and off.
        var idle = new ScreenRecorder(new SceneSource(face), Path.Combine(outDir, "unused.mp4"), new RecordingOptions());
        using var bar = new RecordingBar(new Rectangle(-10000, -10000, 800, 480), idle, () => { });
        bar.Show();
        Application.DoEvents();
        bar.Toggle(faces: true);
        bool facesOff = !idle.BlurFaces && idle.HideText;
        bar.Toggle(faces: false);
        bool bothOff = !idle.BlurFaces && !idle.HideText;
        bar.Toggle(faces: true);
        bool facesBack = idle.BlurFaces && !idle.HideText;
        Application.DoEvents();
        using (var bmp = new Bitmap(bar.Width, bar.Height))
        {
            bar.DrawToBitmap(bmp, new Rectangle(Point.Empty, bar.Size));
            bmp.Save(Path.Combine(outDir, "47b-recording-bar-text-off.png"), ImageFormat.Png);
        }
        bar.Close();
        check(facesOff && bothOff && facesBack, "recording: the bar's Faces and Text switches turn blurring off and on");
    }
}
