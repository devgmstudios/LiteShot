using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using LiteShot;

namespace LiteShot.Harness;

/// <summary>
/// The C# side of the Rust port's speed and memory comparison (rust/README.md). Prints the same stages, in the same
/// format, as `secure-screenshot hide`.
///   --bench-scenes DIR      writes scene-text.png (the site's chat and dashboard, 2560 × 1440, made-up people) and
///                           scene-call.png (the site's video call: 10 AI-generated faces, made-up names)
///   --bench IN OUT [N]      hides personal info in IN as the app does when it saves, N times; IN "screen" captures
///                           every monitor first
/// </summary>
internal static class Bench
{
    public static void Scenes(string dir, Action<bool, string> check)
    {
        Directory.CreateDirectory(dir);
        using (var text = SiteScene.Draw(new Size(2560, 1440), 1f, out _)) text.Save(Path.Combine(dir, "scene-text.png"), ImageFormat.Png);
        SiteCall.Render(dir, check);
        File.Copy(Path.Combine(dir, "call-before.png"), Path.Combine(dir, "scene-call.png"), overwrite: true);
        Console.WriteLine($"wrote scene-text.png and scene-call.png to {dir}");
    }

    public static void Run(string input, string output, int times)
    {
        Bitmap? loaded = null;
        if (input != "screen") loaded = Timed("load", () => Load(input));
        for (int i = 0; i < times; i++)
        {
            var v = SystemInformation.VirtualScreen;
            using var img = loaded != null ? (Bitmap)loaded.Clone() : Timed($"capture {v.Width}x{v.Height}", () => ScreenCapture.Capture(v, false));
            using var hidden = Hide(img);
            var png = Timed("png", () => ImageOutput.ToPng(hidden));
            Timed($"write ({png.Length >> 10} KB)", () => { File.WriteAllBytes(output, png); return 0; });
        }
        loaded?.Dispose();
        using var self = Process.GetCurrentProcess();
        self.Refresh();
        Console.WriteLine($"{"memory",-10} peak {self.PeakWorkingSet64 >> 20} MB, private {self.PrivateMemorySize64 >> 20} MB");
    }

    // As the app captures: 32-bit premultiplied.
    static Bitmap Load(string path)
    {
        using var file = new Bitmap(path);
        var img = new Bitmap(file.Width, file.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(img);
        g.DrawImage(file, 0, 0, file.Width, file.Height);
        return img;
    }

    // PersonalInfo.ScanAsync and BlurAsync, stage by stage: OCR, then faces, then the text rules, then the blurs.
    static Bitmap Hide(Bitmap img)
    {
        var start = Stopwatch.StartNew();
        var lines = Timed("ocr", () => OcrService.RecognizeWordsAsync(img).GetAwaiter().GetResult());
        var faces = Timed("faces", () => FaceFinder.FindAsync(img).GetAwaiter().GetResult());
        Console.WriteLine($"{"",-24} ({lines.Count} lines, {faces.Count} faces)");
        var found = Timed("rules", () =>
        {
            var all = new List<Redaction>();
            void Add(IReadOnlyList<OcrWord> line, int s, int c)
            {
                var cover = NameFinder.Cover(line, s, c, img.Size);
                if (!cover.IsEmpty) all.Add(new Redaction(cover, false));
            }
            foreach (var line in lines)
                foreach (var (s, c) in PersonalInfo.FindInLine(line.Select(w => w.Text).ToList(), Array.Empty<string>())) Add(line, s, c);
            foreach (var (l, s, c) in NameFinder.FromLayout(lines)) Add(lines[l], s, c);
            foreach (var (l, s, c) in PersonalInfo.WrappedCards(lines)) Add(lines[l], s, c);
            all.AddRange(faces.Select(f => new Redaction(f, true)));
            // PersonalInfo.Distinct: drop findings inside another of the same kind.
            var kept = new List<Redaction>();
            foreach (var r in all.OrderByDescending(x => x.Area.Width * x.Area.Height))
                if (!kept.Any(k => k.Face == r.Face && Rectangle.Intersect(k.Area, r.Area) is var i && i.Width * i.Height >= 0.85 * r.Area.Width * r.Area.Height))
                    kept.Add(r);
            return kept;
        });
        Console.WriteLine($"{"find total",-24} {start.Elapsed.TotalMilliseconds,6:F0} ms");
        return Timed($"blur ({found.Count})", () =>
        {
            var copy = (Bitmap)img.Clone();
            using var g = Graphics.FromImage(copy);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var r in found) PersonalInfo.BlurFor(r).Draw(g, img);
            return copy;
        });
    }

