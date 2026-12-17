using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Text.Json;
using LiteShot.Core;
using Windows.Graphics.Imaging;

namespace LiteShot.Harness;

/// <summary>
/// The accuracy record for speed work. On the face checks' own scenes (every picture they hand YuNet), the two bench
/// scenes and every picture in a folder, it records every face YuNet finds (box and score), the ovals the app blurs,
/// every word OCR reads and everything Hide personal info finds, with how long each took. Given a record made earlier,
/// any difference fails: a speed-up has to find exactly the same things.
///   --accuracy OUT.json [--corpus DIR] [--baseline BASE.json]
/// A picture whose pixels differ from the baseline's is reported and left out of the comparison: the face checks Shield-blur
/// with fresh random noise, and lay some scenes out around the faces YuNet found (their own checks have answer keys).
/// </summary>
internal static class AccuracyCheck
{
    internal sealed record Face(float X, float Y, float W, float H, float Score);
    internal sealed record Word(int Line, string Text, float X, float Y, float W, float H);
    internal sealed record Found(int X, int Y, int W, int H, bool Face);
    internal sealed record Picture(string Name, string Pixels, int Width, int Height, List<Face> Faces, List<int[]> Ovals,
        List<Word> Words, List<Found> Found, double FacesMs, double OcrMs, double ScanMs);

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static void Run(string outDir, string output, string? corpus, string? baseline, Action<bool, string> check)
    {
        var pictures = new List<(string Name, Bitmap Image)>();
        PrivacyAndUpdates.Seen = [];
        string facesDir = Path.Combine(outDir, "accuracy-faces");
        Directory.CreateDirectory(facesDir);
        PrivacyAndUpdates.Faces(facesDir, (_, _) => { });
        for (int i = 0; i < PrivacyAndUpdates.Seen.Count; i++) pictures.Add(($"faces-check-{i:D2}", PrivacyAndUpdates.Seen[i]));
        PrivacyAndUpdates.Seen = null;

        string scenes = Path.Combine(outDir, "accuracy-scenes");
        Bench.Scenes(scenes, (_, _) => { });
        foreach (var name in new[] { "scene-text", "scene-call" }) pictures.Add((name, Load(Path.Combine(scenes, name + ".png"))));
        if (corpus != null)
            foreach (var file in Directory.GetFiles(corpus).Where(f => f.EndsWith(".png") || f.EndsWith(".jpg")).Order())
                pictures.Add((Path.GetFileNameWithoutExtension(file), Load(file)));

        OcrPixels(pictures.Where(p => p.Name.StartsWith("scene-") || p.Name is "faces-check-00" or "faces-check-07").Concat(pictures.TakeLast(4)).ToList(), check);

        var record = new List<Picture>();
        using var yunet = new YuNetDetector();
        foreach (var (name, img) in pictures)
        {
            using (img)
            {
                var t = Stopwatch.StartNew();
                var faces = BitmapPixels.Read(img, (bgra, stride) => yunet.Detect(bgra, img.Width, img.Height, stride));
                double facesMs = t.Elapsed.TotalMilliseconds;
                var ovals = FaceFinder.FindAsync(img).GetAwaiter().GetResult();
                t.Restart();
                var lines = OcrService.RecognizeWordsAsync(img).GetAwaiter().GetResult();
                double ocrMs = t.Elapsed.TotalMilliseconds;
                t.Restart();
                var scan = PersonalInfo.ScanAsync(img, Array.Empty<string>(), true).GetAwaiter().GetResult();
                double scanMs = t.Elapsed.TotalMilliseconds;
                record.Add(new Picture(name, Hash(img), img.Width, img.Height,
                    faces.Select(f => new Face(f.Box.X, f.Box.Y, f.Box.Width, f.Box.Height, f.Score)).ToList(),
                    ovals.Select(o => new[] { o.X, o.Y, o.Width, o.Height }).ToList(),
                    lines.SelectMany((l, i) => l.Select(w => new Word(i, w.Text, w.Bounds.X, w.Bounds.Y, w.Bounds.Width, w.Bounds.Height))).ToList(),
                    scan.Found.Select(f => new Found(f.Area.X, f.Area.Y, f.Area.Width, f.Area.Height, f.Face)).ToList(),
                    facesMs, ocrMs, scanMs));
                Console.WriteLine($"{name,-28} {img.Width,5}x{img.Height,-5} {faces.Count,3} faces {record[^1].Words.Count,5} words {scan.Found.Count,4} found   faces {facesMs,6:F0} ms  ocr {ocrMs,5:F0} ms  scan {scanMs,6:F0} ms");
            }
        }
        File.WriteAllText(output, JsonSerializer.Serialize(record, Json));
        Console.WriteLine($"{record.Count} pictures: {record.Sum(p => p.Faces.Count)} faces, {record.Sum(p => p.Words.Count)} words, {record.Sum(p => p.Found.Count)} found; wrote {output}");

        if (baseline != null) Compare(record, JsonSerializer.Deserialize<List<Picture>>(File.ReadAllText(baseline))!, check);
    }

