using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiteShot;

internal sealed class UploadRecord
{
    public string Url { get; set; } = "";
    public DateTime Time { get; set; }
    public DateTime? Expires { get; set; }
    /// <summary>fortefile.com file id and the token that deletes it early (none for links from older versions).</summary>
    public string? Id { get; set; }
    public string? DeleteToken { get; set; }
    public bool Expired => Expires is DateTime e && e <= DateTime.Now;
}

internal sealed class AppSettings
{
    [JsonConverter(typeof(JsonStringEnumConverter))] public Keys HotkeyCapture { get; set; } = Keys.PrintScreen;
    [JsonConverter(typeof(JsonStringEnumConverter))] public Keys HotkeyFullScreen { get; set; } = Keys.Shift | Keys.PrintScreen;
    [JsonConverter(typeof(JsonStringEnumConverter))] public Keys HotkeyLastRegion { get; set; } = Keys.Control | Keys.PrintScreen;

    public string SaveFolder { get; set; } = DefaultSaveFolder();

    /// <summary>Pictures\Secure Screenshot, or Pictures\LiteShot where that folder is already there from before the rename.</summary>
    static string DefaultSaveFolder()
    {
        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        string old = Path.Combine(pictures, "LiteShot");
        return System.IO.Directory.Exists(old) ? old : Path.Combine(pictures, "Secure Screenshot");
    }
    public string FileNamePattern { get; set; } = "Screenshot_{yyyy-MM-dd_HH-mm-ss}";
    public string ImageFormat { get; set; } = "png";
    public int JpegQuality { get; set; } = 92;
    public bool AskWhereToSave { get; set; } = true;
    public bool AutoSaveCopies { get; set; }
    public string? LastSaveDirectory { get; set; }

    /// <summary>How long uploaded links live on fortefile.com: 1h, 12h or 24h.</summary>
    public string UploadLifetime { get; set; } = "24h";
    /// <summary>Overrides the upload server (for testing a local fortefile).</summary>
    public string? FortefileServer { get; set; }

    /// <summary>SyncNode API key, encrypted for the current Windows user (see <see cref="AiService.ApiKey"/>).</summary>
    public string? SyncNodeKey { get; set; }
    public string AiEditModel { get; set; } = "kontext-pro";
    public string AiEditCustomModel { get; set; } = "";
    public string AiEditCustomField { get; set; } = "input_image";
    /// <summary>The OpenRouter model Ask AI talks to (see <see cref="AskAi.Models"/>); any OpenRouter ID that reads images.</summary>
    public string AiChatModel { get; set; } = AskAi.DefaultModel;
    public List<string> AiEditPrompts { get; set; } = new();

    public bool ShowMagnifier { get; set; }
    /// <summary>Easier to see: solid black toolbars with white icons, bigger icons, and yellow for what's turned on.</summary>
    public bool BrightMode { get; set; }
    /// <summary>A short name on every toolbar button, so nobody has to hover to find out what it does.</summary>
    public bool ButtonLabels { get; set; }
    /// <summary>
    /// The Simple look: solid light (or, in dark mode, dark) toolbars like apps on a Mac, a name on every button, and the
    /// tool that's on in blue. An alternative to the glass and to Bright mode; it shows the names whatever ButtonLabels says.
    /// </summary>
    public bool SimpleLook { get; set; } = true;
    public bool DetectWindows { get; set; } = true;
    public bool CaptureCursor { get; set; }
    /// <summary>"Hide personal info": blur names, faces, emails, phone and card numbers, IP addresses and <see cref="RedactKeywords"/> on every capture.</summary>
    public bool HidePersonalInfo { get; set; }
    /// <summary>The setting's old name (names only); still read so an earlier choice carries over, never written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoBlurNames { get => false; set { if (value) HidePersonalInfo = true; } }
    /// <summary>The user's own words to hide on every capture: client names, project codes and so on.</summary>
    public List<string> RedactKeywords { get; set; } = new();
    /// <summary>
    /// Screen recording (see Recording/RecordingPlugin.cs): on unless turned off under Settings › General › Screen
    /// recording; off, it adds nothing to the capture screen, the tray menu or the hotkeys.
    /// </summary>
    public bool ScreenRecording { get; set; } = true;
    /// <summary>The setting's name while it was a test (test copies only); still read so that choice carries over, never written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool? ExperimentalRecording { get => null; set { if (value is bool on) ScreenRecording = on; } }
    [JsonConverter(typeof(JsonStringEnumConverter))] public Keys HotkeyRecord { get; set; } = Keys.Control | Keys.Shift | Keys.PrintScreen;
    /// <summary>Recordings blur names, emails, phone and card numbers, IP addresses and <see cref="RedactKeywords"/>.</summary>
    public bool RecordHidePersonalInfo { get; set; } = true;
    public bool RecordBlurFaces { get; set; } = true;
    public int RecordFps { get; set; } = 15;
    /// <summary>The one notification saying how to start a recording has been shown.</summary>
    public bool RecordingIntroShown { get; set; }
    public bool ShowNotifications { get; set; } = true;
    /// <summary>Off unless the user opts in: check for, download and install updates on its own.</summary>
    public bool AutoUpdate { get; set; }
    /// <summary>On unless the user turns it off: look for new versions every few hours and say when one is out.</summary>
    public bool CheckForUpdates { get; set; } = true;
    public string UpdateChannel { get; set; } = "stable";
    /// <summary>Overrides the update server built into the app (for testing a local server).</summary>
    public string? UpdateServer { get; set; }
    public DateTime? LastUpdateCheck { get; set; }
    /// <summary>On unless the user turns it off: the first update check of each day says this copy is in use, by <see cref="InstallId"/>.</summary>
    public bool CountUsage { get; set; } = true;
    /// <summary>A random number made once per copy, so the update server can count copies; nothing about the PC or the user.</summary>
    public string? InstallId { get; set; }
    /// <summary>The UTC day this copy was last counted, so it's counted once a day however often it checks.</summary>
    public string? LastCountedDay { get; set; }
    /// <summary>The newest version the last check saw, so a new version is announced once and still shows after a restart.</summary>
    public string? LatestVersion { get; set; }
    /// <summary>The version that ran last, to notice when LiteShot has been updated, by itself or by hand.</summary>
    public string? LastRunVersion { get; set; }
    public DateTime? UpdatedAt { get; set; }
    /// <summary>Release notes and the version they belong to, kept so the new version can say what's new.</summary>
    public string? NotesVersion { get; set; }
    public string? Notes { get; set; }
    public bool FirstRunShown { get; set; }

    public int AnnotationColor { get; set; } = unchecked((int)0xFFFF3B30);
    public string TextFamily { get; set; } = "Segoe UI Semibold";
    public bool TextBold { get; set; }
    public bool TextItalic { get; set; }
    public string TextAlign { get; set; } = "Left";
    public string TextLook { get; set; } = "Plain";
    public Dictionary<string, float> ToolSizes { get; set; } = new();
    public int[]? LastRegion { get; set; }
    public List<UploadRecord> Uploads { get; set; } = new();

    /// <summary>Where settings live. Still "LiteShot", the app's old name, so copies that update keep their settings.</summary>
    public static string Directory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteShot");
    static string FilePath => Path.Combine(Directory, "settings.json");
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppSettings Current { get; private set; } = Load();

    static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new();
        }
        catch { /* a corrupt file falls back to defaults */ }
        return new();
    }

    public void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
        }
        catch { /* settings are best effort */ }
    }
}
