using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;

namespace LiteShot;

/// <summary>A Replicate model and how to hand it the screenshot.</summary>
internal sealed record AiModel(string Key, string Label, string Id, string ImageField, bool ImageAsArray,
    IReadOnlyDictionary<string, object>? Extras = null);

/// <summary>AI image editing through SyncNode → Replicate.</summary>
internal static class AiService
{
    public static readonly AiModel[] EditModels =
    {
        new("kontext-pro", "FLUX Kontext Pro", "black-forest-labs/flux-kontext-pro", "input_image", false,
            new Dictionary<string, object> { ["aspect_ratio"] = "match_input_image", ["output_format"] = "png", ["safety_tolerance"] = 2 }),
        new("nano-banana", "Nano Banana", "google/nano-banana", "image_input", true,
            new Dictionary<string, object> { ["output_format"] = "png" }),
    };

    public static readonly string[] EditSuggestions =
    {
        "Remove the background", "Blur faces and names", "Turn it into a hand-drawn sketch",
        "Make it dark mode", "Upscale and sharpen", "Translate the text to Spanish",
    };

    static AppSettings Settings => AppSettings.Current;

    // ───────────────────────────── key ─────────────────────────────

    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LiteShot.SyncNode");

    /// <summary>The SyncNode key, stored encrypted with Windows DPAPI so only this Windows user can read it.</summary>
    public static string? ApiKey
    {
        get
        {
            string? stored = Settings.SyncNodeKey;
            if (string.IsNullOrEmpty(stored)) return null;
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(stored), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch { return null; }
        }
        set
        {
            Settings.SyncNodeKey = string.IsNullOrWhiteSpace(value) ? null
                : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), Entropy, DataProtectionScope.CurrentUser));
        }
    }

    public static bool HasKey => !string.IsNullOrWhiteSpace(ApiKey);

    /// <summary>The last four characters of the saved key, enough to recognize it without showing it.</summary>
    public static string KeyHint => ApiKey is { Length: >= 4 } k ? k[^4..] : "";

    // ───────────────────────────── models ─────────────────────────────

    /// <summary>The edit model picked in Settings › Cloud & AI.</summary>
    public static AiModel Model =>
        Settings.AiEditModel == "custom" && Settings.AiEditCustomModel.Trim().Length > 0
            ? new AiModel("custom", Settings.AiEditCustomModel.Trim(), Settings.AiEditCustomModel.Trim(), Field(Settings.AiEditCustomField, "input_image"), false)
            : EditModels.FirstOrDefault(m => m.Key == Settings.AiEditModel) ?? EditModels[0];

    static string Field(string value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    public static IEnumerable<string> Suggestions() =>
        Settings.AiEditPrompts.Take(2).Concat(EditSuggestions).Distinct(StringComparer.OrdinalIgnoreCase);

    public static void RememberPrompt(string prompt)
    {
        var list = Settings.AiEditPrompts;
        list.RemoveAll(p => string.Equals(p, prompt, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, prompt);
        if (list.Count > 8) list.RemoveRange(8, list.Count - 8);
        Settings.Save();
    }

    // ───────────────────────────── runs ─────────────────────────────

    public static async Task<Bitmap> EditAsync(Bitmap image, string prompt, IProgress<string>? progress, CancellationToken ct)
    {
        var model = Model;
        var input = BuildInput(model, image, prompt, maxSide: 1600);
        string url = await RunAsync(model, input, progress, TimeSpan.FromMinutes(5), ct);
        progress?.Report("Downloading the result…");
        var bytes = await SyncNodeClient.DownloadAsync(url, ct);
        using var ms = new MemoryStream(bytes);
        using var decoded = new Bitmap(ms);
        var result = new Bitmap(decoded.Width, decoded.Height, PixelFormat.Format32bppArgb);
        result.SetResolution(96, 96);
        using (var g = Graphics.FromImage(result))
            g.DrawImage(decoded, new Rectangle(0, 0, decoded.Width, decoded.Height), 0, 0, decoded.Width, decoded.Height, GraphicsUnit.Pixel);
        return result;
    }

    static async Task<string> RunAsync(AiModel model, Dictionary<string, object> input, IProgress<string>? progress, TimeSpan timeout, CancellationToken ct)
    {
        string key = ApiKey ?? throw new SyncNodeException("Add your SyncNode API key in Settings › Cloud & AI.");
        progress?.Report($"Sending to {model.Label}…");
        string job = await SyncNodeClient.SubmitAsync(key, model.Id, input, ct);
        return await SyncNodeClient.WaitAsync(key, job, progress, timeout, ct);
    }

    /// <summary>
    /// The screenshot travels inside the request as a JPEG data URI, so it never sits on a public host;
    /// it is scaled down first to keep the request small.
    /// </summary>
    static Dictionary<string, object> BuildInput(AiModel model, Bitmap image, string prompt, int maxSide)
    {
        string dataUri = ToDataUri(image, maxSide);
        var input = new Dictionary<string, object> { ["prompt"] = prompt };
        input[model.ImageField] = model.ImageAsArray ? new[] { dataUri } : dataUri;
        if (model.Extras != null)
            foreach (var (k, v) in model.Extras) input[k] = v;
        return input;
    }

    internal static string ToDataUri(Bitmap image, int maxSide)
    {
        float scale = Math.Min(1f, maxSide / (float)Math.Max(image.Width, image.Height));
        int w = Math.Max(16, (int)(image.Width * scale)), h = Math.Max(16, (int)(image.Height * scale));
        using var flat = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(flat))
        {
            g.Clear(Color.White);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(image, new Rectangle(0, 0, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
        }
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var ps = new EncoderParameters(1);
        ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
        using var ms = new MemoryStream();
        flat.Save(ms, codec, ps);
        return "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
    }

    /// <summary>Turns SyncNode's errors into a next step the user can take.</summary>
    public static string Friendly(Exception ex)
    {
        string msg = ex.Message;
        if (ex is SyncNodeException { Status: 402 } || msg.Contains("Insufficient balance", StringComparison.OrdinalIgnoreCase))
            return "Your SyncNode balance is empty. Top up at syncnode.ai/billing.";
        if (msg.Contains("replicate", StringComparison.OrdinalIgnoreCase) && msg.Contains("key", StringComparison.OrdinalIgnoreCase))
            return "Add your Replicate token under Connected Provider Credentials at syncnode.ai/api_keys.";
        if (msg.Contains("openrouter", StringComparison.OrdinalIgnoreCase) && msg.Contains("key", StringComparison.OrdinalIgnoreCase))
            return "Add your OpenRouter key under Connected Provider Credentials at syncnode.ai/api_keys.";
        if (msg.Contains("not a valid model", StringComparison.OrdinalIgnoreCase) || msg.Contains("No endpoints found", StringComparison.OrdinalIgnoreCase))
            return "OpenRouter doesn't know that model, or it can't read images. Pick another in Settings › Cloud & AI.";
        if (ex is SyncNodeException { Status: 401 } || msg.Contains("Unauthorized", StringComparison.OrdinalIgnoreCase) || msg.Contains("Invalid API key", StringComparison.OrdinalIgnoreCase))
            return "SyncNode didn't accept the API key. Check it in Settings › Cloud & AI.";
        if (ex is HttpRequestException) return "Couldn't reach SyncNode. Check your internet connection.";
        return msg;
    }
}
