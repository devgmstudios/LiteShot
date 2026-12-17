using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using LiteShot.Core;
using LiteShot.Recording;

namespace LiteShot.Harness;

/// <summary>
/// Screen recording. Records a short synthetic clip through the real recorder (OCR, the
/// personal-info rules, the face detector, the blur and Windows' H.264 encoder), decodes the MP4 again and checks that
/// no frame shows the made-up name, email, card number, keyword or the AI-generated face, while ordinary text stays
/// readable once the screen is still.
///   --recording        this check alone (also part of the full run)
///   --live-recording   records a window on the real screen through GDI, with a window that's left out of captures
///                      sitting inside the area (as the recording bar does over a full screen); shows windows for a few seconds
/// </summary>
internal static partial class RecordingCheck
{
    internal static readonly Size ClipSize = new(800, 480);
    const int Fps = 15;
    const double Length = 4.4;   // seconds; still from 3.0 s on

    /// <summary>A made-up detail drawn in the clip, the word OCR must never read back, and where it is.</summary>
    sealed record Secret(string Label, string Text, string Tell, Rectangle Area);

    public static void Run(string outDir, Action<bool, string> check)
    {
        Logic(check);
        Moves(check);
        WrappedCard(outDir, check);
        Visuals(outDir, check);
        Clip(outDir, check);
        ScrollClip(outDir, check);
        Switches(outDir, check);
    }

    /// <summary>
    /// Found on the practice page: a card number in a chat message that wraps after its second group. OCR reads each
    /// line on its own, and neither half is a card number; the two lines together are.
    /// </summary>
    static void WrappedCard(string outDir, Action<bool, string> check)
    {
        using var bmp = new Bitmap(420, 150, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using var font = new Font("Segoe UI", 17f, GraphicsUnit.Pixel);
            g.DrawString("Done. The client's card on file is 4242 4242", font, Brushes.Black, 16, 20);
            g.DrawString("4242 4242, expiring 12/29.", font, Brushes.Black, 16, 46);
            g.DrawString("We met in room 12", font, Brushes.Black, 16, 90);
            g.DrawString("34 people came.", font, Brushes.Black, 16, 116);
        }
        bmp.Save(Path.Combine(outDir, "39-wrapped-card.png"), ImageFormat.Png);
        var found = Task.Run(() => PersonalInfo.FindAsync(bmp, Array.Empty<string>(), faces: false)).GetAwaiter().GetResult();
        bool first = found.Any(f => f.Area.IntersectsWith(new Rectangle(300, 20, 110, 24)));
        bool second = found.Any(f => f.Area.IntersectsWith(new Rectangle(16, 46, 80, 24)));
        bool room = found.Any(f => f.Area.IntersectsWith(new Rectangle(16, 90, 400, 50)));
        check(first && second && !room, $"a card number wrapped onto the next line is hidden on both lines (first half {first}, second {second}; short numbers left alone: {!room})");

        // Also found on the practice page: an address caught while it's being typed, before its domain is on screen.
        bool Hides(string text, int word) => PersonalInfo.FindInLine(text.Split(' '), Array.Empty<string>()).Any(s => word >= s.Start && word < s.Start + s.Count);
        bool typing = Hides("Loop in daniel.reyes@ex", 2) && Hides("reach me at maya@", 3) && Hides("cc jordan.avery@example.c,", 1);
        bool mentions = !Hides("thanks @maya for this", 1) && !Hides("a @ b", 1) && !Hides("x@ sign", 0);
        check(typing && mentions, $"an address still being typed is hidden ({typing}); @mentions and a lone @ are not ({mentions})");
    }

    // ───────────────────────────── settings and the recording bar ─────────────────────────────

