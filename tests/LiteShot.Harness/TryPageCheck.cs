using System.Diagnostics;
using System.Drawing.Imaging;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using LiteShot.Recording;

namespace LiteShot.Harness;

/// <summary>
/// Screen recording against the website's practice page (/try: AI-generated faces in a video call, made-up names,
/// emails, phone and test card numbers, a chat that types itself, a scrolling queue), in a real browser on this PC.
///   --try-page &lt;url&gt; [stills folder]
/// Opens the page in Google Chrome (app window, a throwaway profile, kept on top), records it for about 14 s through the
/// real recorder (scrolling the page halfway), reviews it (plays it, adds blur boxes over the address and account rows,
/// which aren't found on their own), keeps it and checks the saved file frame by frame; then checks Discard on a copy.
/// Unblurred frames are only ever in memory. Shows a browser window for about half a minute.
/// </summary>
internal static class TryPageCheck
{
    const int Fps = 15;
    static readonly string[] Keywords = { "Bluefin" };

    /// <summary>What must never be readable in the saved video (lower case), and what it is.</summary>
    static readonly (string Tell, string What)[] Secrets =
    {
        ("@example", "an email"), ("555-01", "a phone number"), ("555 01", "a phone number"),
        ("4242 4242", "a card number"), ("5555 5555", "a card number"), ("822463", "a card number"),
        ("brooks", "a name"), ("reyes", "a name"), ("lindqvist", "a name"), ("natarajan", "a name"), ("okafor", "a name"),
        ("hannah", "a name"), ("priya", "a name"), ("bluefin", "the keyword"),
        ("harbor", "the address (blurred by hand in review)"), ("riverton", "the address (blurred by hand in review)"),
        ("00412", "the account number (blurred by hand in review)"), ("7781", "the account number (blurred by hand in review)"),
    };