    static void Compare(List<Picture> now, List<Picture> before, Action<bool, string> check)
    {
        int compared = 0;
        foreach (var b in before)
        {
            var n = now.FirstOrDefault(p => p.Name == b.Name);
            if (n == null) { check(false, $"accuracy: {b.Name} is missing"); continue; }
            if (n.Pixels != b.Pixels) { Console.WriteLine($"    {b.Name}: different pixels from the baseline (random noise, or a scene laid out from detected faces), not compared"); continue; }
            compared++;

            // Faces: each one again, its box within 1 px and its score within 0.01, and nothing new.
            var unmatched = new List<Face>(n.Faces);
            var lost = new List<Face>();
            float shift = 0, scoreDiff = 0;
            foreach (var f in b.Faces)
            {
                var m = unmatched.FirstOrDefault(g => Shift(f, g) <= 1 && MathF.Abs(f.Score - g.Score) <= 0.01f);
                if (m == null) { lost.Add(f); continue; }
                shift = MathF.Max(shift, Shift(f, m));
                scoreDiff = MathF.Max(scoreDiff, MathF.Abs(f.Score - m.Score));
                unmatched.Remove(m);
            }
            check(lost.Count == 0 && unmatched.Count == 0,
                $"accuracy: {b.Name}: the same {b.Faces.Count} faces" + (lost.Count + unmatched.Count == 0
                    ? $" (boxes within {shift:F2} px, scores within {scoreDiff:F3})"
                    : $" — lost {Describe(lost)}; new {Describe(unmatched)}"));

            bool sameOvals = b.Ovals.Count == n.Ovals.Count && b.Ovals.All(o => n.Ovals.Any(p => o.Zip(p).All(z => Math.Abs(z.First - z.Second) <= 1)));
            check(sameOvals, $"accuracy: {b.Name}: the same {b.Ovals.Count} ovals" + (sameOvals ? "" : $" (now {n.Ovals.Count})"));

            bool sameWords = b.Words.Count == n.Words.Count && b.Words.Zip(n.Words).All(z => z.First.Line == z.Second.Line && z.First.Text == z.Second.Text
                && MathF.Abs(z.First.X - z.Second.X) <= 0.5f && MathF.Abs(z.First.Y - z.Second.Y) <= 0.5f
                && MathF.Abs(z.First.W - z.Second.W) <= 0.5f && MathF.Abs(z.First.H - z.Second.H) <= 0.5f);
            check(sameWords, $"accuracy: {b.Name}: the same {b.Words.Count} words" + (sameWords ? "" : $" (now {n.Words.Count}; first difference: {FirstDifference(b.Words, n.Words)})"));

            bool sameFound = b.Found.Count == n.Found.Count && b.Found.All(f => n.Found.Any(g => g.Face == f.Face
                && Math.Abs(f.X - g.X) <= 1 && Math.Abs(f.Y - g.Y) <= 1 && Math.Abs(f.W - g.W) <= 1 && Math.Abs(f.H - g.H) <= 1));
            check(sameFound, $"accuracy: {b.Name}: Hide personal info finds the same {b.Found.Count}" + (sameFound ? "" : $" (now {n.Found.Count})"));
        }
        check(compared > 0, $"accuracy: {compared} of {before.Count} pictures compared");

        double Sum(List<Picture> ps, Func<Picture, double> f) => ps.Where(p => before.Any(b => b.Name == p.Name && b.Pixels == p.Pixels)).Sum(f);
        var same = now.Where(p => before.Any(b => b.Name == p.Name && b.Pixels == p.Pixels)).ToList();
        Console.WriteLine($"time on the {same.Count} compared pictures, baseline -> now: faces {Sum(before, p => p.FacesMs):F0} -> {Sum(same, p => p.FacesMs):F0} ms, " +
            $"OCR {Sum(before, p => p.OcrMs):F0} -> {Sum(same, p => p.OcrMs):F0} ms, scan {Sum(before, p => p.ScanMs):F0} -> {Sum(same, p => p.ScanMs):F0} ms");
    }