    /// <summary>Settings › General › Screen recording off and on, and the recording bar. Nothing is saved.</summary>
    static void Visuals(string outDir, Action<bool, string> check)
    {
        // On by default; a choice made under the old name (test copies) carries over, and the old name isn't written.
        var options = new System.Text.Json.JsonSerializerOptions { WriteIndented = true };
        bool byDefault = new AppSettings().ScreenRecording && System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}", options)!.ScreenRecording;
        var turnedOff = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"ExperimentalRecording\": false}", options)!;
        var turnedOn = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"ExperimentalRecording\": true}", options)!;
        string written = System.Text.Json.JsonSerializer.Serialize(turnedOff, options);
        check(byDefault && !turnedOff.ScreenRecording && turnedOn.ScreenRecording && !written.Contains("ExperimentalRecording") && written.Contains("\"ScreenRecording\": false"),
            $"recording: on by default ({byDefault}); a test copy's choice carries over (off {!turnedOff.ScreenRecording}, on {turnedOn.ScreenRecording}) and the old name isn't written");

        var settings = AppSettings.Current;
        bool was = settings.ScreenRecording;
        try
        {
            foreach (bool on in new[] { false, true })
            {
                settings.ScreenRecording = on;
                using var form = new SettingsForm(null!);
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-10000, -10000);
                form.Show();
                form.ShowPageAt(SettingsForm.GeneralPage);
                Application.DoEvents();
                var page = form.Controls.OfType<Panel>().First(p => p.Dock == DockStyle.Fill).Controls.OfType<Panel>().First(p => p.Visible);
                // Scroll so the Screen recording heading is at the top.
                var heading = page.Controls.OfType<Label>().First(l => l.Text == "Screen recording");
                page.AutoScrollPosition = new Point(0, heading.Top - page.AutoScrollPosition.Y - 8);
                Application.DoEvents();
                var rows = new List<string>();
                var texts = new List<string>();
                void Walk(Control c)
                {
                    foreach (Control k in c.Controls)
                    {
                        if (k is SettingRow && k.Visible) rows.Add(k.AccessibleName ?? "");
                        if (k is Label or PillButton && k.Visible) texts.Add(k.Text);
                        Walk(k);
                    }
                }
                Walk(page);
                bool shown = rows.Contains("Record shortcut") && rows.Contains("Blur faces in recordings") && rows.Contains("Start a recording");
                check(rows.Contains("Record the screen") && shown == on,
                    on ? "recording: with it on, Settings shows how to start, the shortcut and privacy options" : "recording: with it off, Settings shows only the switch");
                if (on)
                {
                    string howTo = LiteShot.Recording.RecordingPlugin.HowTo();
                    check(howTo.EndsWith("select an area, then click Record."), $"recording: Settings says how to start ({howTo})");
                    check(texts.Contains("Start recording"), "recording: Settings has a Start recording button");
                }
                using var bmp = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
                bmp.Save(Path.Combine(outDir, $"46-settings-recording-{(on ? "on" : "off")}.png"), ImageFormat.Png);
                form.Close();
            }
        }
        finally { settings.ScreenRecording = was; }

        // The capture screen: a Record button by Copy and Save while recording is on, none while it's off.
        var virt = SystemInformation.VirtualScreen;
        using (var desktop = Program.SyntheticDesktop(virt.Size))
        {
            bool labels = settings.ButtonLabels, simple = settings.SimpleLook, bright = settings.BrightMode;
            try
            {
                settings.ButtonLabels = settings.SimpleLook = settings.BrightMode = false;
                foreach (bool on in new[] { false, true })
                {
                    settings.ScreenRecording = on;
                    using var o = Program.NewOverlay(desktop, virt, new List<Rectangle>());
                    var from = new Point(virt.Width / 2 - 420, virt.Height / 2 - 260);
                    Program.Drag(o, from, new Point(from.X + 840, from.Y + 520));
                    var actions = Program.Get<LiteShot.Overlay.Toolbar>(o, "actions");
                    var groups = actions.Groups.Select(g => string.Join("+", g.Buttons.Select(b => b.Name))).ToList();
                    int at = groups.IndexOf("Record");
                    if (!on) check(at < 0, "recording: with it off, the capture screen has no Record button");
                    else
                    {
                        check(at >= 0 && at + 1 < groups.Count && groups[at + 1] == "Copy+Save",
                            $"recording: the capture screen has a Record button just before Copy and Save ({string.Join(" | ", groups)})");
                        var record = actions.Buttons.FirstOrDefault(b => b.Name == "Record");
                        var copy = actions.Buttons.FirstOrDefault(b => b.Name == "Copy");
                        check(record != null && copy != null && record.Bounds.Size == copy.Bounds.Size,
                            $"recording: the Record button is the same size as Copy ({record?.Bounds.Size} vs {copy?.Bounds.Size})");
                        var sel = Program.Get<Rectangle>(o, "sel");
                        Program.Snap(o, "48-capture-record-button", Rectangle.Inflate(Rectangle.Union(Rectangle.Round(actions.Bounds), new Rectangle(sel.Right - 300, sel.Bottom - 60, 300, 60)), 24, 24));
                        // The Simple look (the default): the name goes under the dot, as on every button. Opened to record,
                        // selecting doesn't start anything: the Record button lights up and a hint points at it.
                        settings.SimpleLook = true;
                        using var simpleOverlay = Program.NewOverlay(desktop, virt, new List<Rectangle>());
                        simpleOverlay.PickForRecording();
                        Program.Drag(simpleOverlay, from, new Point(from.X + 840, from.Y + 520));
                        var simpleActions = Program.Get<LiteShot.Overlay.Toolbar>(simpleOverlay, "actions");
                        var lit = simpleActions.Buttons.FirstOrDefault(b => b.Name == "Record");
                        string? hint = Program.Get<string?>(simpleOverlay, "flashText");
                        check(!Program.Get<bool>(simpleOverlay, "closing") && lit is { Active: true } && hint == "Click Record to start recording",
                            $"recording: opened to record, selecting an area waits for Record, which is lit, with a hint ({hint})");
                        Program.Snap(simpleOverlay, "49-capture-record-button-simple", Rectangle.Inflate(Rectangle.Round(simpleActions.Bounds), 24, 70));
                        settings.SimpleLook = false;
                    }
                }
            }
            finally
            {
                settings.ButtonLabels = labels;
                settings.SimpleLook = simple;
                settings.BrightMode = bright;
                settings.ScreenRecording = was;
            }
        }

        using var face = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Faces", "site", "maya.jpg"));
        var recorder = new ScreenRecorder(new SceneSource(face), Path.Combine(outDir, "unused.mp4"), new RecordingOptions());
        using var bar = new RecordingBar(new Rectangle(-10000, -10000, 800, 480), recorder, () => { });
        bar.Show();
        Application.DoEvents();
        using (var bmp = new Bitmap(bar.Width, bar.Height))
        {
            bar.DrawToBitmap(bmp, new Rectangle(Point.Empty, bar.Size));
            bmp.Save(Path.Combine(outDir, "47-recording-bar.png"), ImageFormat.Png);
        }
        bar.Close();
    }

    // ───────────────────────────── the frame judge, on its own ─────────────────────────────

    static void Logic(Action<bool, string> check)
    {
        var grid = new VideoPrivacy(new Size(160, 96));   // 10 × 6 tiles
        var a = new ulong[grid.Count];
        for (int i = 0; i < a.Length; i++) a[i] = (ulong)i + 1;
        KeyFrame Key(long index, ulong[] tiles) => new() { Index = index, Time = index * 1000, Hash = tiles };

        var before = Key(0, a);
        var after = Key(10, (ulong[])a.Clone());
        var plan = grid.Plan(a, before, after, Array.Empty<KeyFrame>(), new[] { before, after });
        check(plan.IsEmpty, "recording: a frame the same as both keyframes needs no blur");

        // One tile changed in between, then back: only it and its neighbours are unchecked.
        var mid = (ulong[])a.Clone();
        mid[2 * 10 + 5] = 999;
        plan = grid.Plan(mid, before, after, Array.Empty<KeyFrame>(), new[] { before, after });
        var covered = plan.Unsure.Aggregate(Rectangle.Empty, (u, r) => u.IsEmpty ? r : Rectangle.Union(u, r));
        check(!plan.Everything && covered.Contains(new Rectangle(5 * 16, 2 * 16, 16, 16)) && covered.Width <= 5 * 16 && covered.Height <= 5 * 16,
            $"recording: a change no keyframe saw is blurred, with a margin ({covered})");

        // Unchanged from the keyframe after it: that keyframe vouches for it.
        var later = Key(10, (ulong[])mid.Clone());
        plan = grid.Plan(mid, before, later, Array.Empty<KeyFrame>(), new[] { before, later });
        check(plan.IsEmpty, "recording: a change the next keyframe saw needs no extra blur");

        // A change inside a line OCR read makes the whole line unchecked (its context changed).
        var lined = Key(0, a);
        lined.Lines.Add(new Rectangle(0, 32, 160, 16));
        var typed = (ulong[])a.Clone();
        typed[2 * 10 + 9] = 777;   // the end of the line
        plan = grid.Plan(typed, lined, null, Array.Empty<KeyFrame>(), new[] { lined });
        check(plan.Unsure.Any(r => r.Contains(new Rectangle(0, 32, 16, 16))), "recording: a change at a line's end makes the whole line unchecked");

        // A finding stays while its tiles are unchanged ("sticky"), even if a later keyframe missed it.
        var found = Key(0, a);
        found.Text.Add(new Rectangle(16, 16, 40, 12));
        var missed = Key(10, (ulong[])a.Clone());
        var gone = Key(20, (ulong[])a.Clone());
        plan = grid.Plan(a, missed, gone, Array.Empty<KeyFrame>(), new[] { found, missed, gone });
        check(plan.Text.Contains(new Rectangle(16, 16, 40, 12)), "recording: a finding sticks while what's under it is unchanged");
        var moved = (ulong[])a.Clone();
        moved[1 * 10 + 1] = 555;
        plan = grid.Plan(moved, Key(10, moved), Key(20, moved), Array.Empty<KeyFrame>(), new[] { found });
        check(!plan.Text.Contains(new Rectangle(16, 16, 40, 12)), "recording: …and goes once that changes");
        // Text a keyframe just ahead found is hidden already, while it's still being typed.
        var finished = Key(20, moved);
        finished.Text.Add(new Rectangle(16, 16, 60, 12));
        plan = grid.Plan(a, Key(10, a), Key(20, moved), new[] { finished }, Array.Empty<KeyFrame>());
        check(plan.Text.Contains(new Rectangle(16, 16, 60, 12)), "recording: what a keyframe just ahead finds is hidden before it's finished");

        // Nothing checked yet, a failed scan, or most of the frame new: blur all of it.
        check(grid.Plan(a, null, null, Array.Empty<KeyFrame>(), Array.Empty<KeyFrame>()).Everything, "recording: with no keyframe yet, the whole frame is blurred");
        var failed = new KeyFrame { Index = 0, Time = 0, Hash = a, Failed = true };
        check(grid.Plan(a, failed, null, Array.Empty<KeyFrame>(), new[] { failed }).Everything, "recording: after a failed scan, the whole frame is blurred");
        var scrolled = a.Select(v => v + 5000).ToArray();
        check(grid.Plan(scrolled, before, null, Array.Empty<KeyFrame>(), new[] { before }).Everything, "recording: a frame that's mostly new is blurred whole");
    }

    // ───────────────────────────── a whole clip ─────────────────────────────

    static void Clip(string outDir, Action<bool, string> check)
    {
        string facePath = Path.Combine(AppContext.BaseDirectory, "Faces", "site", "maya.jpg");   // AI-generated, not a real person
        using var face = new Bitmap(facePath);
        var keywords = new List<string> { "Project Falcon" };
        // Where the face is inside the photo as the scene draws it: its middle is what has to lose its features.
        using (var photo = Scene.Photo(face))
        {
            var boxes = Task.Run(() => FaceFinder.FindAsync(photo)).GetAwaiter().GetResult();
            check(boxes.Count == 1, $"recording: one face in the clip's photo ({boxes.Count} found)");
            if (boxes.Count == 0) return;
            var oval = boxes[0];
            Scene.FaceInPhoto = Rectangle.Inflate(oval, -oval.Width / 5, -oval.Height / 5);
        }

        // First, the details are ones the screenshot rules find in a still frame; otherwise the clip proves nothing.
        using (var still = Scene.At(Length, face).Draw(out var secrets))
        {
            still.Save(Path.Combine(outDir, "40-recording-scene.png"), ImageFormat.Png);
            var found = Task.Run(() => PersonalInfo.FindAsync(still, keywords, faces: true)).GetAwaiter().GetResult();
            foreach (var s in secrets)
                check(found.Any(f => f.Area.IntersectsWith(s.Area)), $"recording: a screenshot of the scene finds the {s.Label}");
        }

        string path = Path.Combine(outDir, "41-recording.mp4");
        File.Delete(path);
        var source = new SceneSource(face);
        var recorder = new ScreenRecorder(source, path, new RecordingOptions { Keywords = keywords, Fps = Fps });
        RecordingResult result;
        var timer = Stopwatch.StartNew();
        try
        {
            recorder.Start();
            Thread.Sleep(TimeSpan.FromSeconds(Length));
            result = recorder.StopAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            check(false, $"recording: the clip records ({ex.GetType().Name}: {ex.Message})");
            return;
        }
        Console.WriteLine($"    recorded {result.Frames} frames in {result.Duration.TotalSeconds:F1} s, finished {timer.Elapsed.TotalSeconds - Length:F1} s after stopping; " +
            $"{result.Keyframes} keyframes, {result.AverageScan.TotalMilliseconds:F0} ms a scan; {result.BlurredWhole} frames blurred whole, " +
            $"{result.PartlyUnchecked} partly; {result.Skipped} skipped; {new FileInfo(path).Length / 1024} KB");
        check(File.Exists(path) && new FileInfo(path).Length > 10_000, "recording: an MP4 is written");
        check(result.Keyframes >= 2 && result.FailedScans == 0, $"recording: the detectors ran on {result.Keyframes} keyframes, none failed");

        var frames = new List<Bitmap>();
        try
        {
            using (var reader = new Mp4Reader(path))
            {
                check(reader.Width == ClipSize.Width && reader.Height == ClipSize.Height, $"recording: the video is {reader.Width}×{reader.Height}");
                while (reader.Next(out _) is { } frame) frames.Add(frame);
            }
            var scenes = source.Scenes;
            check(frames.Count == scenes.Count && frames.Count >= Fps * Length * 0.6,
                $"recording: every captured frame is in the video ({frames.Count} decoded, {scenes.Count} captured)");
            int n = Math.Min(frames.Count, scenes.Count);
            if (n == 0) return;

            // Orientation: the header bar is dark and at the top.
            check(Luma(frames[n - 1].GetPixel(400, 12)) < 90, "recording: frames are the right way up");

            // Every frame: no detail is readable by OCR, and each one's area has lost its fine detail.
            var leaks = new List<string>();
            double worst = 0;
            int faceFrames = 0;
            var faceFound = new List<string>();
            using var yunet = FaceFinder.UsingYuNet ? new YuNetDetector() : null;
            for (int i = 0; i < n; i++)
            {
                using var original = scenes[i].Draw(out var secrets);
                var decoded = frames[i];
                string text = Task.Run(() => OcrService.RecognizeAsync(decoded)).GetAwaiter().GetResult().ToLowerInvariant();
                foreach (var s in secrets)
                {
                    if (text.Contains(s.Tell)) leaks.Add($"frame {i}: OCR reads \"{s.Tell}\" ({s.Label})");
                    // Faces at a coarser scale: Shield blur adds fine grain on purpose, and only features matter.
                    int cell = s.Label == "face" ? 4 : 1;
                    double kept = Detail(decoded, s.Area, cell) / Math.Max(1, Detail(original, s.Area, cell));
                    worst = Math.Max(worst, kept);
                    if (kept > 0.45) leaks.Add($"frame {i}: the {s.Label} keeps {kept:P0} of its detail");
                    if (s.Label == "face" && yunet != null)
                    {
                        faceFrames++;
                        var faces = BitmapPixels.Read(decoded, (bgra, stride) => yunet.Detect(bgra, decoded.Width, decoded.Height, stride));
                        foreach (var f in faces.Where(f => Rectangle.Intersect(Rectangle.Round(f.Box), s.Area) is { Width: > 20, Height: > 20 }))
                        {
                            faceFound.Add($"frame {i} ({scenes[i].Time:F2} s) at {Rectangle.Round(f.Box)}, score {f.Score:F2}");
                            decoded.Save(Path.Combine(outDir, $"43-recording-face-frame-{i}.png"), ImageFormat.Png);
                        }
                    }
                }
            }
            check(leaks.Count == 0, leaks.Count == 0
                ? $"recording: no frame shows the name, email, card number, keyword or face (most detail kept: {worst:P0})"
                : $"recording: {leaks.Count} leaks, first: {string.Join("; ", leaks.Take(4))}");
            // Shield blur keeps a face's outline and colours on purpose, so a detector may still see a face-shaped blob; what
            // has to go is the features (checked above). Reported, not failed.
            Console.WriteLine($"    the face detector sees a face shape in {faceFound.Count} of {faceFrames} blurred frames" +
                (faceFound.Count == 0 ? "" : $" ({faceFound[0]})"));

            // While the face doesn't change, neither does its blur (many different random blurs of one face could be averaged).
            int a0 = scenes.FindIndex(sc => sc.Time >= 3.1), a1 = n - 1;
            if (a0 > 0 && a0 < a1)
            {
                using var sceneA = scenes[a0].Draw(out var at);
                var faceArea = at.First(x => x.Label == "face").Area;
                double change = Difference(frames[a0], frames[a1], faceArea);
                check(change < 3, $"recording: a still face keeps the same blur from frame to frame (mean change {change:F1})");
            }

            // Once the screen is still, what isn't personal is readable again.
            string tail = Task.Run(() => OcrService.RecognizeAsync(frames[n - 1])).GetAwaiter().GetResult();
            check(tail.Contains("Invoice 2048") && tail.Contains("Codename") && tail.Contains("Notes"),
                $"recording: ordinary text is readable at the end ({string.Join(" / ", tail.Split('\n').Select(l => l.Trim()).Take(4))} …)");

            Sheet(frames, scenes, outDir);
            Review(outDir, check, path, n);
        }
        finally
        {
            foreach (var f in frames) f.Dispose();
        }
    }

    // ───────────────────────────── the real screen ─────────────────────────────

    public static void Live(string outDir, Action<bool, string> check)
    {
        using var face = new Bitmap(Path.Combine(AppContext.BaseDirectory, "Faces", "site", "maya.jpg"));
        using (var photo = Scene.Photo(face))
        {
            var boxes = Task.Run(() => FaceFinder.FindAsync(photo)).GetAwaiter().GetResult();
            if (boxes.Count > 0) Scene.FaceInPhoto = Rectangle.Inflate(boxes[0], -boxes[0].Width / 5, -boxes[0].Height / 5);
        }
        using var still = Scene.At(Length, face).Draw(out var secrets);
        var work = Screen.PrimaryScreen!.WorkingArea;
        var area = new Rectangle(work.X + 80, work.Y + 80, ClipSize.Width, ClipSize.Height);
        using var window = new Form
        {
            FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = area, TopMost = true,
            ShowInTaskbar = false, BackgroundImage = still, BackgroundImageLayout = ImageLayout.None, AutoScaleMode = AutoScaleMode.None,
        };
        // Bright magenta, inside the recorded area, left out of captures: none of it may reach the video.
        using var hidden = new Form
        {
            FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, TopMost = true, ShowInTaskbar = false,
            Bounds = new Rectangle(area.X + 300, area.Bottom - 90, 240, 60), BackColor = Color.Magenta, AutoScaleMode = AutoScaleMode.None,
        };
        window.Show();
        hidden.Show();
        bool excluded = RecordingBar.ExcludeFromCapture(hidden.Handle);
        check(excluded, "live recording: Windows accepts leaving a window out of captures");
        Pump(TimeSpan.FromMilliseconds(600));

        string path = Path.Combine(outDir, "44-live-recording.mp4");
        File.Delete(path);
        var recorder = new ScreenRecorder(new ScreenFrameSource(area), path, new RecordingOptions { Fps = Fps, Keywords = new[] { "Project Falcon" } });
        RecordingResult result;
        try
        {
            recorder.Start();
            Pump(TimeSpan.FromSeconds(3));
            var stopping = recorder.StopAsync();
            while (!stopping.IsCompleted) Pump(TimeSpan.FromMilliseconds(50));
            result = stopping.GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            check(false, $"live recording: records ({ex.GetType().Name}: {ex.Message})");
            return;
        }
        finally
        {
            hidden.Close();
            window.Close();
        }
        Console.WriteLine($"    {result.Frames} frames, {result.Keyframes} keyframes at {result.AverageScan.TotalMilliseconds:F0} ms, {result.BlurredWhole} blurred whole");

        var leaks = new List<string>();
        int frames = 0, magenta = 0;
        string lastText = "";
        using (var reader = new Mp4Reader(path))
            while (reader.Next(out _) is { } frame)
                using (frame)
                {
                    frames++;
                    for (int y = 0; y < frame.Height; y += 3)
                        for (int x = 0; x < frame.Width; x += 3)
                        {
                            var c = frame.GetPixel(x, y);
                            if (c.R > 200 && c.B > 200 && c.G < 60) magenta++;
                        }
                    lastText = Task.Run(() => OcrService.RecognizeAsync(frame)).GetAwaiter().GetResult();
                    foreach (var sct in secrets)
                        if (lastText.ToLowerInvariant().Contains(sct.Tell)) leaks.Add($"frame {frames}: \"{sct.Tell}\"");
                    if (frames == 1) frame.Save(Path.Combine(outDir, "45-live-recording-first.png"), ImageFormat.Png);
                }
        check(frames >= Fps * 2, $"live recording: {frames} frames decoded");
        check(magenta == 0, $"live recording: the window left out of captures isn't in any frame ({magenta} magenta samples)");
        check(leaks.Count == 0, $"live recording: no personal detail is readable ({string.Join(", ", leaks.Take(3))})");
        check(lastText.Contains("Invoice 2048"), $"live recording: the window's ordinary text is recorded ({lastText.Split('\n')[0].Trim()})");
    }

    static void Pump(TimeSpan time)
    {
        var until = DateTime.UtcNow + time;
        while (DateTime.UtcNow < until)
        {
            Application.DoEvents();
            Thread.Sleep(15);
        }
    }

    // ───────────────────────────── review after Stop ─────────────────────────────

    /// <summary>
    /// The review window on the clip just recorded: it loads and plays; Keep with a box over the header for the whole clip
    /// and one over a label from 1 to 2 s puts both into the saved file and leaves nothing in the temp folder; Discard
    /// leaves no file at all; closing without choosing keeps the recording.
    /// </summary>
    static void Review(string outDir, Action<bool, string> check, string recorded, int frameCount)
    {
        string folder = Path.Combine(outDir, "kept");
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        string Temp(string name)
        {
            string t = Path.Combine(outDir, name);
            File.Copy(recorded, t, overwrite: true);
            return t;
        }
        (ReviewForm Form, Func<(string? Path, Exception? Error)?> Result) Open(string temp, string name)
        {
            (string?, Exception?)? outcome = null;
            var form = new ReviewForm(temp, folder, name, ClipSize, Fps, (p, e) => outcome = (p, e))
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-10000, -10000),
            };
            form.Show();
            return (form, () => outcome);
        }
        bool Wait(Func<bool> done, double seconds)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (!done() && DateTime.UtcNow < until) Pump(TimeSpan.FromMilliseconds(30));
            return done();
        }

        // 1. Play, add two boxes, Keep.
        string temp1 = Temp("review-1.mp4");
        var (form, result) = Open(temp1, "Recording_kept");
        check(Wait(() => form.Loaded, 60) && form.FrameCount == frameCount, $"review: the recording loads ({form.FrameCount} of {frameCount} frames)");
        form.Play();
        Pump(TimeSpan.FromMilliseconds(800));
        check(form.Playing && form.Position > TimeSpan.FromMilliseconds(400).Ticks && form.ShownFrame != null,
            $"review: it plays ({TimeSpan.FromTicks(form.Position).TotalSeconds:F2} s in after 0.8 s)");
        var header = new Rectangle(20, 8, 220, 48);
        var label = new Rectangle(26, 244, 110, 30);   // "Codename", before the scroll at 2.4 s
        form.AddBlur(new RectangleF(header.X / (float)ClipSize.Width, header.Y / (float)ClipSize.Height, header.Width / (float)ClipSize.Width, header.Height / (float)ClipSize.Height));
        var ranged = form.AddBlur(new RectangleF(label.X / (float)ClipSize.Width, label.Y / (float)ClipSize.Height, label.Width / (float)ClipSize.Width, label.Height / (float)ClipSize.Height));
        form.Seek(TimeSpan.FromSeconds(1).Ticks);
        ranged.Start = TimeSpan.FromSeconds(1).Ticks;
        ranged.End = TimeSpan.FromSeconds(2).Ticks;
        form.Seek(TimeSpan.FromSeconds(1.5).Ticks);
        Pump(TimeSpan.FromMilliseconds(100));
        using (var shot = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(shot, new Rectangle(Point.Empty, form.Size));
            shot.Save(Path.Combine(outDir, "50-review-window.png"), ImageFormat.Png);
        }
        form.Keep();
        check(Wait(() => result() != null, 120), "review: Keep finishes");
        var kept = result()?.Path;
        bool inFolder = kept != null && File.Exists(kept)
            && string.Equals(Path.GetFullPath(Path.GetDirectoryName(kept)!), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase);
        check(inFolder && !File.Exists(temp1),
            $"review: Keep saves {Path.GetFileName(kept)} to the folder (in it: {inFolder}) and leaves nothing in the temp folder (gone: {!File.Exists(temp1)})");
        if (kept != null && File.Exists(kept))
        {
            using var before = new Mp4Reader(recorded);
            using var after = new Mp4Reader(kept);
            int n = 0, headerLeaks = 0, rangeMissed = 0, rangeSpilled = 0;
            while (before.Next(out long t) is { } a)
                using (a)
                {
                    using var b = after.Next(out _);
                    if (b == null) break;
                    n++;
                    if (Detail(b, header, 1) > 0.35 * Detail(a, header, 1)) headerLeaks++;
                    double kept1 = Detail(b, label, 1) / Math.Max(0.01, Detail(a, label, 1));
                    double sec = t / (double)TimeSpan.TicksPerSecond;
                    if (sec >= 1.05 && sec <= 1.95 && kept1 > 0.4) rangeMissed++;
                    if ((sec < 0.9 || (sec > 2.1 && sec < 2.35)) && kept1 < 0.7) rangeSpilled++;
                }
            check(n == frameCount, $"review: the kept file has every frame ({n})");
            check(headerLeaks == 0, $"review: the whole-clip box blurs the header in every frame ({headerLeaks} frames still sharp)");
            check(rangeMissed == 0 && rangeSpilled == 0, $"review: the 1–2 s box blurs only from 1 to 2 s ({rangeMissed} missed, {rangeSpilled} outside)");
            using var last = new Mp4Reader(kept);
            Bitmap? final = null;
            while (last.Next(out _) is { } f) { final?.Dispose(); final = f; }
            if (final != null)
                using (final)
                {
                    string text = Task.Run(() => OcrService.RecognizeAsync(final)).GetAwaiter().GetResult();
                    check(!text.Contains("Invoice 2048") && text.Contains("Codename"), "review: in the saved file the header can't be read, the rest can");
                    final.Save(Path.Combine(outDir, "51-review-kept-last-frame.png"), ImageFormat.Png);
                }
        }

        // 2. Discard: nothing left anywhere.
        string temp2 = Temp("review-2.mp4");
        var before2 = Directory.Exists(folder) ? Directory.GetFiles(folder).Length : 0;
        (form, result) = Open(temp2, "Recording_discarded");
        Wait(() => form.Loaded, 60);
        form.Discard();
        check(Wait(() => result() != null, 30) && result()!.Value.Path == null && !File.Exists(temp2)
            && (Directory.Exists(folder) ? Directory.GetFiles(folder).Length : 0) == before2, "review: Discard deletes the recording and saves nothing");

        // 3. Trim to 1–3 s: only those frames are kept, and the video starts at 0.
        string temp4 = Temp("review-4.mp4");
        (form, result) = Open(temp4, "Recording_trimmed");
        Wait(() => form.Loaded, 60);
        form.Seek(TimeSpan.FromSeconds(1).Ticks);
        form.TrimStartHere();
        form.Seek(TimeSpan.FromSeconds(3).Ticks);
        form.TrimEndHere();
        using (var shot = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(shot, new Rectangle(Point.Empty, form.Size));
            shot.Save(Path.Combine(outDir, "52-review-trimmed.png"), ImageFormat.Png);
        }
        form.Keep();
        if (Wait(() => result() != null, 120) && result()!.Value.Path is { } trimmed && File.Exists(trimmed))
        {
            var times = new List<long>();
            Bitmap? first = null, original = null;
            using (var r = new Mp4Reader(recorded))
                while (r.Next(out long t) is { } f)
                {
                    if (t >= TimeSpan.FromSeconds(1).Ticks - TimeSpan.TicksPerSecond / Fps && t <= TimeSpan.FromSeconds(3).Ticks) times.Add(t);
                    if (original == null && times.Count == 1) original = f; else f.Dispose();
                }
            int count = 0;
            long firstTime = -1, lastTime = 0;
            using (var r = new Mp4Reader(trimmed))
                while (r.Next(out long t) is { } f)
                {
                    if (count++ == 0) { first = f; firstTime = t; } else f.Dispose();
                    lastTime = t;
                }
            double diff = first != null && original != null ? Difference(first, original, new Rectangle(0, 64, 560, 360)) : 99;
            // The encoder starts its timeline up to a frame late (reordering), as for any recording.
            check(Math.Abs(count - times.Count) <= 1 && firstTime >= 0 && firstTime <= TimeSpan.TicksPerSecond / Fps && diff < 4,
                $"review: trimming to 1–3 s keeps {count} frames (expected {times.Count}), starting at {TimeSpan.FromTicks(firstTime).TotalSeconds:F2} s with the frame from 1 s (difference {diff:F1}), {TimeSpan.FromTicks(lastTime).TotalSeconds:F2} s long");
            first?.Dispose();
            original?.Dispose();
        }
        else check(false, "review: trimming and keeping finishes");

        // 4. Closing without choosing keeps it.
        string temp3 = Temp("review-3.mp4");
        (form, result) = Open(temp3, "Recording_closed");
        form.Close();
        check(Wait(() => result() != null, 60) && result()!.Value.Path is { } closed && File.Exists(closed) && !File.Exists(temp3),
            "review: closing the window without choosing keeps the recording");
    }

    /// <summary>Some frames side by side with what was on screen, for looking at.</summary>
    static void Sheet(List<Bitmap> frames, List<Scene> scenes, string outDir)
    {
        int n = Math.Min(frames.Count, scenes.Count);
        var picks = new[] { 0, n / 5, 2 * n / 5, 3 * n / 5, n - 1 }.Distinct().ToList();
        float s = 0.5f;
        int w = (int)(ClipSize.Width * s), h = (int)(ClipSize.Height * s);
        using var sheet = new Bitmap(w * 2 + 12, picks.Count * (h + 24), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(sheet);
        g.Clear(Color.White);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        using var font = new Font("Segoe UI", 9f);
        for (int k = 0; k < picks.Count; k++)
        {
            int i = picks[k], y = k * (h + 24);
            using var original = scenes[i].Draw(out _);
            g.DrawString($"frame {i}, {scenes[i].Time:F2} s: on screen | in the video", font, Brushes.Black, 2, y + 2);
            g.DrawImage(original, new Rectangle(0, y + 20, w, h));
            g.DrawImage(frames[i], new Rectangle(w + 12, y + 20, w, h));
        }
        sheet.Save(Path.Combine(outDir, "42-recording-frames.png"), ImageFormat.Png);
    }

    static double Luma(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;

    /// <summary>Mean absolute difference in brightness between two images over an area.</summary>
    static double Difference(Bitmap a, Bitmap b, Rectangle area)
    {
        double sum = 0;
        int n = 0;
        for (int y = area.Top; y < area.Bottom; y += 2)
            for (int x = area.Left; x < area.Right; x += 2)
            {
                sum += Math.Abs(Luma(a.GetPixel(x, y)) - Luma(b.GetPixel(x, y)));
                n++;
            }
        return n == 0 ? 0 : sum / n;
    }

    /// <summary>
    /// Mean absolute difference between neighbouring cells of <paramref name="cell"/> × <paramref name="cell"/> pixels
    /// (their mean brightness): high for sharp text and faces, low once blurred.
    /// </summary>
    internal static double Detail(Bitmap b, Rectangle area, int cell)
    {
        area = Rectangle.Intersect(area, new Rectangle(Point.Empty, b.Size));
        if (area.Width < 3 || area.Height < 3) return 0;
        var data = b.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            // Row by row: a whole stride from the area's corner would run past the end of the bitmap at its bottom right.
            int row = area.Width * 4;
            var bytes = new byte[row * area.Height];
            for (int y = 0; y < area.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * row, row);
            double sum = 0;
            int count = 0;
            int cols = area.Width / cell, rows = area.Height / cell;
            if (cols < 2 || rows < 2) return 0;
            var mean = new double[cols * rows];
            for (int cy = 0; cy < rows; cy++)
                for (int cx = 0; cx < cols; cx++)
                {
                    double total = 0;
                    for (int y = cy * cell; y < (cy + 1) * cell; y++)
                        for (int x = cx * cell; x < (cx + 1) * cell; x++)
                        {
                            int o = y * row + x * 4;
                            total += (bytes[o] + 2 * bytes[o + 1] + bytes[o + 2]) / 4.0;
                        }
                    mean[cy * cols + cx] = total / (cell * cell);
                }
            for (int y = 0; y < rows - 1; y++)
                for (int x = 0; x < cols - 1; x++)
                {
                    double m = mean[y * cols + x];
                    sum += Math.Abs(mean[y * cols + x + 1] - m) + Math.Abs(mean[(y + 1) * cols + x] - m);
                    count++;
                }
            return sum / count;
        }
        finally { b.UnlockBits(data); }
    }

    // ───────────────────────────── the clip ─────────────────────────────

    /// <summary>
    /// A customer record: fixed header, then lines that scroll up 36 px at 2.4 s. A second email is typed from 1.0 to
    /// 2.0 s, a face appears at 0.6 s, and a box slides along the bottom until 3.0 s.
    /// </summary>
    sealed record Scene(double Time, Bitmap Face)
    {
        const string Typed = "Backup email: sam.lee@example.org";
        static readonly Size PhotoSize = new(168, 210);
        /// <summary>The middle of the face inside the photo (set once the face detector has found it).</summary>
        public static Rectangle FaceInPhoto;

        public static Bitmap Photo(Bitmap face)
        {
            var bmp = new Bitmap(PhotoSize.Width, PhotoSize.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(face, new Rectangle(Point.Empty, PhotoSize), CenterCrop(face.Size, PhotoSize), GraphicsUnit.Pixel);
            return bmp;
        }

        public static Scene At(double t, Bitmap face) => new(t, face);

        public Bitmap Draw(out List<Secret> secrets)
        {
            var found = new List<Secret>();
            secrets = found;
            var bmp = new Bitmap(ClipSize.Width, ClipSize.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.FromArgb(250, 250, 252));
            using var label = new Font("Segoe UI", 15f, GraphicsUnit.Pixel);
            using var value = new Font("Segoe UI Semibold", 18f, GraphicsUnit.Pixel);
            using var ink = new SolidBrush(Color.FromArgb(28, 28, 34));
            using var soft = new SolidBrush(Color.FromArgb(96, 100, 112));

            int scroll = Time >= 2.4 ? 36 : 0;
            int top = 64;
            var content = new Rectangle(0, top, ClipSize.Width, 360);
            var state = g.Save();
            g.SetClip(content);
            int y = 92 - scroll;
            void Line(string name, string text, string? secret, string? tell, int skip = 0)
            {
                g.DrawString(name, label, soft, 32, y + 2);
                g.DrawString(text, value, ink, 150, y);
                // The secret is the text after its first `skip` characters (a typed line's "Backup email: " isn't one).
                if (secret != null && text.Length > skip)
                {
                    float x0 = skip == 0 ? 0 : g.MeasureString(text[..skip], value).Width - 6;
                    var size = g.MeasureString(text, value);
                    var area = Rectangle.Intersect(Rectangle.FromLTRB(150 + (int)x0, y, 150 + (int)size.Width, y + (int)size.Height), content);
                    if (area.Height > 8 && area.Width > 4) found.Add(new Secret(secret, text, tell!, area));
                }
                y += 40;
            }
            Line("Status", "Invoice paid in full", null, null);
            Line("Customer", "Jordan Avery", "name", "avery");
            Line("Email", "jordan.avery@example.com", "email", "@example");
            Line("Card", "4242 4242 4242 4242", "card number", "4242");   // a well-known test number (passes the Luhn check)
            Line("Codename", "Project Falcon", "keyword", "falcon");
            int typed = Time < 1.0 ? 0 : Math.Min(Typed.Length, (int)((Time - 1.0) / 1.0 * Typed.Length));
            Line("Notes", Typed[..typed], "typed email", "sam.lee", skip: 14);
            if (Time >= 0.6)
            {
                var photo = new Rectangle(new Point(584, 100 - scroll), PhotoSize);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(Face, photo, CenterCrop(Face.Size, PhotoSize), GraphicsUnit.Pixel);
                var faceArea = Rectangle.Intersect(new Rectangle(photo.X + FaceInPhoto.X, photo.Y + FaceInPhoto.Y, FaceInPhoto.Width, FaceInPhoto.Height), content);
                if (faceArea.Height > 16) found.Add(new Secret("face", "", "\u0000", faceArea));
            }
            g.Restore(state);

            // Header: fixed, dark, with ordinary text that must stay readable.
            using (var bar = new SolidBrush(Color.FromArgb(36, 40, 52))) g.FillRectangle(bar, 0, 0, ClipSize.Width, top);
            using (var title = new Font("Segoe UI Semibold", 22f, GraphicsUnit.Pixel)) g.DrawString("Invoice 2048", title, Brushes.White, 28, 16);

            // A box sliding along the bottom (nothing personal: it only moves).
            double t = Math.Min(Time, 3.0);
            int bx = 40 + (int)(t / 3.0 * 560);
            using (var box = new SolidBrush(Color.FromArgb(70, 130, 230))) g.FillRectangle(box, bx, 436, 120, 28);
            return bmp;
        }

        static Rectangle CenterCrop(Size source, Size target)
        {
            float scale = Math.Max((float)target.Width / source.Width, (float)target.Height / source.Height);
            int w = (int)(target.Width / scale), h = (int)(target.Height / scale);
            return new Rectangle((source.Width - w) / 2, Math.Max(0, (source.Height - h) / 3), w, h);
        }
    }

    /// <summary>Plays the scene in real time, remembering what each grabbed frame showed.</summary>
    sealed class SceneSource : IFrameSource
    {
        readonly Bitmap face;
        readonly Stopwatch clock = new();
        public List<Scene> Scenes { get; } = new();
        public Size Size => ClipSize;

        public SceneSource(Bitmap face) => this.face = face;

        public void Grab(byte[] bgra, out PointerMark? pointer)
        {
            pointer = null;
            if (!clock.IsRunning) clock.Start();
            var scene = Scene.At(clock.Elapsed.TotalSeconds, face);
            lock (Scenes) Scenes.Add(scene);
            using var bmp = scene.Draw(out _);
            var data = bmp.LockBits(new Rectangle(Point.Empty, ClipSize), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < ClipSize.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, bgra, y * ClipSize.Width * 4, ClipSize.Width * 4);
            }
            finally { bmp.UnlockBits(data); }
        }

        public void Dispose() { }
    }
}