    public static void Run(string outDir, Action<bool, string> check, string url, string? stillsDir)
    {
        string? chrome = FindChrome();
        if (chrome == null) { check(false, "try page: Google Chrome is installed"); return; }
        Console.WriteLine($"    browser: {chrome}");
        // Its own throwaway profile, so it's a separate Chrome from any the user has open, and closing it closes only this.
        string profile = Path.Combine(outDir, "chrome-profile");
        int port = 9333;
        var work = Screen.PrimaryScreen!.WorkingArea;
        var bounds = new Rectangle(work.X + 30, work.Y + 30, Math.Min(1560, work.Width - 60), Math.Min(1040, work.Height - 60));
        var already = Windows("Practice page");   // a copy of the page the user has open themselves isn't ours
        using var browser = Process.Start(new ProcessStartInfo(chrome,
            $"--app={url} --user-data-dir=\"{profile}\" --remote-debugging-port={port} --no-first-run --no-default-browser-check " +
            "--disable-features=Translate --hide-crash-restore-bubble --disable-sync") { UseShellExecute = false })!;
        IntPtr window = IntPtr.Zero;
        try
        {
            using var cdp = Cdp.Connect(port, TimeSpan.FromSeconds(25));
            check(cdp != null, "try page: Chrome opens the page");
            if (cdp == null) return;
            var until = DateTime.UtcNow.AddSeconds(15);
            while (window == IntPtr.Zero && DateTime.UtcNow < until)
            {
                window = Windows("Practice page").FirstOrDefault(h => !already.Contains(h));
                if (window == IntPtr.Zero) Thread.Sleep(200);
            }
            check(window != IntPtr.Zero, "try page: its window is found");
            if (window == IntPtr.Zero) return;
            SetWindowPos(window, new IntPtr(-1), bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0040 /* SHOWWINDOW */);
            Thread.Sleep(1500);
            // The practice section at the top of the window; motion on even if Windows asks for less of it (Remote Desktop).
            cdp.Eval("document.querySelector('[data-try]').scrollIntoView({block:'start'});" +
                     "const b=document.querySelector('[data-try-motion]'); if (b && b.textContent.includes('Start')) b.click(); 'ok'");
            Thread.Sleep(1200);
            var area = ClientArea(window);
            double dpr = cdp.Eval("window.devicePixelRatio").GetDouble();

            // A still of the page, in memory only: where the faces are, and that the screen can be read at all.
            List<Rectangle> faces;
            var faceDetail = new Dictionary<Rectangle, double>();
            using (var raw = ScreenCapture.Capture(area, false))
            {
                double mean = MeanLuma(raw);
                check(mean > 20, $"try page: the screen can be captured (mean brightness {mean:F0}; black means the session is locked or minimized)");
                if (mean <= 20) return;
                faces = Task.Run(() => FaceFinder.FindAsync(raw)).GetAwaiter().GetResult();
                foreach (var face in faces) faceDetail[face] = RecordingCheck.Detail(raw, Rectangle.Inflate(face, -face.Width / 5, -face.Height / 5), 4);
                Console.WriteLine($"    {faces.Count} faces on the page before recording, {area.Width}×{area.Height} px");
            }

            string recorded = Path.Combine(outDir, "60-try-recording.mp4");
            File.Delete(recorded);
            var recorder = new ScreenRecorder(new ScreenFrameSource(area), recorded, new RecordingOptions { Keywords = Keywords, Fps = Fps });
            // The boxes added in review stay where they're drawn, so the window must stay put: note if anyone moves it.
            // The rows themselves move: the chat above them grows a line and shrinks again as messages are typed, and
            // the page reflows. Someone drawing the box in review sees that and draws it over all of it; so does this,
            // from where the rows actually were, every 100 ms.
            bool moved = false, scrolled = false;
            Rectangle rowsBefore = Rectangle.Empty, rowsAfter = Rectangle.Empty;
            void Watch(int ms)
            {
                var until = DateTime.UtcNow.AddMilliseconds(ms);
                while (DateTime.UtcNow < until)
                {
                    moved |= ClientArea(window) != area;
                    var rows = Rows(cdp, dpr, area.Size);
                    if (!rows.IsEmpty)
                    {
                        ref var union = ref scrolled ? ref rowsAfter : ref rowsBefore;
                        union = union.IsEmpty ? rows : Rectangle.Union(union, rows);
                    }
                    Thread.Sleep(100);
                }
            }
            Watch(300);
            recorder.Start();
            Watch(7000);
            long scrolledAt = recorder.Elapsed.Ticks;
            // The site scrolls smoothly; the test wants the page where it ends up, at once.
            cdp.Eval("window.scrollBy({ top: 360, behavior: 'instant' }); 'ok'");
            scrolled = true;
            Watch(6700);
            var result = recorder.StopAsync().GetAwaiter().GetResult();
            check(!moved, "try page: the browser window stayed where it was while recording (if it was moved, the hand-drawn boxes miss; run again without touching it)");
            Console.WriteLine($"    address and account rows after the scroll: y {rowsAfter.Top}–{rowsAfter.Bottom} over the recording (page reflow included)");
            Console.WriteLine($"    recorded {result.Frames} frames ({result.FrameSize.Width}×{result.FrameSize.Height}) in {result.Duration.TotalSeconds:F1} s; " +
                $"{result.Keyframes} scans at {result.AverageScan.TotalMilliseconds:F0} ms; {result.BlurredWhole} frames blurred whole, {result.PartlyUnchecked} partly; {result.Skipped} skipped");
            Close(browser, window);

            // Before review: the address and account rows are readable (nothing finds them on its own).
            int addressSeenAt = -1;
            ForFrames(recorded, 15, (f, i) => { if (addressSeenAt < 0 && i >= 105 && Ocr(f).Contains("harbor lane")) addressSeenAt = i; });
            Console.WriteLine(addressSeenAt >= 0 ? $"    before review the address can be read (frame {addressSeenAt}); it's blurred by hand next"
                : "    before review the address wasn't read in the frames sampled");

            // Review: plays, two boxes (one per scroll position), Keep.
            string discardCopy = Path.Combine(outDir, "61-try-discard.mp4");
            File.Copy(recorded, discardCopy, overwrite: true);
            string folder = Path.Combine(outDir, "kept-try");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            string? kept = null;
            bool decided = false;
            var review = new ReviewForm(recorded, folder, "Recording_try", result.FrameSize, Fps, (p, _) => { kept = p; decided = true; })
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-10000, -10000),
            };
            review.Show();
            Pump(() => review.Loaded, 120);
            review.Play();
            Pump(TimeSpan.FromSeconds(1));
            check(review.Loaded && review.FrameCount == result.Frames && review.Position > TimeSpan.FromMilliseconds(500).Ticks,
                $"try page: the review window loads {review.FrameCount} frames and plays");
            long margin = TimeSpan.FromMilliseconds(400).Ticks;
            foreach (var (rows, from, to) in new[] { (rowsBefore, 0L, scrolledAt + margin), (rowsAfter, scrolledAt - margin, long.MaxValue) })
            {
                var box = Rectangle.Intersect(rows, new Rectangle(Point.Empty, result.FrameSize));
                if (box.Width < 4 || box.Height < 4) continue;
                var blur = review.AddBlur(new RectangleF(box.X / (float)result.FrameSize.Width, box.Y / (float)result.FrameSize.Height,
                    box.Width / (float)result.FrameSize.Width, box.Height / (float)result.FrameSize.Height));
                blur.Start = from;
                blur.End = to;
            }
            review.Seek(TimeSpan.FromSeconds(3).Ticks);
            using (var shot = new Bitmap(review.Width, review.Height))
            {
                review.DrawToBitmap(shot, new Rectangle(Point.Empty, review.Size));
                shot.Save(Path.Combine(outDir, "62-try-review.png"), ImageFormat.Png);
            }
            review.Keep();
            Pump(() => decided, 300);
            check(kept != null && File.Exists(kept) && !File.Exists(recorded), $"try page: Keep saves {Path.GetFileName(kept)} and removes the temp copy");
            if (kept == null) return;

