using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Reflection;
using LiteShot;
using LiteShot.Overlay;

// Drives the real capture overlay offscreen: synthetic desktop in, simulated mouse/keyboard events,
// every state rendered through the overlay's own OnPaint to PNG. Nothing touches the real screen or input.
namespace LiteShot.Harness;

internal static class Program
{
    static string outDir = "";
    static int failures;

    [STAThread]
    static int Main(string[] args)
    {
        outDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "liteshot-harness");
        Directory.CreateDirectory(outDir);
        if (args.Contains("--icons")) { IconSheet.Render(outDir); return 0; }
        int linkArg = Array.IndexOf(args, "--fortefile-link");
        if (linkArg >= 0) { Fortefile.PrintLink(args[linkArg + 1], args[linkArg + 2]); return 0; }
        if (args.Contains("--live")) { Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); LiveCaptureCheck.Run(outDir); return 0; }
        if (args.Contains("--faces")) { PrivacyAndUpdates.Faces(outDir, Check); return failures == 0 ? 0 : 1; }
        // The Rust port's comparison (Bench.cs): per-monitor DPI first, as the app sets it, so captures are physical pixels.
        if (args.Contains("--bench-scenes")) { Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Bench.Scenes(outDir, Check); return failures == 0 ? 0 : 1; }
        int accuracyArg = Array.IndexOf(args, "--accuracy");
        if (accuracyArg >= 0 && accuracyArg + 1 < args.Length)
        {
            string? Option(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            AccuracyCheck.Run(outDir, args[accuracyArg + 1], Option("--corpus"), Option("--baseline"), Check);
            return failures == 0 ? 0 : 1;
        }
        int scanArg = Array.IndexOf(args, "--scan");
        if (scanArg >= 0 && scanArg + 1 < args.Length) { Bench.Scan(args[scanArg + 1], scanArg + 2 < args.Length ? args[scanArg + 2] : null); return 0; }
        int ocrStagesArg = Array.IndexOf(args, "--ocr-stages");
        if (ocrStagesArg >= 0 && ocrStagesArg + 1 < args.Length) { Bench.OcrStages(args[ocrStagesArg + 1]); return 0; }
        int benchArg = Array.IndexOf(args, "--bench");
        if (benchArg >= 0 && benchArg + 2 < args.Length)
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Bench.Run(args[benchArg + 1], args[benchArg + 2], benchArg + 3 < args.Length && int.TryParse(args[benchArg + 3], out int times) ? times : 1);
            return 0;
        }
        if (args.Contains("--emails")) { PrivacyAndUpdates.PersonalDetails(Check); EmailListCheck.Run(outDir, Check); return failures == 0 ? 0 : 1; }
        if (args.Contains("--cut")) { RecordingCheck.CutOff(outDir, Check); return failures == 0 ? 0 : 1; }
        if (args.Contains("--names")) { PrivacyAndUpdates.NamesInTable(outDir, Check); PrivacyAndUpdates.NamesInFeed(outDir, Check); return failures == 0 ? 0 : 1; }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        if (args.Contains("--live-scroll")) { LiveScrollCheck.Run(outDir, Check); return failures == 0 ? 0 : 1; }
        if (args.Contains("--scroll")) { ScrollingCapture.Run(outDir, Check); return failures == 0 ? 0 : 1; }
        int stressArg = Array.IndexOf(args, "--review-stress");
        if (stressArg >= 0 && stressArg + 1 < args.Length)
        {
            // Before any window: an exception in a window's code is printed with everything that led to it, as the app
            // would log it, rather than shown in a dialog.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) =>
            {
                Check(false, $"review: an exception in the window: {e.Exception.GetType().Name}: {e.Exception.Message}");
                Console.WriteLine(e.Exception.StackTrace);
                Console.WriteLine("    called from:");
                Console.WriteLine(Environment.StackTrace);
            };
            RecordingCheck.ReviewStress(outDir, Check, args[stressArg + 1], stressArg + 2 < args.Length && int.TryParse(args[stressArg + 2], out int n) ? n : 30);
            return failures == 0 ? 0 : 1;
        }
        if (args.Contains("--recording")) { RecordingCheck.Run(outDir, Check); return failures == 0 ? 0 : 1; }
        if (args.Contains("--live-recording")) { RecordingCheck.Live(outDir, Check); return failures == 0 ? 0 : 1; }
        int videoArg = Array.IndexOf(args, "--check-video");
        if (videoArg >= 0 && videoArg + 1 < args.Length) { TryPageCheck.CheckVideo(args[videoArg + 1], Check); return failures == 0 ? 0 : 1; }
        int scrollArg = Array.IndexOf(args, "--try-scroll");
        if (scrollArg >= 0 && scrollArg + 1 < args.Length)
        {
            TryPageCheck.Scroll(outDir, Check, args[scrollArg + 1]);
            return failures == 0 ? 0 : 1;
        }
        int tryArg = Array.IndexOf(args, "--try-page");
        if (tryArg >= 0 && tryArg + 1 < args.Length)
        {
            TryPageCheck.Run(outDir, Check, args[tryArg + 1], tryArg + 2 < args.Length ? args[tryArg + 2] : null);
            return failures == 0 ? 0 : 1;
        }
        if (args.Contains("--ask")) { AskAiChecks.Run(outDir, Check); return failures == 0 ? 0 : 1; }
        if (args.Contains("--ask-shot"))
        {
            // Ask AI for the website: the staged dashboard with one question answered by a local stand-in. Its own run, so
            // the window gets the screen's real scaling.
            var v = SystemInformation.VirtualScreen;
            using var scene = SiteScene.Draw(v.Size, ScreenCapture.ScaleAt(new Point(v.X + v.Width / 2, v.Y + v.Height / 2)), out var layout);
            AskShot(scene.Clone(layout.Dashboard, PixelFormat.Format32bppArgb));
            return failures == 0 ? 0 : 1;
        }
        if (args.Contains("--ask-live")) { AskAiChecks.Live(Check); return failures == 0 ? 0 : 1; }
        if (args.Contains("--site-faces")) return SiteCall.Generate(outDir);
        if (args.Contains("--site-call")) { SiteCall.Render(outDir, Check); return failures == 0 ? 0 : 1; }
        if (args.Contains("--find"))
        {
            using var d = SyntheticDesktop(SystemInformation.VirtualScreen.Size);
            var lw0 = LightWindow(d.Size);
            FindOnScreen(d, SystemInformation.VirtualScreen, new List<Rectangle>(), new Point(lw0.X + 60, lw0.Y + 80), new Point(lw0.X + 820, lw0.Y + 620));
            return failures == 0 ? 0 : 1;
        }
        if (args.Contains("--bright"))
        {
            using var d = SyntheticDesktop(SystemInformation.VirtualScreen.Size);
            var lw0 = LightWindow(d.Size);
            BrightMode(d, SystemInformation.VirtualScreen, new List<Rectangle>(), new Point(lw0.X + 60, lw0.Y + 80), new Point(lw0.X + 820, lw0.Y + 620));
            return failures == 0 ? 0 : 1;
        }

        var virt = SystemInformation.VirtualScreen;
        using var desktop = SyntheticDesktop(virt.Size);
        desktop.Save(Path.Combine(outDir, "00-desktop.png"), ImageFormat.Png);

        var windows = new List<Rectangle> { DarkWindow(virt.Size), LightWindow(virt.Size) };
        windows = windows.Select(r => new Rectangle(r.X + virt.X, r.Y + virt.Y, r.Width, r.Height)).ToList();
        windows.Add(virt);
        if (args.Contains("--site")) { SiteShots(desktop, virt, windows); HowShots(virt); return 0; }

        // 1. Hover over a window: highlight, size label and loupe.
        var o = NewOverlay(desktop, virt, windows);
        var lw = LightWindow(virt.Size);
        Move(o, lw.X + 400, lw.Y + 300);
        Snap(o, "01-hover-window", Inflate(lw, 40));

        // 2. Drag a selection; toolbars appear. Hover a tool for its tooltip.
        var a = new Point(lw.X + 60, lw.Y + 80);
        var b = new Point(lw.X + 820, lw.Y + 620);
        Drag(o, a, b);
        Check(Get<bool>(o, "hasSel"), "selection exists after drag");
        var sel = Get<Rectangle>(o, "sel");
        Check(sel.Width == b.X - a.X + 1 && sel.Height == b.Y - a.Y + 1, $"selection size {sel.Size}");
        var tools = Get<Toolbar>(o, "tools");
        var arrowButton = tools.Buttons.ElementAt(2);
        Move(o, (int)(arrowButton.Bounds.X + 10), (int)(arrowButton.Bounds.Y + 10));
        Set(o, "tooltipVisible", true);
        Set(o, "hoverAnim", 1f);
        Snap(o, "02-selected", Inflate(Rectangle.Union(sel, Rectangle.Round(tools.Bounds)), 120));

        // 3. Annotate with every tool through the keyboard shortcuts and mouse.
        Key(o, Keys.A); Drag(o, P(sel, 90, 420), P(sel, 330, 250));
        Key(o, Keys.R); Drag(o, P(sel, 360, 210), P(sel, 700, 300));
        Key(o, Keys.E); Drag(o, P(sel, 420, 360), P(sel, 600, 460));
        Key(o, Keys.M); Drag(o, P(sel, 40, 118), P(sel, 420, 118));
        Key(o, Keys.B); Drag(o, P(sel, 40, 330), P(sel, 300, 380));
        Key(o, Keys.N); Click(o, P(sel, 60, 200)); Click(o, P(sel, 60, 260)); Click(o, P(sel, 640, 470));
        Key(o, Keys.P); Squiggle(o, P(sel, 480, 500), 60);
        Key(o, Keys.T); Click(o, P(sel, 380, 520));
        foreach (char c in "Ship it! Glass UI") Type(o, c);
        Key(o, Keys.Escape);
        Check(Get<List<Annotation>>(o, "shapes").Count == 10, $"annotation count {Get<List<Annotation>>(o, "shapes").Count}");
        Key(o, Keys.Control | Keys.Z);
        Check(Get<List<Annotation>>(o, "shapes").Count == 9, "undo removes the text");
        Key(o, Keys.Control | Keys.Y);
        Check(Get<List<Annotation>>(o, "shapes").Count == 10, "redo restores the text");
        Key(o, Keys.T); // toggle text tool off
        Move(o, sel.Right - 5, sel.Bottom + 400);
        Snap(o, "03-annotated", Inflate(Rectangle.Union(sel, Rectangle.Round(tools.Bounds)), 120));

        // Move a shape with no tool active, then undo it.
        var counter = Get<List<Annotation>>(o, "shapes").OfType<CounterShape>().First();
        var before = counter.Center;
        Drag(o, Point.Round(counter.Center), Point.Round(new PointF(counter.Center.X + 40, counter.Center.Y)));
        Check(Math.Abs(Get<List<Annotation>>(o, "shapes").OfType<CounterShape>().First().Center.X - before.X - 40) < 0.5f, "dragging moves a shape");
        Key(o, Keys.Control | Keys.Z);
        Check(Get<List<Annotation>>(o, "shapes").OfType<CounterShape>().First().Center == before, "undo restores the move");

        // 4. Color and size popover.
        var colorButton = Get<ToolButton>(o, "colorButton");
        Click(o, Point.Round(new PointF(colorButton.Bounds.X + colorButton.Bounds.Width / 2, colorButton.Bounds.Y + colorButton.Bounds.Height / 2)));
        Check(Get<bool>(o, "paletteOpen"), "palette opens");
        Snap(o, "04-palette", Inflate(Rectangle.Union(sel, Rectangle.Round(tools.Bounds)), 360));
        Key(o, Keys.Escape);

        // 5. The final image.
        using (var result = (Bitmap)Invoke(o, "RenderResult")!)
        {
            Check(result.Size == sel.Size, "rendered image matches the selection");
            result.Save(Path.Combine(outDir, "05-result.png"), ImageFormat.Png);
        }

        // 6. Whole screen selected: chrome moves inside and turns light over the bright document.
        Key(o, Keys.Control | Keys.A);
        Check(Get<Rectangle>(o, "sel") == new Rectangle(Point.Empty, virt.Size), "Ctrl+A selects the monitor");
        Move(o, virt.Width / 2, virt.Height / 2);
        Snap(o, "06-fullscreen", new Rectangle(virt.Width - 900, virt.Height - 700, 900, 700));
        o.Dispose();

        // 7. Reduced transparency: frosted, near-opaque glass.
        SetStatic(typeof(SystemTheme), "TransparencyEnabled", false);
        o = NewOverlay(desktop, virt, windows);
        Drag(o, a, b);
        Snap(o, "07-reduced-transparency", Inflate(Rectangle.Union(Get<Rectangle>(o, "sel"), Rectangle.Round(Get<Toolbar>(o, "tools").Bounds)), 120));
        o.Dispose();
        SetStatic(typeof(SystemTheme), "TransparencyEnabled", true);

        // 7a. Bright mode with button names: solid black bars, every button named, nothing overlapping.
        BrightMode(desktop, virt, windows, a, b);

        // 7a2. Find on screen: OCR the selection, light up every match, step through them, highlight them all.
        FindOnScreen(desktop, virt, windows, a, b);

        // 7a3. Ask AI, against a stand-in for SyncNode.
        AskAiChecks.Run(outDir, Check);

        // 7b. Output paths: OCR with the Windows engine, saving, file naming, pinning.
        using (var doc = desktop.Clone(LightWindow(virt.Size), PixelFormat.Format32bppArgb))
        {
            // Off the UI thread: blocking on the task here would deadlock its WinForms continuation.
            string text = Task.Run(() => OcrService.RecognizeAsync(doc)).GetAwaiter().GetResult();
            Check(text.Contains("Quarterly report") && text.Contains("Revenue grew"), $"OCR reads the document ({text.Split('\n')[0].Trim()} …)");

            string name = ImageOutput.BuildFileName("Shot_{yyyy-MM-dd}_{HH-mm}", new DateTime(2026, 10, 28, 9, 5, 0));
            Check(name == "Shot_2026-10-28_09-05", $"file name pattern → {name}");
            foreach (var ext in new[] { ".png", ".jpg", ".bmp" })
            {
                string path = Path.Combine(outDir, "save-test" + ext);
                ImageOutput.Save(doc, path);
                using var back = new Bitmap(path);
                Check(back.Size == doc.Size, $"saved and reloaded {ext} ({new FileInfo(path).Length / 1024} KB)");
            }

            using var pin = new PinForm((Bitmap)doc.Clone(), new Point(-5000, -5000));
            pin.Show();
            using var pinBmp = new Bitmap(pin.Width, pin.Height);
            pin.DrawToBitmap(pinBmp, new Rectangle(Point.Empty, pin.Size));
            Check(pin.Size == doc.Size, "pin window opens at the screenshot's size");
            PinTransforms(pin, doc.Size);
            pin.Close();
        }

        // 7c. New: text styling, fonts, AI and uploads.
        NewFeatures.Run(outDir, () => NewOverlay(desktop, virt, windows), LightWindow(virt.Size), Check);

        // 7c2. Scrolling capture: stitching tall pages, and editing one.
        ScrollingCapture.Run(outDir, Check);

        // 7d. Privacy (names, faces) and updates.
        int serverArg = Array.IndexOf(args, "--update-server");
        PrivacyAndUpdates.Run(outDir, d => NewOverlay(d, virt, windows), desktop, Check, serverArg >= 0 && serverArg + 1 < args.Length ? args[serverArg + 1] : null);
        // 7e. Screen recording (experimental): a synthetic clip with personal details, blurred in every frame.
        RecordingCheck.Run(outDir, Check);
        int forteArg = Array.IndexOf(args, "--fortefile-server");
        Fortefile.Run(Check, forteArg >= 0 && forteArg + 1 < args.Length ? args[forteArg + 1] : null);

        // 8. Settings window pages.
        using (var settings = new SettingsForm(null!))
        {
            settings.StartPosition = FormStartPosition.Manual;
            settings.Location = new Point(-10000, -10000);
            settings.Show();
            for (int page = 0; page < 5; page++)
            {
                Invoke(settings, "ShowPage", page);
                Application.DoEvents();
                using var bmp = new Bitmap(settings.Width, settings.Height);
                settings.DrawToBitmap(bmp, new Rectangle(Point.Empty, settings.Size));
                bmp.Save(Path.Combine(outDir, $"08-settings-{page}.png"), ImageFormat.Png);
            }
            settings.Close();
        }

        // 9. Toolbar icons at a large size, for a close look.
        using (var sheet = new Bitmap(1200, 160))
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(30, 30, 34));
            Icons.Glyph[] glyphs = { Icons.Pen, Icons.Line, Icons.Arrow, Icons.Rect, Icons.Ellipse, Icons.Marker, Icons.Text, Icons.Counter, Icons.Pixelate,
                Icons.Undo, Icons.Redo, Icons.Upload, Icons.Share, Icons.Search, Icons.Print, Icons.Pin, Icons.Ocr, Icons.Copy, Icons.Save, Icons.Close,
                Icons.Capture, Icons.Monitor, Icons.Repeat, Icons.Folder, Icons.Gear, Icons.Power, Icons.Clock };
            for (int i = 0; i < glyphs.Length; i++)
                Icons.Draw(g, new RectangleF(12 + (i % 14) * 84, 12 + (i / 14) * 76, 56, 56), Color.White, glyphs[i]);
            sheet.Save(Path.Combine(outDir, "09-icons.png"), ImageFormat.Png);
        }

        Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
        Console.WriteLine($"Output: {outDir}");
        return failures == 0 ? 0 : 1;
    }

    // ───────────────────────────── scene ─────────────────────────────

    static Rectangle DarkWindow(Size s) => new((int)(s.Width * 0.05), (int)(s.Height * 0.09), (int)(s.Width * 0.38), (int)(s.Height * 0.48));
    static Rectangle LightWindow(Size s) => new((int)(s.Width * 0.47), (int)(s.Height * 0.24), (int)(s.Width * 0.48), (int)(s.Height * 0.70));

    internal static Bitmap SyntheticDesktop(Size size)
    {
        var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        using (var wall = new LinearGradientBrush(new Rectangle(Point.Empty, size), Color.FromArgb(18, 42, 110), Color.FromArgb(120, 40, 140), 35f))
            g.FillRectangle(wall, 0, 0, size.Width, size.Height);
        var rnd = new Random(7);
        for (int i = 0; i < 14; i++)
        {
            int r = rnd.Next(120, 420);
            using var blob = new SolidBrush(Color.FromArgb(70, rnd.Next(80, 255), rnd.Next(60, 200), rnd.Next(120, 255)));
            g.FillEllipse(blob, rnd.Next(0, size.Width), rnd.Next(0, size.Height), r, r);
        }

        var dark = DarkWindow(size);
        using (var bg = new SolidBrush(Color.FromArgb(30, 30, 32))) g.FillRectangle(bg, dark);
        using (var bar = new SolidBrush(Color.FromArgb(45, 45, 48))) g.FillRectangle(bar, dark.X, dark.Y, dark.Width, 44);
        using (var mono = new Font("Consolas", 22, GraphicsUnit.Pixel))
        {
            string[] code = { "public void Capture()", "{", "    var shot = Screen.Grab();", "    overlay.Show(shot);", "    // glass toolbars", "}" };
            Color[] colors = { Color.FromArgb(86, 156, 214), Color.Gainsboro, Color.FromArgb(156, 220, 254), Color.FromArgb(220, 220, 170), Color.FromArgb(106, 153, 85), Color.Gainsboro };
            for (int i = 0; i < code.Length; i++)
                using (var b = new SolidBrush(colors[i])) g.DrawString(code[i], mono, b, dark.X + 30, dark.Y + 70 + i * 36);
        }

        var light = LightWindow(size);
        using (var bg = new SolidBrush(Color.White)) g.FillRectangle(bg, light);
        using (var bar = new SolidBrush(Color.FromArgb(243, 243, 243))) g.FillRectangle(bar, light.X, light.Y, light.Width, 44);
        using (var title = new Font("Segoe UI Semibold", 40, GraphicsUnit.Pixel))
        using (var body = new Font("Segoe UI", 24, GraphicsUnit.Pixel))
        using (var ink = new SolidBrush(Color.FromArgb(30, 30, 30)))
        using (var gray = new SolidBrush(Color.FromArgb(90, 90, 90)))
        {
            g.DrawString("Quarterly report", title, ink, light.X + 40, light.Y + 80);
            string[] lines = { "Revenue grew 24% year over year, led by the new product line.", "Customer satisfaction reached an all-time high of 92%.",
                "Account numbers 4417-1234-5678 and 9921-7765-1102 are redacted.", "Next quarter we focus on onboarding and performance.",
                "The design team shipped the glass interface refresh.", "Support tickets dropped by a third after the update." };
            for (int i = 0; i < lines.Length; i++) g.DrawString(lines[i], body, gray, light.X + 40, light.Y + 170 + i * 46);
            using var chartBrush = new SolidBrush(Color.FromArgb(10, 132, 255));
            for (int i = 0; i < 8; i++)
            {
                int h = 60 + (i * 37 % 140);
                g.FillRectangle(chartBrush, light.X + 60 + i * 70, light.Bottom - 80 - h, 44, h);
            }
        }
        using (var task = new SolidBrush(Color.FromArgb(230, 32, 32, 36))) g.FillRectangle(task, 0, size.Height - 48, size.Width, 48);
        return bmp;
    }

    // ───────────────────────────── driving the overlay ─────────────────────────────

    static void FindOnScreen(Bitmap desktop, Rectangle virt, List<Rectangle> windows, Point a, Point b)
    {
        // The matcher on its own: case, accents, phrases across words, parts of words, repeats.
        var words = new List<OcrWord>
        {
            new("Revenue", new RectangleF(0, 0, 70, 20)), new("grew", new RectangleF(80, 0, 40, 20)),
            new("year", new RectangleF(130, 0, 40, 20)), new("over", new RectangleF(180, 0, 40, 20)),
            new("year,", new RectangleF(230, 0, 50, 20)), new("café", new RectangleF(290, 0, 40, 20)),
        };
        var lines = new List<List<OcrWord>> { words };
        var grew = TextFinder.Find(lines, "grew");
        Check(grew.Count == 1 && grew[0] == new RectangleF(80, 0, 40, 20), "find: a whole word gets its own box");
        var phrase = TextFinder.Find(lines, "  REVENUE   grew ");
        Check(phrase.Count == 1 && phrase[0].Left == 0 && phrase[0].Right == 120, $"find: a phrase across words, any case and spacing ({(phrase.Count > 0 ? phrase[0] : RectangleF.Empty)})");
        var part = TextFinder.Find(lines, "venu");
        Check(part.Count == 1 && part[0].Left > 10 && part[0].Right < 66 && part[0].Width > 25, $"find: part of a word is placed by its letters ({(part.Count > 0 ? part[0] : RectangleF.Empty)})");
        var comma = TextFinder.Find(lines, "year").Last();
        Check(comma.Right > 230 + 50 * 0.8f, $"find: a trailing comma is narrow, so \"year\" in \"year,\" reaches past four fifths ({comma.Right})");
        var years = TextFinder.Find(lines, "year");
        Check(years.Count == 2 && years[0].Left < years[1].Left, "find: every repeat, left to right");
        Check(TextFinder.Find(lines, "cafe").Count == 1 && TextFinder.Find(lines, "CAFÉ").Count == 1, "find: accents and case don't matter");
        Check(TextFinder.Find(lines, " ").Count == 0 && TextFinder.Find(lines, "growth").Count == 0, "find: blank or missing text finds nothing");

        // Related words: "fish" finds salmon and trout when "fish" itself isn't there; too-general words don't.
        var fish = RelatedWords.For("fish");
        Check(fish != null && fish("Salmon,") && fish("trout") && fish("TUNA") && !fish("report") && !fish("grew"), "find: salmon, trout and tuna are kinds of fish; report isn't");
        Check(RelatedWords.For("salmon") is { } salmon && salmon("fish"), "find: fish is just broader than salmon");
        Check(RelatedWords.For("thing") == null && RelatedWords.For("zzqx") == null, "find: too general or unknown words don't light up everything");
        var menu = new List<List<OcrWord>>
        {
            new() { new("Grilled", new RectangleF(0, 0, 60, 20)), new("salmon", new RectangleF(70, 0, 60, 20)), new("and", new RectangleF(140, 0, 30, 20)), new("trout", new RectangleF(180, 0, 50, 20)) },
            new() { new("Tuna", new RectangleF(0, 40, 45, 20)), new("salad", new RectangleF(55, 40, 45, 20)) },
        };
        var kinds = TextFinder.FindRelated(menu, "fish");
        Check(kinds.Count == 3 && kinds[0].Left == 70 && kinds[2].Top == 40, $"find: related words come back in reading order ({kinds.Count})");
        Check(TextFinder.FindRelated(menu, "grilled fish").Count == 0, "find: related words are for single words only");

        // In the overlay, on a menu: no "fish" on it, so its fish light up in blue.
        using (var menuShot = (Bitmap)desktop.Clone())
        {
            var lw0 = LightWindow(desktop.Size);
            using (var g = Graphics.FromImage(menuShot))
            using (var font = new Font("Segoe UI", 30, GraphicsUnit.Pixel))
            {
                g.FillRectangle(Brushes.White, lw0.X + 60, lw0.Y + 300, 700, 200);
                g.DrawString("Tonight: grilled salmon and trout tacos.", font, Brushes.Black, lw0.X + 80, lw0.Y + 330);
                g.DrawString("Lunch: tuna salad with lemon.", font, Brushes.Black, lw0.X + 80, lw0.Y + 400);
            }
            var mo = NewOverlay(menuShot, virt, windows);
            Drag(mo, new Point(lw0.X + 60, lw0.Y + 300), new Point(lw0.X + 760, lw0.Y + 500));
            Key(mo, Keys.Control | Keys.F);
            var menuScan = Get<Task<List<List<OcrWord>>>>(mo, "findScan");
            menuScan.Wait(TimeSpan.FromSeconds(30));
            Get<TextBox>(mo, "findBox").Text = "fish";
            Invoke(mo, "UpdateFindHits");
            var fishHits = Get<List<RectangleF>>(mo, "findHits");
            string status = (string)mo.GetType().GetProperty("FindStatus", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(mo)!;
            Check(fishHits.Count == 3 && Get<bool>(mo, "findRelated") && status == "1 of 3 related", $"find: \"fish\" lights up salmon, trout and tuna in blue ({fishHits.Count}, {status})");
            Snap(mo, "07f-find-related", Inflate(Rectangle.Union(Get<Rectangle>(mo, "sel"), Rectangle.Round(Get<RectangleF>(mo, "findRect"))), 40));
            Get<TextBox>(mo, "findBox").Text = "salmon";
            Invoke(mo, "UpdateFindHits");
            Check(Get<List<RectangleF>>(mo, "findHits").Count == 1 && !Get<bool>(mo, "findRelated"), "find: an exact match wins over related words");
            mo.Dispose();
        }

        // In the overlay, on the synthetic report.
        var o = NewOverlay(desktop, virt, windows);
        Drag(o, a, b);
        var sel = Get<Rectangle>(o, "sel");
        Key(o, Keys.Control | Keys.F);
        Check(Get<bool>(o, "findOpen"), "find: Ctrl+F opens the find bar");
        var scan = Get<Task<List<List<OcrWord>>>>(o, "findScan");
        Check(scan.Wait(TimeSpan.FromSeconds(30)) && scan.IsCompletedSuccessfully, "find: the selection is read");
        var box = Get<TextBox>(o, "findBox");
        List<RectangleF> Hits(string query)
        {
            box.Text = query;
            Invoke(o, "UpdateFindHits");
            return Get<List<RectangleF>>(o, "findHits");
        }
        var hits = Hits("year");
        // "Revenue grew 24% year over year, …" is the first body line, drawn at the window's top + 170.
        var lw = LightWindow(desktop.Size);
        bool onLine = hits.All(h => h.Top > lw.Y + 160 && h.Bottom < lw.Y + 215);
        Check(hits.Count == 2 && onLine && hits.All(h => sel.Contains(Rectangle.Round(h))), $"find: \"year\" lights up twice on its line ({hits.Count})");
        Check(Get<int>(o, "findIndex") == 0, "find: the first match is current");
        Key(o, Keys.Enter);
        Check(Get<int>(o, "findIndex") == 1, "find: Enter goes to the next match");
        Key(o, Keys.Enter);
        Check(Get<int>(o, "findIndex") == 0, "find: and wraps around");
        Key(o, Keys.Shift | Keys.Enter);
        Check(Get<int>(o, "findIndex") == 1, "find: Shift+Enter goes back");
        Snap(o, "07d-find-on-screen", Inflate(Rectangle.Union(sel, Rectangle.Round(Get<RectangleF>(o, "findRect"))), 60));
        Check(Hits("glass interface").Count == 1, "find: a two-word phrase");
        Check(Hits("REDACTED").Count == 1, "find: any case");
        Check(Hits("zebra crossing").Count == 0 && (string)o.GetType().GetProperty("FindStatus", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(o)! == "No matches",
            "find: says when nothing matches");

        // Highlight all: one highlighter stroke per match, undoable, and the bar closes.
        Hits("year");
        int before = Get<List<Annotation>>(o, "shapes").Count;
        Key(o, Keys.Control | Keys.Enter);
        var marks = Get<List<Annotation>>(o, "shapes").Skip(before).OfType<StrokeShape>().ToList();
        Check(marks.Count == 2 && marks.All(m => m.Highlighter) && !Get<bool>(o, "findOpen"), "find: Highlight all marks both matches and closes the bar");
        using (var result = (Bitmap)Invoke(o, "RenderResult")!)
            result.Save(Path.Combine(outDir, "07e-find-highlighted.png"), ImageFormat.Png);
        Key(o, Keys.Control | Keys.Z);
        Check(Get<List<Annotation>>(o, "shapes").Count == before, "find: one undo takes the highlights away");

        // Esc closes the bar, not the capture.
        Key(o, Keys.Control | Keys.F);
        Key(o, Keys.Escape);
        Check(!Get<bool>(o, "findOpen") && !Get<bool>(o, "closing"), "find: Esc closes only the find bar");
        o.Dispose();

        // With nothing selected, Ctrl+F looks through the whole screen under the pointer.
        o = NewOverlay(desktop, virt, windows);
        Move(o, lw.X + 100, lw.Y + 100);
        Key(o, Keys.Control | Keys.F);
        Check(Get<bool>(o, "hasSel") && Get<Rectangle>(o, "sel").Contains(lw) && Get<bool>(o, "findOpen"), "find: with no selection, the whole screen is searched");
        o.Dispose();
    }

    static void BrightMode(Bitmap desktop, Rectangle virt, List<Rectangle> windows, Point a, Point b)
    {
        // In memory only: the overlay never saves settings, and both go back as they were.
        var settings = AppSettings.Current;
        bool wasBright = settings.BrightMode, hadNames = settings.ButtonLabels;
        try
        {
            settings.ButtonLabels = true;
            var o = NewOverlay(desktop, virt, windows);
            Drag(o, a, b);
            var sel = Get<Rectangle>(o, "sel");
            var tools = Get<Toolbar>(o, "tools");
            var actions = Get<Toolbar>(o, "actions");
            Rectangle Around() => Inflate(Rectangle.Union(Rectangle.Union(sel, Rectangle.Round(tools.Bounds)), Rectangle.Round(actions.Bounds)), 60);
            Snap(o, "07a-button-names", Around());
            NamesFit(o, "names");
            o.Dispose();

            settings.BrightMode = true;
            o = NewOverlay(desktop, virt, windows);
            Drag(o, a, b);
            tools = Get<Toolbar>(o, "tools");
            actions = Get<Toolbar>(o, "actions");
            Key(o, Keys.P);
            Snap(o, "07b-bright-mode", Around());
            NamesFit(o, "bright");
            Check(Bars(o).SelectMany(t => t.Groups).All(g => g.Tone.Bright), "bright mode: every bar is solid black");
            using (var full = Render(o))
            {
                var g0 = tools.Groups[0].Bounds;
                var inside = full.GetPixel((int)(g0.X + g0.Width / 2), (int)(g0.Bottom - 3));
                Check(inside.R < 40 && inside.G < 40 && inside.B < 40, $"bright mode: the bar is black behind its buttons ({inside.R},{inside.G},{inside.B})");
                var pen = tools.Buttons.First().Bounds;
                var on = full.GetPixel((int)(pen.Right - 6), (int)(pen.Y + pen.Height / 2));
                Check(on.R > 230 && on.G > 190 && on.B < 60, $"bright mode: the chosen tool is yellow ({on.R},{on.G},{on.B})");
            }
            Key(o, Keys.T);
            Snap(o, "07c-bright-text-bar", Inflate(Rectangle.Union(Rectangle.Union(sel, Rectangle.Round(tools.Bounds)), Rectangle.Round(Get<Toolbar>(o, "textBar").Bounds)), 60));
            NamesFit(o, "bright text bar");
            o.Dispose();
        }
        finally
        {
            settings.BrightMode = wasBright;
            settings.ButtonLabels = hadNames;
        }

        static IEnumerable<Toolbar> Bars(CaptureOverlay o) => (IEnumerable<Toolbar>)o.GetType().GetProperty("Bars", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(o)!;

        static Bitmap Render(CaptureOverlay o)
        {
            var size = SystemInformation.VirtualScreen.Size;
            var full = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(full);
            Invoke(o, "OnPaint", new PaintEventArgs(g, new Rectangle(Point.Empty, size)));
            return full;
        }

        static void NamesFit(CaptureOverlay o, string what)
        {
            var font = Get<Font>(o, "buttonFont");
            var buttons = Bars(o).SelectMany(t => t.Buttons).ToList();
            var cramped = buttons.Where(x => Ui.Measure(x.Name, font).Width > x.Bounds.Width - 4).Select(x => x.Name).ToList();
            Check(cramped.Count == 0, $"{what}: every button name fits its button{(cramped.Count > 0 ? " — not " + string.Join(", ", cramped) : "")}");
            bool overlap = buttons.Any(x => buttons.Any(y => x != y && RectangleF.Intersect(x.Bounds, y.Bounds) is { Width: > 0.5f, Height: > 0.5f }));
            Check(!overlap, $"{what}: no two buttons overlap ({buttons.Count} buttons)");
            var bars = Bars(o).Select(t => t.Bounds).ToList();
            bool barsOverlap = bars.Any(x => bars.Any(y => x != y && x.IntersectsWith(y)));
            Check(!barsOverlap, $"{what}: the bars don't cover each other");
        }
    }

    internal static CaptureOverlay NewOverlay(Bitmap desktop, Rectangle virt, List<Rectangle> windows)
    {
        var copy = new Bitmap(desktop.Width, desktop.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(copy)) g.DrawImage(desktop, new Rectangle(Point.Empty, desktop.Size), 0, 0, desktop.Width, desktop.Height, GraphicsUnit.Pixel);
        return new CaptureOverlay(null!, copy, virt, windows, null);
    }

    static Point P(Rectangle sel, int dx, int dy) => new(sel.X + dx, sel.Y + dy);
    static Rectangle Inflate(Rectangle r, int by) => Rectangle.Inflate(r, by, by);

    static void Down(Control o, Point p) => Invoke(o, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0));
    static void Up(Control o, Point p) => Invoke(o, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0));
    static void Move(Control o, int x, int y) => Invoke(o, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, x, y, 0));

    internal static void Drag(Control o, Point from, Point to)
    {
        Down(o, from);
        for (int i = 1; i <= 12; i++)
            Move(o, from.X + (to.X - from.X) * i / 12, from.Y + (to.Y - from.Y) * i / 12);
        Up(o, to);
    }

    static void Click(Control o, Point p)
    {
        Down(o, p);
        Up(o, p);
    }

    static void Squiggle(Control o, Point start, int amplitude)
    {
        Down(o, start);
        for (int i = 0; i <= 40; i++)
            Move(o, start.X + i * 6, start.Y + (int)(Math.Sin(i / 4.0) * amplitude));
        Up(o, new Point(start.X + 240, start.Y));
    }

    static void Key(Control o, Keys k)
    {
        var args = new object[] { new Message(), k };
        var m = FindMethod(o.GetType(), "ProcessCmdKey", 2)!;
        m.Invoke(o, args);
    }

    static void Type(Control o, char c) => Invoke(o, "OnKeyPress", new KeyPressEventArgs(c));

    /// <param name="box">A text box on the overlay to draw too: OnPaint leaves child controls out.</param>
    internal static void Snap(CaptureOverlay o, string name, Rectangle crop, TextBox? box = null)
    {
        var size = o.ClientSize.Width > 0 ? o.Bounds.Size : SystemInformation.VirtualScreen.Size;
        using var full = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(full))
        {
            Invoke(o, "OnPaint", new PaintEventArgs(g, new Rectangle(Point.Empty, size)));
            if (box != null)
                TextRenderer.DrawText(g, box.Text, box.Font, box.Bounds, box.ForeColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
        }
        crop.Intersect(new Rectangle(Point.Empty, size));
        using var part = full.Clone(crop, PixelFormat.Format32bppArgb);
        part.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
    }

    // ───────────────────────────── website shots ─────────────────────────────

    /// <summary>Clean product shots for the website, rendered by the real overlay: the editor, privacy, AI and text styling.</summary>
    static void SiteShots(Bitmap desktop, Rectangle virt, List<Rectangle> windows)
    {
        var settings = AppSettings.Current;
        var lw = LightWindow(virt.Size);
        Rectangle Chrome(CaptureOverlay o, params RectangleF[] extra)
        {
            var r = Rectangle.Union(Get<Rectangle>(o, "sel"), Rectangle.Round(Get<Toolbar>(o, "tools").Bounds));
            r = Rectangle.Union(r, Rectangle.Round(Get<Toolbar>(o, "actions").Bounds));
            foreach (var e in extra) r = Rectangle.Union(r, Rectangle.Round(e));
            return Inflate(r, 44);
        }

        // 1. The editor: a report marked up the way people actually do it.
        var o = NewOverlay(desktop, virt, windows);
        Drag(o, new Point(lw.X + 22, lw.Y + 58), new Point(lw.Right - 26, lw.Bottom - 34));
        var sel = Get<Rectangle>(o, "sel");
        Set(o, "color", Color.FromArgb(255, 214, 10));
        Key(o, Keys.M); Drag(o, new Point(lw.X + 40, lw.Y + 186), new Point(lw.X + 395, lw.Y + 186));
        Set(o, "color", Color.FromArgb(255, 149, 0));
        Key(o, Keys.B); Drag(o, new Point(lw.X + 222, lw.Y + 260), new Point(lw.X + 660, lw.Y + 296));
        Key(o, Keys.R); Drag(o, new Point(lw.X + 46, lw.Bottom - 236), new Point(lw.X + 612, lw.Bottom - 64));
        Key(o, Keys.A); Drag(o, new Point(lw.X + 900, lw.Y + 140), new Point(lw.X + 668, lw.Y + 222));
        Key(o, Keys.N); Click(o, new Point(lw.X + 46, lw.Bottom - 236)); Click(o, new Point(lw.X + 900, lw.Y + 140));
        Key(o, Keys.T); Click(o, new Point(lw.X + 660, lw.Bottom - 160));
        foreach (char c in "Best quarter yet!") Type(o, c);
        var label = Get<TextShape>(o, "editing");
        label.Look = TextLook.Label;
        label.FamilyName = "Poppins SemiBold";
        Key(o, Keys.Escape);
        Key(o, Keys.T);
        Move(o, sel.X + 5, sel.Bottom + 400);
        Snap(o, "site-editor", Chrome(o));

        // 1b. Easy to see: one small capture as glass, with button names, and in Bright mode, on one crop.
        {
            bool wasBright = settings.BrightMode, hadNames = settings.ButtonLabels;
            var e = NewOverlay(desktop, virt, windows);
            Drag(e, new Point(lw.X + 22, lw.Y + 58), new Point(lw.X + 640, lw.Y + 480));
            Set(e, "color", Color.FromArgb(255, 214, 10));
            Key(e, Keys.M); Drag(e, new Point(lw.X + 40, lw.Y + 186), new Point(lw.X + 395, lw.Y + 186));
            Set(e, "color", Color.FromArgb(255, 149, 0));
            Key(e, Keys.A); Drag(e, new Point(lw.X + 560, lw.Y + 330), new Point(lw.X + 420, lw.Y + 222));
            Key(e, Keys.N); Click(e, new Point(lw.X + 560, lw.Y + 330));
            Key(e, Keys.A);
            Move(e, lw.X + 5, lw.Bottom + 400);
            void Look(bool names, bool bright)
            {
                settings.ButtonLabels = names;
                settings.BrightMode = bright;
                Invoke(e, "UpdateScale", true);
            }
            Look(true, true);
            Snap(e, "site-easy-bright", Chrome(e));
            var crop = Chrome(e);
            Look(false, false); Snap(e, "site-easy-glass", crop);
            Look(true, false); Snap(e, "site-easy-names", crop);
            Look(true, true); Snap(e, "site-easy-bright", crop);
            Look(hadNames, wasBright);
            e.Dispose();
        }

        // 2. AI: the same capture with the Edit with AI prompt open.
        string? savedKey = settings.SyncNodeKey;
        AiService.ApiKey = "sn_placeholder_for_rendering";
        var ai = Get<ToolButton>(o, "aiEditButton");
        Click(o, Point.Round(new PointF(ai.Bounds.X + ai.Bounds.Width / 2, ai.Bounds.Y + ai.Bounds.Height / 2)));
        var chips = Get<List<(RectangleF Rect, string Text)>>(o, "aiChips");
        if (chips.Count > 1) Click(o, Point.Round(new PointF(chips[1].Rect.X + 6, chips[1].Rect.Y + 6)));
        Move(o, sel.X + 5, sel.Bottom + 400);
        var aiRect = Get<RectangleF>(o, "aiRect");
        var actions = Get<Toolbar>(o, "actions").Bounds;
        Snap(o, "site-ai", Inflate(Rectangle.Round(RectangleF.Union(aiRect, RectangleF.FromLTRB(actions.Left, sel.Bottom - 260, actions.Right, actions.Bottom))), 40));
        settings.SyncNodeKey = savedKey;
        o.Dispose();

        // 3. Text styling: the style bar over a label in a bundled font.
        o = NewOverlay(desktop, virt, windows);
        Drag(o, new Point(lw.X + 22, lw.Y + 58), new Point(lw.Right - 26, lw.Bottom - 34));
        sel = Get<Rectangle>(o, "sel");
        Set(o, "color", Color.FromArgb(255, 149, 0));
        Key(o, Keys.T); Click(o, new Point(lw.X + 120, lw.Y + 470));
        foreach (char c in "Ship it on Friday") Type(o, c);
        var text = Get<TextShape>(o, "editing");
        text.Look = TextLook.Label;
        text.FamilyName = "Pacifico";
        text.Size = 34 * Get<float>(o, "S");
        Move(o, sel.X + 5, sel.Bottom + 400);
        var bar = Get<Toolbar>(o, "textBar").Bounds;
        Snap(o, "site-text", Inflate(Rectangle.Round(RectangleF.Union(bar, text.Bounds)), 36));
        o.Dispose();

        // 4. Privacy: a chat with names blurred automatically, and the face button's tooltip.
        using var chat = PrivacyAndUpdates.ChatImage(out _);
        using var screen = (Bitmap)desktop.Clone();
        var at = new Point(lw.X + 30, lw.Y + 110);
        using (var g = Graphics.FromImage(screen)) g.DrawImage(chat, at.X, at.Y, chat.Width, chat.Height);
        bool before = settings.HidePersonalInfo;
        settings.HidePersonalInfo = true;
        o = NewOverlay(screen, virt, windows);
        Drag(o, new Point(at.X - 6, at.Y - 6), new Point(at.X + chat.Width - 60, at.Y + chat.Height + 4));
        Invoke(o, "StartPrivacyScan");
        Invoke(o, "ApplyPrivacy", true);
        var face = Get<ToolButton>(o, "blurFacesButton");
        Move(o, (int)(face.Bounds.X + face.Bounds.Width / 2), (int)(face.Bounds.Y + face.Bounds.Height / 2));
        Set(o, "tooltipVisible", true);
        Set(o, "hoverAnim", 1f);
        Snap(o, "site-privacy", Chrome(o, Rectangle.Inflate(Rectangle.Round(face.Bounds), 220, 20)));
        settings.HidePersonalInfo = before;
        o.Dispose();

        // 5. Settings, Capture page.
        using (var form = new SettingsForm(null!))
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-10000, -10000);
            form.Show();
            Application.DoEvents();
            using var bmp = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
            bmp.Save(Path.Combine(outDir, "site-settings.png"), ImageFormat.Png);
            form.Close();
        }
        Console.WriteLine($"Wrote website shots to {outDir}");
    }

    /// <summary>
    /// "See it work" shots for the website: a staged desktop (SiteScene) with the real overlay over it, step by step,
    /// plus names before and after the automatic blur, real OCR output and a pinned screenshot.
    /// </summary>
    static void HowShots(Rectangle virt)
    {
        var settings = AppSettings.Current;
        float s = ScreenCapture.ScaleAt(new Point(virt.X + virt.Width / 2, virt.Y + virt.Height / 2));
        using var scene = SiteScene.Draw(virt.Size, s, out var L);
        // Shots of the chat alone use a desktop without the dashboard, so no crop catches the edge of it.
        using var quiet = SiteScene.Draw(virt.Size, s, out _, dashboard: false);
        var screen = new Rectangle(Point.Empty, virt.Size);
        List<Rectangle> OnScreen(params Rectangle[] rs) => rs.Select(r => new Rectangle(r.X + virt.X, r.Y + virt.Y, r.Width, r.Height)).Append(virt).ToList();
        var windows = OnScreen(L.Chat, L.Dashboard);
        var chatOnly = OnScreen(L.Chat);
        Point At(Rectangle r, float fx, float fy) => new((int)(r.X + r.Width * fx), (int)(r.Y + r.Height * fy));
        Rectangle Chrome(CaptureOverlay o) => Inflate(Rectangle.Union(Rectangle.Union(Get<Rectangle>(o, "sel"),
            Rectangle.Round(Get<Toolbar>(o, "tools").Bounds)), Rectangle.Round(Get<Toolbar>(o, "actions").Bounds)), (int)(30 * s));
        bool magnifier = settings.ShowMagnifier, autoBlur = settings.HidePersonalInfo;
        try
        {
            // 1. PrtScn: the screen freezes and dims and the window under the cursor is outlined with its size. No loupe,
            //    so the picture shows one idea.
            settings.ShowMagnifier = false;
            settings.HidePersonalInfo = false;
            var o = NewOverlay(quiet, virt, chatOnly);
            Move(o, At(L.Chat, 0.66f, 0.30f).X, At(L.Chat, 0.66f, 0.30f).Y);
            Snap(o, "how-1-capture", Rectangle.Intersect(Inflate(L.Chat, (int)(44 * s)), screen));
            o.Dispose();

            // 2. One click captures exactly that window; the tools appear beside it.
            o = NewOverlay(quiet, virt, chatOnly);
            var inChat = At(L.Chat, 0.66f, 0.30f);
            Move(o, inChat.X, inChat.Y);
            Click(o, inChat);
            Move(o, virt.Width - 8, 8);
            Snap(o, "how-2-select", screen);
            o.Dispose();

            // 3. Mark it up: the dashboard's three numbers with one arrow and one label, nothing else.
            o = NewOverlay(scene, virt, windows);
            Drag(o, new Point(L.Dashboard.X + (int)(12 * s), L.Dashboard.Y + (int)(88 * s)), new Point(L.Dashboard.Right - (int)(12 * s), L.Dashboard.Bottom - (int)(12 * s)));
            var K = L.Kpi;
            Set(o, "color", Color.FromArgb(255, 149, 0));
            Key(o, Keys.A); Drag(o, At(L.Space, 0.37f, 0.60f), At(K, 0.15f, 1.05f));
            Key(o, Keys.T); Click(o, At(L.Space, 0.39f, 0.42f));
            foreach (char c in "Best quarter yet!") Type(o, c);
            var label = Get<TextShape>(o, "editing");
            label.Look = TextLook.Label;
            label.FamilyName = "Poppins SemiBold";
            Key(o, Keys.Escape);
            Key(o, Keys.T);
            Move(o, virt.Width - 8, 8);
            Snap(o, "how-3-markup", Chrome(o));
            using (var result = (Bitmap)Invoke(o, "RenderResult")!) result.Save(Path.Combine(outDir, "how-3-result.png"), ImageFormat.Png);
            o.Dispose();

            // 4. Names: the chat thread before and after the automatic blur.
            Bitmap Thread(bool blur)
            {
                settings.HidePersonalInfo = blur;
                var ov = NewOverlay(quiet, virt, chatOnly);
                Set(ov, "sel", L.ChatMessages);
                Set(ov, "hasSel", true);
                if (blur) Invoke(ov, "StartPrivacyScan");
                var img = (Bitmap)Invoke(ov, "RenderResult")!;
                Check(!blur || Get<List<Annotation>>(ov, "shapes").OfType<BlurShape>().Count() >= 6,
                    $"site: names blurred in the chat ({Get<List<Annotation>>(ov, "shapes").OfType<BlurShape>().Count()})");
                ov.Dispose();
                return img;
            }
            using var before = Thread(false);
            using var after = Thread(true);
            settings.HidePersonalInfo = false;
            before.Save(Path.Combine(outDir, "how-names-before.png"), ImageFormat.Png);
            after.Save(Path.Combine(outDir, "how-names-after.png"), ImageFormat.Png);

            // 5. Copy text: what Windows' OCR reads from that thread.
            string text = Task.Run(() => OcrService.RecognizeAsync(before)).GetAwaiter().GetResult();
            File.WriteAllText(Path.Combine(outDir, "how-ocr.txt"), text);
            Check(text.Contains("glass toolbar"), "site: OCR reads the chat");

            // 6. Pin: the KPI cards pinned over the chat app.
            using var kpi = scene.Clone(Rectangle.Inflate(L.Kpi, (int)(10 * s), (int)(10 * s)), PixelFormat.Format32bppArgb);
            using var pin = new PinForm((Bitmap)kpi.Clone(), new Point(-10000, -10000));
            pin.Show();
            Application.DoEvents();
            using var pinned = new Bitmap(pin.Width, pin.Height);
            pin.DrawToBitmap(pinned, new Rectangle(Point.Empty, pin.Size));
            pin.Close();
            using var desk = (Bitmap)quiet.Clone();
            using (var g = Graphics.FromImage(desk))
            {
                var at = new Point(L.Chat.X + (int)(190 * s), L.Chat.Y + (int)(372 * s));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 8; i >= 1; i--)
                {
                    using var shade = new SolidBrush(Color.FromArgb(12, 0, 0, 0));
                    g.FillRectangle(shade, Rectangle.Inflate(new Rectangle(at.X, at.Y + (int)(6 * s), pinned.Width, pinned.Height), i * 3, i * 3));
                }
                g.DrawImage(pinned, at.X, at.Y, pinned.Width, pinned.Height);
            }
            var pinRect = new Rectangle(L.Chat.X + (int)(190 * s), L.Chat.Y + (int)(372 * s), pinned.Width, pinned.Height);
            using (var crop = desk.Clone(Rectangle.Intersect(Inflate(Rectangle.Union(L.Chat, pinRect), (int)(36 * s)), screen), PixelFormat.Format32bppArgb))
                crop.Save(Path.Combine(outDir, "how-pin.png"), ImageFormat.Png);

            // 7. Find on screen: the chat captured with one click, "Patel" typed, and every place it appears lit up.
            o = NewOverlay(quiet, virt, chatOnly);
            Move(o, inChat.X, inChat.Y);
            Click(o, inChat);
            Key(o, Keys.Control | Keys.F);
            var findScan = Get<Task<List<List<OcrWord>>>>(o, "findScan");
            findScan.Wait(TimeSpan.FromSeconds(30));
            Get<TextBox>(o, "findBox").Text = "Patel";
            Invoke(o, "UpdateFindHits");
            Check(Get<List<RectangleF>>(o, "findHits").Count >= 2, $"site: find lights up Patel ({Get<List<RectangleF>>(o, "findHits").Count})");
            Move(o, virt.Width - 8, 8);
            Snap(o, "how-find", Inflate(Rectangle.Union(Chrome(o), Rectangle.Round(Get<RectangleF>(o, "findRect"))), (int)(10 * s)), Get<TextBox>(o, "findBox"));
            o.Dispose();

            // 8. Easy to see: the chat captured with one click and one arrow drawn, as glass, with button names and in
            //    Bright mode, on one crop. The Arrow tool stays on, so each look shows how an active tool reads.
            bool wasBright = settings.BrightMode, hadNames = settings.ButtonLabels, wasSimple = settings.SimpleLook;
            try
            {
                o = NewOverlay(quiet, virt, chatOnly);
                Move(o, inChat.X, inChat.Y);
                Click(o, inChat);
                Set(o, "color", Color.FromArgb(255, 149, 0));
                Key(o, Keys.A); Drag(o, At(L.ChatMessages, 0.74f, 1.10f), At(L.ChatMessages, 0.49f, 0.90f));
                Move(o, virt.Width - 8, 8);
                void Look(bool names, bool bright, bool simple = false)
                {
                    settings.ButtonLabels = names;
                    settings.BrightMode = bright;
                    settings.SimpleLook = simple;
                    Invoke(o, "UpdateScale", true);
                }
                // Bright mode's bars are the biggest; paint once so they're laid out before the crop is measured.
                Look(true, true);
                Snap(o, "easy-bright", Chrome(o));
                var easyCrop = Chrome(o);
                Look(false, false); Snap(o, "easy-glass", easyCrop);
                Look(true, false); Snap(o, "easy-names", easyCrop);
                Look(false, false, simple: true); Snap(o, "easy-simple", easyCrop);
                Look(true, true); Snap(o, "easy-bright", easyCrop);
                o.Dispose();
            }
            finally
            {
                settings.BrightMode = wasBright;
                settings.ButtonLabels = hadNames;
                settings.SimpleLook = wasSimple;
            }

        }
        finally
        {
            settings.ShowMagnifier = magnifier;
            settings.HidePersonalInfo = autoBlur;
        }
        Console.WriteLine("Wrote \"see it work\" shots");
    }

    /// <summary>The Ask AI window for the website, answered by a stand-in for SyncNode on localhost.</summary>
    static void AskShot(Bitmap screenshot)
    {
        const string answer = "Q3 is the strongest quarter on this dashboard:\n\n- Revenue $4.2M, up 24%\n- 18,420 customers, up 9%\n- NPS 72, up 6 points\n\n" +
                              "Revenue grew fastest, so it's the number to lead with.";
        int port = 18000 + Random.Shared.Next(1000);
        using var listener = new System.Net.HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();
        var serving = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                System.Net.HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); } catch { return; }
                _ = new StreamReader(ctx.Request.InputStream).ReadToEnd();
                var reply = System.Text.Json.JsonSerializer.Serialize(new { prediction = new { status = "completed", output = new { choices = new[] { new { message = new { role = "assistant", content = answer } } } } } });
                ctx.Response.ContentType = "application/json";
                var bytes = System.Text.Encoding.UTF8.GetBytes(reply);
                ctx.Response.OutputStream.Write(bytes);
                ctx.Response.Close();
            }
        });
        string savedBase = SyncNodeClient.Base;
        SyncNodeClient.Base = $"http://localhost:{port}";
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            using var form = new AskAiForm(screenshot, () => "sn_placeholder_for_rendering") { StartPosition = FormStartPosition.Manual, Location = new Point(-6000, -6000) };
            form.ClientSize = new Size(form.ClientSize.Width * 820 / 760, form.ClientSize.Height * 800 / 780);
            form.Show();
            Application.DoEvents();
            form.Ask("Summarize this dashboard for my team");
            var until = DateTime.UtcNow.AddSeconds(15);
            while (form.Busy && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(20); }
            Application.DoEvents();
            Check(form.Messages.Count() == 2, "site: the Ask AI shot has its answer");
            using var bmp = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
            bmp.Save(Path.Combine(outDir, "how-ask.png"), ImageFormat.Png);
            form.Close();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            SyncNodeClient.Base = savedBase;
            listener.Stop();
            try { serving.Wait(2000); } catch { }
        }
    }

    // ───────────────────────────── reflection ─────────────────────────────

    static MethodInfo? FindMethod(Type t, string name, int parameters)
    {
        for (var type = t; type != null; type = type.BaseType)
        {
            var m = type.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .FirstOrDefault(x => x.Name == name && x.GetParameters().Length == parameters);
            if (m != null) return m;
        }
        return null;
    }

    static object? Invoke(object o, string name, params object[] args) =>
        (FindMethod(o.GetType(), name, args.Length) ?? throw new MissingMethodException(name)).Invoke(o, args);

    internal static T Get<T>(object o, string field) =>
        (T)o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(o)!;

    static void Set(object o, string field, object value) =>
        o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(o, value);

    static void SetStatic(Type t, string property, object value) =>
        t.GetProperty(property, BindingFlags.Static | BindingFlags.Public)!.SetValue(null, value);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>Resizing (dragging edges and corners), rotating and click-through on a pin, through its real window messages.</summary>
    static void PinTransforms(PinForm pin, Size shot)
    {
        // Presses on an edge, drags by (dx, dy) and lets go, as the mouse would.
        Rectangle Drag(int hit, Point grab, int dx, int dy)
        {
            const int WM_MOUSEMOVE = 0x0200, WM_LBUTTONUP = 0x0202;
            IntPtr Pos(int x, int y) => (IntPtr)((y & 0xFFFF) << 16 | (x & 0xFFFF));
            var screen = new Point(pin.Left + grab.X, pin.Top + grab.Y);
            SendMessage(pin.Handle, Native.WM_NCLBUTTONDOWN, hit, Pos(screen.X, screen.Y));
            for (int i = 1; i <= 4; i++)
            {
                var c = pin.PointToClient(new Point(screen.X + dx * i / 4, screen.Y + dy * i / 4));
                SendMessage(pin.Handle, WM_MOUSEMOVE, 1, Pos(c.X, c.Y));
            }
            var end = pin.PointToClient(new Point(screen.X + dx, screen.Y + dy));
            SendMessage(pin.Handle, WM_LBUTTONUP, 0, Pos(end.X, end.Y));
            return pin.Bounds;
        }
        int Hit(int x, int y) => (int)SendMessage(pin.Handle, Native.WM_NCHITTEST, 0, (IntPtr)(((pin.Top + y) & 0xFFFF) << 16 | ((pin.Left + x) & 0xFFFF)));

        var start = pin.Bounds;
        Check(Hit(pin.Width / 2, pin.Height / 2) == Native.HTCAPTION && Hit(pin.Width - 2, pin.Height / 2) == Native.HTRIGHT
            && Hit(1, 1) == Native.HTTOPLEFT && Hit(pin.Width / 2, pin.Height - 1) == Native.HTBOTTOM, "pin: edges and corners resize, the middle drags");

        var wide = Drag(Native.HTRIGHT, new Point(pin.Width - 2, pin.Height / 2), shot.Width / 4, 0);
        Check(wide.Location == start.Location && wide.Width == shot.Width * 5 / 4 && Math.Abs(wide.Width * shot.Height - wide.Height * shot.Width) <= shot.Width
            && Math.Abs(pin.Zoom - wide.Width / (float)shot.Width) < 0.01f, $"pin: dragging the right edge grows it and keeps the shape ({wide.Width}×{wide.Height}, {pin.Zoom:0.##}×)");
        var huge = Drag(Native.HTRIGHT, new Point(pin.Width - 2, pin.Height / 2), shot.Width * 4, 0);
        var max = SystemInformation.MaxWindowTrackSize;
        Check(huge.Width <= max.Width && huge.Height <= max.Height && Math.Abs(huge.Width * shot.Height - huge.Height * shot.Width) <= shot.Width,
            $"pin: dragged past the screen's limit it stops there, still in shape ({huge.Width}×{huge.Height})");
        pin.Bounds = wide;

        var small = Drag(Native.HTTOPLEFT, new Point(1, 1), wide.Width / 2, 10);
        Check(small.Right == wide.Right && small.Bottom == wide.Bottom && Math.Abs(small.Width * shot.Height - small.Height * shot.Width) <= shot.Width
            && Math.Abs(pin.Zoom - small.Width / (float)shot.Width) < 0.01f, $"pin: a corner drag keeps the opposite corner and the shape ({small.Width}×{small.Height})");

        var near = Drag(Native.HTBOTTOM, new Point(pin.Width / 2, pin.Height - 1), 0, (int)(shot.Height * 1.02f) - small.Height);
        Check(pin.Zoom == 1f && near.Size == shot, "pin: resizing close to 100% snaps back to pixel-exact");

        pin.Turn(RotateFlipType.Rotate90FlipNone);
        Check(pin.Size == new Size(shot.Height, shot.Width), $"pin: rotating swaps width and height ({pin.Width}×{pin.Height})");
        pin.Turn(RotateFlipType.Rotate270FlipNone);
        pin.Turn(RotateFlipType.RotateNoneFlipX);
        Check(pin.Size == shot, "pin: rotating back and flipping keep the size");

        pin.ClickThrough = true;
        bool through = (Native.GetWindowLong(pin.Handle, Native.GWL_EXSTYLE) & Native.WS_EX_TRANSPARENT) != 0 && pin.Opacity <= 0.71;
        pin.ClickThrough = false;
        bool back = (Native.GetWindowLong(pin.Handle, Native.GWL_EXSTYLE) & Native.WS_EX_TRANSPARENT) == 0 && pin.Opacity == 1;
        Check(through && back, "pin: click-through fades it and lets clicks pass, and turns off again");
    }

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
        if (!ok) failures++;
    }
}