    /// <summary>
    /// What Hide personal info reads and finds in one picture, as the app runs it: every OCR line with each word's box,
    /// then each finding with the words under it. With <paramref name="output"/>, also writes the picture blurred.
    /// </summary>
    public static void Scan(string input, string? output)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        using var img = Load(input);
        var clock = Stopwatch.StartNew();
        long firstPage = -1;
        PersonalInfo.Looked = readings =>
        {
            if (firstPage >= 0) Console.WriteLine($"second look's OCR {clock.ElapsedMilliseconds - firstPage} ms");
            foreach (var (area, words) in readings) Console.WriteLine($"second look {area}: {string.Join(' ', words.Select(w => w.Text))}");
        };
        int pages = 0;
        if (output != null)
            SecondLook.Pages = (gray, w, h) =>
            {
                if (firstPage < 0) firstPage = clock.ElapsedMilliseconds;
                using var page = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                var data = page.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                var row = new byte[data.Stride];
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++) row[x * 3] = row[x * 3 + 1] = row[x * 3 + 2] = gray[y * w + x];
                    System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, data.Stride);
                }
                page.UnlockBits(data);
                page.Save(Path.ChangeExtension(output, $".look{pages++}.png"), ImageFormat.Png);
            };
        var sw = Stopwatch.StartNew();
        var scan = PersonalInfo.ScanAsync(img, Array.Empty<string>(), faces: true).GetAwaiter().GetResult();
        SecondLook.Pages = null;
        Console.WriteLine($"scan {sw.ElapsedMilliseconds} ms");
        PersonalInfo.Looked = null;
        foreach (var line in scan.Lines)
            Console.WriteLine(string.Join("  ", line.Select(w => $"{w.Text} [{w.Bounds.X:F0},{w.Bounds.Y:F0} {w.Bounds.Width:F0}x{w.Bounds.Height:F0}]")));
        Console.WriteLine($"{scan.Found.Count} found:");
        foreach (var r in scan.Found)
        {
            var under = scan.Lines.SelectMany(l => l).Where(w => Rectangle.Round(w.Bounds).IntersectsWith(r.Area)).Select(w => w.Text);
            Console.WriteLine($"  {(r.Face ? "face" : "text")} {r.Area}  {string.Join(' ', under)}");
        }
        if (output == null) return;
        using var copy = (Bitmap)img.Clone();
        using (var g = Graphics.FromImage(copy))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var r in scan.Found) PersonalInfo.BlurFor(r).Draw(g, img);
        }
        copy.Save(output, ImageFormat.Png);
    }

    /// <summary>Where OCR's time goes, stage by stage, at the scale OCR picks.</summary>
    public static void OcrStages(string input)
    {
        using var img = Load(input);
        float scale = Math.Max(1f, Math.Min(2f, MathF.Sqrt(16_000_000f / (img.Width * img.Height))));
        var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
        for (int run = 0; run < 3; run++)
        {
            using var resized = Timed($"resize {scale:F2}x", () => OcrService.Resize(img, scale));
            using var flat = Timed("flatten", () => ImageOutput.ToRgb(resized));
            var bytes = Timed("lock and copy", () =>
            {
                var b = new byte[flat.Width * flat.Height * 4];
                var data = flat.LockBits(new Rectangle(0, 0, flat.Width, flat.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                for (int y = 0; y < flat.Height; y++) System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, b, y * flat.Width * 4, flat.Width * 4);
                flat.UnlockBits(data);
                return b;
            });
            using var made = Timed("CreateCopyFromBuffer", () => Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(
                System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bytes),
                Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, flat.Width, flat.Height, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied));
            using var bitmap = Timed("to SoftwareBitmap", () => OcrService.ToSoftwareBitmapAsync(img, scale).GetAwaiter().GetResult());
            var result = Timed("recognize", () => engine.RecognizeAsync(bitmap).AsTask().GetAwaiter().GetResult());
            Console.WriteLine($"{"",-24} ({result.Lines.Count} lines)");
        }
    }

    static T Timed<T>(string what, Func<T> f)
    {
        var t = Stopwatch.StartNew();
        var r = f();
        Console.WriteLine($"{what,-24} {t.Elapsed.TotalMilliseconds,6:F0} ms");
        return r;
    }
}