            // The saved file: nothing readable, faces without their features.
            var leaks = new Dictionary<string, List<int>>();
            int sampled = 0, faceFrames = 0, faceLeaks = 0;
            var stills = new List<(int Index, Bitmap Frame)>();
            int total = 0;
            ForFrames(kept, 1, (_, _) => total++);
            var want = new HashSet<int> { total / 5 / 5 * 5, total / 2 / 5 * 5, total * 4 / 5 / 5 * 5 };
            ForFrames(kept, 5, (f, i) =>
            {
                sampled++;
                string text = Ocr(f);
                foreach (var (tell, what) in Secrets)
                    if (text.Contains(tell))
                    {
                        if (!leaks.TryGetValue($"{tell} ({what})", out var at)) leaks[$"{tell} ({what})"] = at = new List<int>();
                        at.Add(i);
                    }
                if (i * TimeSpan.TicksPerSecond / Fps < scrolledAt - margin)
                    foreach (var face in faces.Where(x => x.Width >= 60))
                    {
                        faceFrames++;
                        var inner = Rectangle.Inflate(face, -face.Width / 5, -face.Height / 5);
                        if (RecordingCheck.Detail(f, inner, 4) > 0.45 * faceDetail[face]) faceLeaks++;
                    }
                if (want.Contains(i)) stills.Add((i, (Bitmap)f.Clone()));
            });
            check(leaks.Count == 0, leaks.Count == 0
                ? $"try page: OCR reads no name, email, phone or card number, keyword, address or account number in {sampled} sampled frames"
                : $"try page: readable in the saved video: {string.Join("; ", leaks.Select(l => $"{l.Key} in {l.Value.Count} of {sampled} frames, first frame {l.Value[0]}"))}");
            check(faceFrames > 0 && faceLeaks == 0, $"try page: the call's faces have lost their features in every frame ({faceLeaks} of {faceFrames} face checks still detailed)");

            // Stills for the website session; none if the window moved, since then whatever was behind it is in them.
            var dirs = new[] { outDir, stillsDir }.Where(d => d != null && !moved).Distinct().ToList();
            foreach (var (index, frame) in stills.Take(3))
                using (frame)
                    foreach (var d in dirs)
                    {
                        Directory.CreateDirectory(d!);
                        frame.Save(Path.Combine(d!, $"try-still-{TimeSpan.FromTicks(index * TimeSpan.TicksPerSecond / Fps).TotalSeconds:00.0}s.png"), ImageFormat.Png);
                    }

