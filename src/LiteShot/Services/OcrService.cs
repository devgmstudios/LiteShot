using System.Buffers;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace LiteShot;

/// <summary>A recognized word and where it is in the source image.</summary>
internal readonly record struct OcrWord(string Text, RectangleF Bounds);

/// <summary>Text recognition with the OCR engine built into Windows — offline, no extra downloads.</summary>
internal static class OcrService
{
    static OcrEngine CreateEngine() => OcrEngine.TryCreateFromUserProfileLanguages()
        ?? throw new InvalidOperationException("No OCR language is installed. Add one under Settings › Time & language › Language & region.");

    public static async Task<string> RecognizeAsync(Bitmap image)
    {
        var engine = CreateEngine();
        using var bitmap = await ToSoftwareBitmapAsync(image, UpscaleFor(image));
        var result = await engine.RecognizeAsync(bitmap);
        return string.Join(Environment.NewLine, result.Lines.Select(l => l.Text));
    }

    /// <summary>Every line as its words, with positions in <paramref name="image"/>'s pixels.</summary>
    public static async Task<List<List<OcrWord>>> RecognizeWordsAsync(Bitmap image)
    {
        var engine = CreateEngine();
        // Upscaling helps with small screen text; cap the work for big multi-monitor captures.
        float scale = Math.Min(2f, MathF.Sqrt(16_000_000f / Math.Max(1, image.Width * image.Height)));
        scale = Math.Max(1f, Math.Min(scale, Math.Min(OcrEngine.MaxImageDimension / (float)image.Width, OcrEngine.MaxImageDimension / (float)image.Height)));
        using var bitmap = await ToSoftwareBitmapAsync(image, scale);
        var result = await engine.RecognizeAsync(bitmap);
        return result.Lines.Select(l => l.Words.Select(w => new OcrWord(w.Text, new RectangleF(
            (float)w.BoundingRect.X / scale, (float)w.BoundingRect.Y / scale,
            (float)w.BoundingRect.Width / scale, (float)w.BoundingRect.Height / scale))).ToList()).ToList();
    }

    /// <summary>Every line as its words in a grey picture (one byte a pixel), read as it is, at its own size.</summary>
    public static async Task<List<List<OcrWord>>> RecognizeGrayAsync(byte[] gray, int width, int height)
    {
        var engine = CreateEngine();
        var bgra = new byte[width * height * 4];
        for (int i = 0; i < gray.Length; i++)
        {
            byte v = gray[i];
            bgra[i * 4] = bgra[i * 4 + 1] = bgra[i * 4 + 2] = v;
            bgra[i * 4 + 3] = 255;
        }
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(bgra.AsBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(bitmap);
        return result.Lines.Select(l => l.Words.Select(w => new OcrWord(w.Text, new RectangleF(
            (float)w.BoundingRect.X, (float)w.BoundingRect.Y, (float)w.BoundingRect.Width, (float)w.BoundingRect.Height))).ToList()).ToList();
    }

    /// <summary>The engine is most accurate on larger glyphs, and screen text at 100% scale is small, so upscale.</summary>
    static float UpscaleFor(Bitmap src)
    {
        float max = OcrEngine.MaxImageDimension;
        float scale = src.Width < 1800 && src.Height < 1800 ? 2f : 1f;
        return Math.Min(scale, Math.Min(max / src.Width, max / src.Height));
    }

    /// <summary>
    /// Converts to a WinRT bitmap (BGRA, or <paramref name="format"/>) for the Windows imaging APIs: resized as
    /// <see cref="Resize"/> does, then flattened onto white as <see cref="ImageOutput.ToPng"/> does. These are exactly the
    /// pixels it used to get through a PNG (a 24-bit PNG is lossless), made faster: no PNG, the flattening done on every
    /// core from a table GDI+ itself filled in, and the buffer reused. The harness checks the result against the PNG round
    /// trip byte for byte (AccuracyCheck).
    /// </summary>
    public static Task<SoftwareBitmap> ToSoftwareBitmapAsync(Bitmap src, float scale, BitmapPixelFormat format = BitmapPixelFormat.Bgra8)
    {
        var (w, h) = SizeFor(src, scale);
        int length = w * h * 4;
        var bgra = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            using (var resized = Resize(src, scale)) Flatten(resized, bgra);
            var bitmap = SoftwareBitmap.CreateCopyFromBuffer(bgra.AsBuffer(0, length), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
            if (format == BitmapPixelFormat.Bgra8) return Task.FromResult(bitmap);
            using (bitmap) return Task.FromResult(SoftwareBitmap.Convert(bitmap, format));
        }
        finally { ArrayPool<byte>.Shared.Return(bgra); }
    }

    // What ImageOutput.ToRgb (GDI+ drawing onto white) makes of colour value c at alpha a: OverWhite[a * 256 + c]. Each
    // channel is blended on its own, so one grey ramp per alpha gives every case. Filled in by GDI+ itself, once.
    static readonly Lazy<byte[]> OverWhite = new(() =>
    {
        using var ramp = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
        for (int a = 0; a < 256; a++)
            for (int c = 0; c < 256; c++) ramp.SetPixel(c, a, Color.FromArgb(a, c, c, c));
        using var flat = ImageOutput.ToRgb(ramp);
        var table = new byte[256 * 256];
        for (int a = 0; a < 256; a++)
            for (int c = 0; c < 256; c++) table[a * 256 + c] = flat.GetPixel(c, a).B;
        return table;
    });

    // Flattens a 32-bit ARGB image onto white into `bgra` (alpha 255), as ImageOutput.ToRgb would, rows in parallel.
    static unsafe void Flatten(Bitmap img, byte[] bgra)
    {
        int w = img.Width, h = img.Height;
        var table = OverWhite.Value;
        var data = img.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte* scan0 = (byte*)data.Scan0;
            int stride = data.Stride;
            Parallel.For(0, h, y =>
            {
                byte* row = scan0 + (long)y * stride;
                int o = y * w * 4;
                for (int x = 0; x < w; x++, row += 4, o += 4)
                {
                    int a = row[3];
                    if (a == 255) { bgra[o] = row[0]; bgra[o + 1] = row[1]; bgra[o + 2] = row[2]; }
                    else { int t = a << 8; bgra[o] = table[t + row[0]]; bgra[o + 1] = table[t + row[1]]; bgra[o + 2] = table[t + row[2]]; }
                    bgra[o + 3] = 255;
                }
            });
        }
        finally { img.UnlockBits(data); }
    }

    static (int W, int H) SizeFor(Bitmap src, float scale) => (Math.Max(1, (int)(src.Width * scale)), Math.Max(1, (int)(src.Height * scale)));

    /// <summary>The image resized for OCR (GDI+, high-quality bicubic).</summary>
    internal static Bitmap Resize(Bitmap src, float scale)
    {
        var (w, h) = SizeFor(src, scale);
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = scale == 1f ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
        return bmp;
    }
}