    /// <summary>
    /// OCR is handed the same pixels, byte for byte, as when it went through a PNG: the resized image, flattened onto
    /// white, encoded and decoded again.
    /// </summary>
    static void OcrPixels(List<(string Name, Bitmap Image)> pictures, Action<bool, string> check)
    {
        int compared = 0, differing = 0;
        // Captures may come as 32-bit with straight, premultiplied or no alpha, or 24-bit: two pictures in each.
        var formats = pictures.Take(2).SelectMany(p => new[] { PixelFormat.Format32bppPArgb, PixelFormat.Format32bppRgb, PixelFormat.Format24bppRgb }
            .Select(f => ($"{p.Name} as {f}", p.Image.Clone(new Rectangle(Point.Empty, p.Image.Size), f)))).ToList();
        foreach (var (name, img) in pictures.Concat(formats))
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            {
                using var direct = OcrService.ToSoftwareBitmapAsync(img, scale).GetAwaiter().GetResult();
                byte[] png;
                using (var prepared = OcrService.Resize(img, scale)) png = ImageOutput.ToPng(prepared);
                using var stream = new MemoryStream(png);
                var decoder = BitmapDecoder.CreateAsync(stream.AsRandomAccessStream()).AsTask().GetAwaiter().GetResult();
                using var viaPng = decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied).AsTask().GetAwaiter().GetResult();
                compared++;
                if (!Bytes(direct).AsSpan().SequenceEqual(Bytes(viaPng))) { differing++; Console.WriteLine($"    OCR pixels differ: {name} at {scale}x"); }
            }
        foreach (var (_, img) in formats) img.Dispose();
        check(compared > 0 && differing == 0, $"accuracy: OCR gets the same pixels as through a PNG ({compared - differing} of {compared} pictures and scales identical)");
    }

    static byte[] Bytes(SoftwareBitmap bitmap)
    {
        var buffer = new Windows.Storage.Streams.Buffer((uint)(bitmap.PixelWidth * bitmap.PixelHeight * 4));
        bitmap.CopyToBuffer(buffer);
        return buffer.ToArray();
    }

    static float Shift(Face a, Face b) =>
        new[] { a.X - b.X, a.Y - b.Y, a.X + a.W - b.X - b.W, a.Y + a.H - b.Y - b.H }.Max(MathF.Abs);

    static string Describe(List<Face> faces) =>
        faces.Count == 0 ? "none" : string.Join(", ", faces.Select(f => $"{f.W:F0} px at ({f.X:F0}, {f.Y:F0}) scoring {f.Score:F2}"));

    static string FirstDifference(List<Word> a, List<Word> b)
    {
        for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
            if (a[i] != b[i]) return $"\"{a[i].Text}\" at ({a[i].X:F1}, {a[i].Y:F1}) became \"{b[i].Text}\" at ({b[i].X:F1}, {b[i].Y:F1})";
        return a.Count > b.Count ? $"\"{a[b.Count].Text}\" is gone" : b.Count > a.Count ? $"\"{b[a.Count].Text}\" is new" : "none";
    }

    static string Hash(Bitmap img) => BitmapPixels.Read(img, (bgra, stride) => Convert.ToHexString(SHA256.HashData(bgra[..(stride * img.Height)]))[..16]);

    static Bitmap Load(string path)
    {
        using var file = new Bitmap(path);
        var img = new Bitmap(file.Width, file.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(img);
        g.DrawImage(file, 0, 0, file.Width, file.Height);
        return img;
    }
}