            // Discard on the copy: nothing left.
            bool gone = false;
            var discard = new ReviewForm(discardCopy, folder, "Recording_try_discarded", result.FrameSize, Fps, (p, _) => gone = p == null)
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-10000, -10000),
            };
            discard.Show();
            Pump(() => discard.Loaded, 120);
            int before = Directory.GetFiles(folder).Length;
            discard.Discard();
            Pump(() => gone, 60);
            check(gone && !File.Exists(discardCopy) && Directory.GetFiles(folder).Length == before, "try page: Discard leaves no file");
        }
        finally { Close(browser, window); }
    }

    /// <summary>
    /// --try-scroll &lt;url&gt;: the practice page scrolled up and down quickly with the mouse wheel (Chrome's own wheel
    /// handling, smooth scrolling and all) while recording, twice: following the scroll, and not (how it was before).
    /// Before each frame is blurred, the test notes how sharp each 16 px tile of it is and where the faces are (in memory
    /// only). Then, in the saved video: nothing personal is readable and no face keeps its features, in either; and
    /// following the scroll leaves more of the ordinary page sharp while it scrolls.
    /// </summary>
    public static void Scroll(string outDir, Action<bool, string> check, string url)
    {
        string? chrome = FindChrome();
        if (chrome == null) { check(false, "try scroll: Google Chrome is installed"); return; }
        string profile = Path.Combine(outDir, "chrome-profile");
        int port = 9334;
        var work = Screen.PrimaryScreen!.WorkingArea;
        var bounds = new Rectangle(work.X + 30, work.Y + 30, Math.Min(1560, work.Width - 60), Math.Min(1040, work.Height - 60));
        var already = Windows("Practice page");
        using var browser = Process.Start(new ProcessStartInfo(chrome,
            $"--app={url} --user-data-dir=\"{profile}\" --remote-debugging-port={port} --no-first-run --no-default-browser-check " +
            "--disable-features=Translate --hide-crash-restore-bubble --disable-sync") { UseShellExecute = false })!;
        IntPtr window = IntPtr.Zero;
        try
        {
            using var cdp = Cdp.Connect(port, TimeSpan.FromSeconds(25));
            check(cdp != null, "try scroll: Chrome opens the page");
            if (cdp == null) return;
            var until = DateTime.UtcNow.AddSeconds(15);
            while (window == IntPtr.Zero && DateTime.UtcNow < until)
            {
                window = Windows("Practice page").FirstOrDefault(h => !already.Contains(h));
                if (window == IntPtr.Zero) Thread.Sleep(200);
            }
            check(window != IntPtr.Zero, "try scroll: its window is found");
            if (window == IntPtr.Zero) return;
            SetWindowPos(window, new IntPtr(-1), bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0040);
            Thread.Sleep(1500);
            cdp.Eval("document.querySelector('[data-try]').scrollIntoView({block:'start'});" +
                     "const b=document.querySelector('[data-try-motion]'); if (b && b.textContent.includes('Start')) b.click(); 'ok'");
            Thread.Sleep(1200);
            var area = ClientArea(window);
            double innerW = cdp.Eval("innerWidth").GetDouble(), innerH = cdp.Eval("innerHeight").GetDouble();
            double start = cdp.Eval("scrollY").GetDouble();
            using (var raw = ScreenCapture.Capture(area, false))
            {
                double mean = MeanLuma(raw);
                check(mean > 20, $"try scroll: the screen can be captured (mean brightness {mean:F0}; black means the session is locked or disconnected)");
                if (mean <= 20) return;
            }

            var sharpness = new Dictionary<bool, double>();
            foreach (bool follow in new[] { true, false })
            {
                cdp.Eval($"window.scrollTo({{ top: {start.ToString(System.Globalization.CultureInfo.InvariantCulture)}, behavior: 'instant' }}); 'ok'");
                Thread.Sleep(800);
                string path = Path.Combine(outDir, follow ? "70-scroll-followed.mp4" : "71-scroll-not-followed.mp4");
                File.Delete(path);
                var source = new NotingSource(area, every: 3);
                RecordingResult result;
                long from, to;
                bool moved = false;
                VideoPrivacy.FollowMoves = follow;
                try
                {
                    var recorder = new ScreenRecorder(source, path, new RecordingOptions { Keywords = Keywords, Fps = Fps });
                    recorder.Start();
                    Thread.Sleep(1200);
                    from = recorder.Elapsed.Ticks;
                    // Up and down quickly: eight wheel notches one way, eight back, three times, a notch every 70 ms.
                    for (int round = 0; round < 3; round++)
                        foreach (int dir in new[] { 1, -1 })
                            for (int i = 0; i < 8; i++)
                            {
                                cdp.Wheel(innerW * 0.25, innerH * 0.6, dir * 100);
                                Thread.Sleep(70);
                                moved |= ClientArea(window) != area;
                            }
                    Thread.Sleep(400);
                    to = recorder.Elapsed.Ticks;
                    Thread.Sleep(1600);
                    result = recorder.StopAsync().GetAwaiter().GetResult();
                }
                finally { VideoPrivacy.FollowMoves = true; }
                string how = follow ? "following the scroll" : "not following it (as before)";
                check(!moved, $"try scroll ({how}): the window stayed where it was");
                Console.WriteLine($"    {how}: {result.Frames} frames, {result.Keyframes} scans at {result.AverageScan.TotalMilliseconds:F0} ms, " +
                    $"{result.BlurredWhole} blurred whole, {result.PartlyUnchecked} partly, {result.Skipped} skipped");

                // The saved video, against what each frame showed before it was blurred.
                var leaks = new List<string>();
                var used = new HashSet<int>();
                int sharp = 0, detailed = 0, faceChecks = 0, i2 = 0, grab = 0, checkedFrames = 0;
                string tag = follow ? "followed" : "not-followed";
                using (var reader = new Mp4Reader(path))
                    while (reader.Next(out long time) is { } decoded)
                        using (decoded)
                        {
                            int index = i2++;
                            var bytes = Bytes(decoded);
                            // The video repeats a frame when a grab comes late, so its frames and the grabs drift apart:
                            // follow along, matching each frame to the grab it looks most like, a little ahead of the last.
                            grab = Closest(source, bytes, decoded.Width, decoded.Height, grab, -2, 10);
                            if (!source.Raw.ContainsKey(grab) || !used.Add(grab)) continue;
                            var note = source.Note(grab);
                            checkedFrames++;
                            bool scrolling = time >= from && time <= to;
                            string text = Ocr(decoded);
                            int before1 = leaks.Count;
                            foreach (var (tell, what) in Secrets.Where(s => !s.What.Contains("by hand")))
                                if (text.Contains(tell)) leaks.Add($"\"{tell}\" ({what}) in frame {index} at {TimeSpan.FromTicks(time).TotalSeconds:F2} s");
                            foreach (var (face, before) in note.Faces)
                            {
                                faceChecks++;
                                double after = Detail(bytes, decoded.Width, decoded.Height, face, 4);
                                if (after > 0.45 * before) leaks.Add($"a face at {face} keeps {after / before:P0} of its detail in frame {index} at {TimeSpan.FromTicks(time).TotalSeconds:F2} s");
                            }
                            if (leaks.Count > before1)
                            {
                                decoded.Save(Path.Combine(outDir, $"73-leak-{tag}-{index:000}-video.png"), ImageFormat.Png);
                                SavePixels(source.Raw[grab], source.Size.Width, source.Size.Height, Path.Combine(outDir, $"73-leak-{tag}-{index:000}-screen-{grab:000}.png"));
                            }
                            if (scrolling)
                            {
                                // Tile by tile, on each grid's own row length (the video can be narrower than the grab).
                                var now = Tiles(bytes, decoded.Width, decoded.Height);
                                int nowCols = (decoded.Width + 15) / 16, noteCols = (source.Size.Width + 15) / 16;
                                for (int ty = 0; ty < decoded.Height / 16; ty++)
                                    for (int tx = 0; tx < Math.Min(decoded.Width, source.Size.Width) / 16; tx++)
                                    {
                                        float was = note.Tiles[ty * noteCols + tx];
                                        if (was < 6) continue;   // empty background
                                        detailed++;
                                        if (now[ty * nowCols + tx] >= 0.6 * was) sharp++;
                                    }
                                if (follow && index % 12 == 0) decoded.Save(Path.Combine(outDir, $"72-scroll-frame-{index:000}.png"), ImageFormat.Png);
                            }
                        }
                Console.WriteLine($"    {how}: {source.Count} grabs of {source.Size.Width}×{source.Size.Height}, {i2} frames in the video, {checkedFrames} matched to a kept grab and checked");
                double share = detailed == 0 ? 0 : sharp / (double)detailed;
                sharpness[follow] = share;
                check(leaks.Count == 0, leaks.Count == 0
                    ? $"try scroll ({how}): nothing personal readable and no face with its features in {checkedFrames} checked frames ({faceChecks} face checks)"
                    : $"try scroll ({how}): {leaks.Count} leaks, first: {string.Join("; ", leaks.Take(4))}");
                Console.WriteLine($"    {how}: {share:P0} of the page's detail left sharp while scrolling");
            }
            check(sharpness[true] >= sharpness[false] + 0.10,
                $"try scroll: following the scroll leaves more of the page sharp ({sharpness[true]:P0} against {sharpness[false]:P0})");
        }
        finally { Close(browser, window); }
    }

    /// <summary>
    /// The screen, keeping every few grabs as they were (memory only; the practice page shows made-up details) and a
    /// small grey copy of every grab. Grabbing stays quick: faces are looked for afterwards, in <see cref="Note"/>.
    /// </summary>
    sealed class NotingSource : IFrameSource
    {
        readonly ScreenFrameSource screen;
        readonly int every;
        int count;
        LiteShot.Core.YuNetDetector? faces;
        readonly Dictionary<int, (float[] Tiles, List<(Rectangle Face, double Detail)> Faces)> notes = new();
        /// <summary>Every grab at an eighth of the size, in grey: which grab a decoded frame came from.</summary>
        public readonly List<byte[]> Thumbs = new();
        /// <summary>Every few grabs in full: what the frame showed before it was blurred.</summary>
        public readonly Dictionary<int, byte[]> Raw = new();
        public int Count => count;
        public Size Size => screen.Size;

        public NotingSource(Rectangle area, int every)
        {
            screen = new ScreenFrameSource(area);
            this.every = every;
        }

        public void Grab(byte[] bgra, out PointerMark? pointer)
        {
            screen.Grab(bgra, out pointer);
            int index = count++;
            int w = Size.Width, h = Size.Height;
            var thumb = Thumb(bgra, w, h);
            var raw = index % every == 0 ? bgra.AsSpan(0, w * h * 4).ToArray() : null;
            lock (Raw)
            {
                Thumbs.Add(thumb);
                if (raw != null) Raw[index] = raw;
            }
        }

        /// <summary>How sharp each tile of a kept grab was, and where its faces were with how much detail.</summary>
        public (float[] Tiles, List<(Rectangle Face, double Detail)> Faces) Note(int index)
        {
            if (notes.TryGetValue(index, out var note)) return note;
            var bgra = Raw[index];
            int w = Size.Width, h = Size.Height;
            if (faces == null && FaceFinder.UsingYuNet) faces = new LiteShot.Core.YuNetDetector();
            var found = new List<(Rectangle, double)>();
            if (faces != null)
                foreach (var f in faces.Detect(bgra, w, h, w * 4))
                {
                    var box = Rectangle.Intersect(Rectangle.Round(f.Box), new Rectangle(0, 0, w, h));
                    if (box.Width < 40 || box.Height < 40) continue;
                    var inner = Rectangle.Inflate(box, -box.Width / 5, -box.Height / 5);
                    found.Add((inner, Detail(bgra, w, h, inner, 4)));
                }
            return notes[index] = (Tiles(bgra, w, h), found);
        }

        public void Dispose()
        {
            faces?.Dispose();
            screen.Dispose();
        }
    }

    static byte[] Bytes(Bitmap b)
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

    static float Luma(ReadOnlySpan<byte> bgra, int o) => (bgra[o] + 2 * bgra[o + 1] + bgra[o + 2]) / 4f;

    /// <summary>A grey eighth-size copy of the top-left <paramref name="size"/> of a frame <paramref name="w"/> wide.</summary>
    static byte[] Thumb(ReadOnlySpan<byte> bgra, int w, int h, Size? size = null)
    {
        var s = size ?? new Size(w, h);
        int tw = Math.Min(s.Width, w) / 8, th = Math.Min(s.Height, h) / 8;
        var t = new byte[(s.Width / 8) * (s.Height / 8)];
        for (int y = 0; y < th; y++)
            for (int x = 0; x < tw; x++)
                t[y * (s.Width / 8) + x] = (byte)Luma(bgra, ((y * 8 + 4) * w + x * 8 + 4) * 4);
        return t;
    }

    /// <summary>Which grab, from <paramref name="around"/> + <paramref name="lo"/> to + <paramref name="hi"/>, the decoded frame looks most like.</summary>
    static int Closest(NotingSource source, ReadOnlySpan<byte> decoded, int w, int h, int around, int lo, int hi)
    {
        // The video can be a pixel or two smaller than the grab (even sizes): compare on the grab's grid.
        var mine = Thumb(decoded, w, h, source.Size);
        int best = around;
        double bestDiff = double.MaxValue;
        for (int k = around + lo; k <= around + hi; k++)
        {
            if (k < 0 || k >= source.Thumbs.Count) continue;
            var other = source.Thumbs[k];
            double diff = 0;
            for (int i = 0; i < mine.Length; i++) diff += Math.Abs(mine[i] - other[i]);
            // On a tie (nothing moved), the grab that comes next.
            if (diff < bestDiff || (diff == bestDiff && Math.Abs(k - around - 1) < Math.Abs(best - around - 1))) { bestDiff = diff; best = k; }
        }
        return best;
    }

    static void SavePixels(byte[] bgra, int w, int h, string file)
    {
        // 32bppRgb: opaque, whatever the capture left in the alpha byte.
        using var b = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        var data = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int y = 0; y < h; y++) Marshal.Copy(bgra, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
        }
        finally { b.UnlockBits(data); }
        b.Save(file, ImageFormat.Png);
    }

    /// <summary>How sharp each 16 × 16 tile is: the mean brightness step between neighbouring pixels.</summary>
    static float[] Tiles(ReadOnlySpan<byte> bgra, int w, int h)
    {
        int cols = (w + 15) / 16, rows = (h + 15) / 16;
        var result = new float[cols * rows];
        for (int ty = 0; ty < rows; ty++)
            for (int tx = 0; tx < cols; tx++)
            {
                float sum = 0;
                int n = 0;
                for (int y = ty * 16; y < Math.Min(h - 1, ty * 16 + 16); y++)
                    for (int x = tx * 16; x < Math.Min(w - 1, tx * 16 + 16); x++)
                    {
                        int o = (y * w + x) * 4;
                        float l = Luma(bgra, o);
                        sum += Math.Abs(Luma(bgra, o + 4) - l) + Math.Abs(Luma(bgra, o + w * 4) - l);
                        n++;
                    }
                result[ty * cols + tx] = n == 0 ? 0 : sum / n;
            }
        return result;
    }

    /// <summary><see cref="RecordingCheck.Detail"/> on raw BGRA pixels.</summary>
    static double Detail(ReadOnlySpan<byte> bgra, int w, int h, Rectangle area, int cell)
    {
        area = Rectangle.Intersect(area, new Rectangle(0, 0, w, h));
        int cols = area.Width / cell, rows = area.Height / cell;
        if (cols < 2 || rows < 2) return 0;
        var mean = new double[cols * rows];
        for (int cy = 0; cy < rows; cy++)
            for (int cx = 0; cx < cols; cx++)
            {
                double total = 0;
                for (int y = area.Y + cy * cell; y < area.Y + (cy + 1) * cell; y++)
                    for (int x = area.X + cx * cell; x < area.X + (cx + 1) * cell; x++)
                        total += Luma(bgra, (y * w + x) * 4);
                mean[cy * cols + cx] = total / (cell * cell);
            }
        double sum = 0;
        int count = 0;
        for (int y = 0; y < rows - 1; y++)
            for (int x = 0; x < cols - 1; x++)
            {
                double m = mean[y * cols + x];
                sum += Math.Abs(mean[y * cols + x + 1] - m) + Math.Abs(mean[(y + 1) * cols + x] - m);
                count++;
            }
        return sum / count;
    }

    /// <summary>Closes the test's browser window, then what was started (its own profile, so never the user's Chrome).</summary>
    static void Close(Process browser, IntPtr window)
    {
        if (window != IntPtr.Zero) PostMessage(window, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
        try { if (!browser.HasExited) browser.Kill(entireProcessTree: true); } catch { }
    }

    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    /// <summary>--check-video &lt;mp4&gt;: what OCR can read of the practice page's details in a saved recording, every 5th frame.</summary>
    public static void CheckVideo(string path, Action<bool, string> check)
    {
        var leaks = new Dictionary<string, List<int>>();
        int sampled = 0;
        ForFrames(path, 5, (f, i) =>
        {
            sampled++;
            string text = Ocr(f);
            foreach (var (tell, what) in Secrets)
                if (text.Contains(tell))
                {
                    if (!leaks.TryGetValue($"{tell} ({what})", out var at)) leaks[$"{tell} ({what})"] = at = new List<int>();
                    at.Add(i);
                }
        });
        check(leaks.Count == 0, leaks.Count == 0 ? $"video: nothing readable in {sampled} sampled frames"
            : $"video: readable: {string.Join("; ", leaks.Select(l => $"{l.Key} in {l.Value.Count} of {sampled} frames (from frame {l.Value[0]})"))}");
    }

    /// <summary>
    /// The customer record's Address and Account rows, in frame pixels. The browser's app window draws its own title bar inside
    /// the window, so the page starts that far down: whatever the window has beyond the page's height is above it.
    /// </summary>
    static Rectangle Rows(Cdp cdp, double dpr, Size client)
    {
        int top = Math.Max(0, client.Height - (int)Math.Round(cdp.Eval("window.innerHeight").GetDouble() * dpr));
        var json = cdp.Eval(@"(() => {
            const terms = [...document.querySelectorAll('[data-try] dl.record dt')].filter(dt => /^(Address|Account)$/.test(dt.textContent.trim()));
            let l = 1e9, t = 1e9, r = -1e9, b = -1e9;
            for (const dt of terms) for (const e of [dt, dt.nextElementSibling]) {
              if (!e) continue;
              const box = e.getBoundingClientRect();
              l = Math.min(l, box.left); t = Math.min(t, box.top); r = Math.max(r, box.right); b = Math.max(b, box.bottom);
            }
            return JSON.stringify(terms.length ? [l, t, r, b] : []);
        })()").GetString()!;
        var v = JsonSerializer.Deserialize<double[]>(json)!;
        if (v.Length < 4) return Rectangle.Empty;
        // A little wider than the rows, so the edges of the letters are covered too.
        return Rectangle.Inflate(Rectangle.FromLTRB((int)(v[0] * dpr), top + (int)(v[1] * dpr), (int)(v[2] * dpr), top + (int)(v[3] * dpr)), 6, 4);
    }

    static void ForFrames(string path, int step, Action<Bitmap, int> each)
    {
        using var reader = new Mp4Reader(path);
        int i = 0;
        while (reader.Next(out _) is { } f)
            using (f)
            {
                if (i % step == 0) each(f, i);
                i++;
            }
    }

    static string Ocr(Bitmap b) => Task.Run(() => OcrService.RecognizeAsync(b)).GetAwaiter().GetResult().ToLowerInvariant().Replace('\n', ' ').Replace('\r', ' ');

    static double MeanLuma(Bitmap b)
    {
        double sum = 0;
        int n = 0;
        for (int y = 0; y < b.Height; y += 17)
            for (int x = 0; x < b.Width; x += 17)
            {
                var c = b.GetPixel(x, y);
                sum += (c.R + c.G + c.B) / 3.0;
                n++;
            }
        return n == 0 ? 0 : sum / n;
    }

    static void Pump(TimeSpan time)
    {
        var until = DateTime.UtcNow + time;
        while (DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(15); }
    }

    static void Pump(Func<bool> done, double seconds)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!done() && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(20); }
    }

    // ───────────────────────────── the browser window ─────────────────────────────

    /// <summary>Chrome from its App Paths entry (which also covers a copy outside Program Files), else the usual folders.</summary>
    static string? FindChrome()
    {
        foreach (var root in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
        {
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe");
            if (key?.GetValue(null) is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
        }
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData })
        {
            string p = Path.Combine(Environment.GetFolderPath(folder), @"Google\Chrome\Application\chrome.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    /// <summary>Visible Chrome windows whose title contains <paramref name="title"/>. Found by title and by being new,
    /// since the window may belong to another process than the one started.</summary>
    static List<IntPtr> Windows(string title)
    {
        var found = new List<IntPtr>();
        var text = new StringBuilder(512);
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h)) return true;
            text.Clear();
            GetWindowText(h, text, text.Capacity);
            if (!text.ToString().Contains(title)) return true;
            Native.GetWindowThreadProcessId(h, out uint owner);
            try { using var p = Process.GetProcessById((int)owner); if (p.ProcessName.Equals("chrome", StringComparison.OrdinalIgnoreCase)) found.Add(h); }
            catch (ArgumentException) { }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    static Rectangle ClientArea(IntPtr window)
    {
        GetClientRect(window, out var r);
        var origin = new Native.POINT();
        ClientToScreen(window, ref origin);
        return new Rectangle(origin.X, origin.Y, r.Right - r.Left, r.Bottom - r.Top);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out Native.RECT r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Native.POINT p);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    /// <summary>Just enough of the Chrome DevTools Protocol to run a line of script in the page.</summary>
    sealed class Cdp : IDisposable
    {
        readonly ClientWebSocket socket = new();
        int id;

        public static Cdp? Connect(int port, TimeSpan timeout)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            var until = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < until)
            {
                try
                {
                    var list = JsonDocument.Parse(http.GetStringAsync($"http://127.0.0.1:{port}/json/list").GetAwaiter().GetResult());
                    var page = list.RootElement.EnumerateArray().FirstOrDefault(e => e.GetProperty("type").GetString() == "page"
                        && (e.GetProperty("url").GetString() ?? "").Contains("/try"));
                    if (page.ValueKind == JsonValueKind.Object)
                    {
                        var cdp = new Cdp();
                        cdp.socket.ConnectAsync(new Uri(page.GetProperty("webSocketDebuggerUrl").GetString()!), CancellationToken.None).GetAwaiter().GetResult();
                        // Wait for the page to finish loading.
                        for (int i = 0; i < 50 && cdp.Eval("document.readyState").GetString() != "complete"; i++) Thread.Sleep(200);
                        return cdp;
                    }
                }
                catch { /* not up yet */ }
                Thread.Sleep(400);
            }
            return null;
        }

        public JsonElement Eval(string expression)
        {
            var result = Call("Runtime.evaluate", new { expression, returnByValue = true });
            return result.GetProperty("result").TryGetProperty("value", out var v) ? v.Clone() : default;
        }

        /// <summary>A mouse wheel turn over a point of the page (CSS pixels), as Chrome gets one from a real mouse.</summary>
        public void Wheel(double x, double y, double deltaY) =>
            Call("Input.dispatchMouseEvent", new { type = "mouseWheel", x, y, deltaX = 0, deltaY });

        /// <summary>Any DevTools command; its result, once Chrome answers.</summary>
        public JsonElement Call(string method, object parameters)
        {
            int call = ++id;
            var request = JsonSerializer.Serialize(new { id = call, method, @params = parameters });
            socket.SendAsync(Encoding.UTF8.GetBytes(request), WebSocketMessageType.Text, true, CancellationToken.None).GetAwaiter().GetResult();
            var buffer = new byte[1 << 16];
            while (true)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = socket.ReceiveAsync(buffer, CancellationToken.None).GetAwaiter().GetResult();
                    message.Write(buffer, 0, r.Count);
                } while (!r.EndOfMessage);
                using var doc = JsonDocument.Parse(message.ToArray());
                if (doc.RootElement.TryGetProperty("id", out var got) && got.GetInt32() == call)
                    return doc.RootElement.TryGetProperty("result", out var result) ? result.Clone() : default;
            }
        }

        public void Dispose()
        {
            try { socket.Abort(); } catch { }
            socket.Dispose();
        }
    }
}
