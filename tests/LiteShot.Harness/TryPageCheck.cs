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
/// Opens the page in Microsoft Edge (app window, a throwaway profile, kept on top), records it for about 14 s through the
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
        ("harbor lane", "the address (blurred by hand in review)"), ("bf-00412", "the account number (blurred by hand in review)"),
    };

    public static void Run(string outDir, Action<bool, string> check, string url, string? stillsDir)
    {
        string edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");
        if (!File.Exists(edge)) { check(false, "try page: Microsoft Edge is installed"); return; }
        string profile = Path.Combine(outDir, "edge-profile");
        int port = 9333;
        var work = Screen.PrimaryScreen!.WorkingArea;
        var bounds = new Rectangle(work.X + 30, work.Y + 30, Math.Min(1560, work.Width - 60), Math.Min(1040, work.Height - 60));
        var already = Windows("Practice page");   // a copy of the page the user has open themselves isn't ours
        using var browser = Process.Start(new ProcessStartInfo(edge,
            $"--app={url} --user-data-dir=\"{profile}\" --remote-debugging-port={port} --no-first-run --no-default-browser-check " +
            "--disable-features=Translate,msEdgeSidebarV2 --hide-crash-restore-bubble") { UseShellExecute = false })!;
        IntPtr window = IntPtr.Zero;
        try
        {
            using var cdp = Cdp.Connect(port, TimeSpan.FromSeconds(25));
            check(cdp != null, "try page: Edge opens the page");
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
            var rowsBefore = Rows(cdp, dpr, area.Size);
            var recorder = new ScreenRecorder(new ScreenFrameSource(area), recorded, new RecordingOptions { Keywords = Keywords, Fps = Fps });
            recorder.Start();
            Thread.Sleep(7000);
            long scrolledAt = recorder.Elapsed.Ticks;
            cdp.Eval("window.scrollBy(0, 360); 'ok'");
            Thread.Sleep(300);
            var rowsAfter = Rows(cdp, dpr, area.Size);
            Thread.Sleep(6700);
            var result = recorder.StopAsync().GetAwaiter().GetResult();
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

            // Stills for the website session.
            var dirs = new[] { outDir, stillsDir }.Where(d => d != null).Distinct().ToList();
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

    /// <summary>Closes the test's browser window (Edge may have handed it to another process), then what was started.</summary>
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
    /// The customer record's Address and Account rows, in frame pixels. Edge's app window draws its own title bar inside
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

    /// <summary>Visible Edge windows whose title contains <paramref name="title"/>. Edge hands its windows to another
    /// process than the one started, so they're found by title and by being new.</summary>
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
            try { using var p = Process.GetProcessById((int)owner); if (p.ProcessName.Equals("msedge", StringComparison.OrdinalIgnoreCase)) found.Add(h); }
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
            int call = ++id;
            var request = JsonSerializer.Serialize(new { id = call, method = "Runtime.evaluate", @params = new { expression, returnByValue = true } });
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
                    return doc.RootElement.GetProperty("result").GetProperty("result").TryGetProperty("value", out var v) ? v.Clone() : default;
            }
        }

        public void Dispose()
        {
            try { socket.Abort(); } catch { }
            socket.Dispose();
        }
    }
}
