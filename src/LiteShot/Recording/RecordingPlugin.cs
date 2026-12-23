using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace LiteShot.Recording;

/// <summary>
/// Screen recording, kept apart: the tray app talks to it through this class only. It's on unless Settings › General ›
/// Screen recording turns it off; off, it adds no Record button, no menu items and no hotkey.
///
/// Recording works like a screenshot: pick an area, a window or the screen with the capture overlay, and an MP4 with
/// names, emails, phone and card numbers, IP addresses, the Keywords to hide and faces blurred is saved to the screenshots folder.
/// Everything happens on this PC (see <see cref="ScreenRecorder"/>).
/// </summary>
internal sealed class RecordingPlugin : IDisposable
{
    readonly TrayApp host;
    readonly ToolStripMenuItem recordItem, screenItem, stopItem;
    readonly List<ReviewForm> reviews = new();
    ScreenRecorder? recorder;
    string? fileName;
    RecordingBar? bar;
    Task? stopping;
    bool starting;

    static AppSettings Settings => AppSettings.Current;

    public static bool Enabled => Settings.ScreenRecording;

    /// <summary>Recording, starting or still saving.</summary>
    public bool Busy => starting || recorder != null;

    public RecordingPlugin(TrayApp host)
    {
        this.host = host;
        recordItem = new ToolStripMenuItem("Record screen…", null, (_, _) => Later(() => host.StartCapture(recordPick: true)));
        screenItem = new ToolStripMenuItem("Record full screen", null, (_, _) => Later(() => Start(Screen.FromPoint(Cursor.Position).Bounds)));
        stopItem = new ToolStripMenuItem("Stop recording", null, (_, _) => Stop());
        stopItem.Font = new Font(stopItem.Font, FontStyle.Bold);
        foreach (var item in MenuItems) item.Padding = new Padding(4, 5, 4, 5);
        CleanTempFolder();
    }

    public ToolStripItem[] MenuItems => new ToolStripItem[] { stopItem, recordItem, screenItem };

    /// <summary>The menu items for the current state: none while recording is turned off (unless one is still running).</summary>
    public void RefreshMenu(int iconSize, Color color)
    {
        stopItem.Visible = Busy;
        stopItem.Enabled = recorder != null && stopping == null;
        stopItem.Text = stopping != null ? "Saving recording…" : "Stop recording";
        recordItem.Visible = screenItem.Visible = Enabled && !Busy;
        string key = Settings.HotkeyRecord == Keys.None ? "" : HotkeyText.Format(Settings.HotkeyRecord);
        recordItem.ShortcutKeyDisplayString = stopItem.ShortcutKeyDisplayString = key;
        Set(recordItem, Record);
        Set(screenItem, Icons.Monitor);
        Set(stopItem, StopGlyph);
        void Set(ToolStripMenuItem item, Icons.Glyph glyph)
        {
            var old = item.Image;
            item.Image = Icons.Render(glyph, iconSize, color);
            old?.Dispose();
        }
    }

    /// <summary>How to start a recording, in one line, with this copy's own keys.</summary>
    public static string HowTo()
    {
        string capture = Settings.HotkeyCapture == Keys.None ? "Click the tray icon" : "Press " + HotkeyText.Format(Settings.HotkeyCapture);
        return $"{capture}, select an area, then click Record.";
    }

    /// <summary>
    /// Once: how to start a recording (for someone who updated to the version that has it, or turned it back on).
    /// Clicking it starts one. <paramref name="delayMs"/> lets a notification shown just before it be read first.
    /// </summary>
    public void ShowIntro(string title = "Screen recording is on", int delayMs = 0)
    {
        if (Settings.RecordingIntroShown) return;
        if (delayMs > 0)
        {
            Later(() => ShowIntro(title), delayMs);
            return;
        }
        if (!Enabled) return;   // turned off in the meantime
        Settings.RecordingIntroShown = true;
        Settings.Save();
        host.Notify(title, HowTo() + " Click here to start one now.", StartPicking, force: true);
    }

    /// <summary>Opens the capture screen to pick what to record, once whatever was clicked (Settings, a notification) is gone.</summary>
    public void StartPicking() => Later(() => host.StartCapture(recordPick: true), 350);

    /// <summary>
    /// Why the record shortcut may not work on this PC, or null. The shortcuts come through a keyboard hook, so they work
    /// unless the hook couldn't be installed, another of the app's shortcuts has the same keys, another app has claimed
    /// them too, or (on Remote Desktop) the PrtScn key never reaches this PC.
    /// </summary>
    public static string? ShortcutProblem(bool hooksWork)
    {
        var k = Settings.HotkeyRecord;
        if (k == Keys.None) return "No shortcut set: use the Record button or Start recording.";
        if (!hooksWork) return "Secure Screenshot couldn't watch the keyboard, so no shortcut works right now. Use the Record button or Start recording.";
        string? same = k == Settings.HotkeyCapture ? "Capture an area" : k == Settings.HotkeyFullScreen ? "Capture the full screen"
            : k == Settings.HotkeyLastRegion ? "Capture the last area" : null;
        if (same != null) return $"\u201C{same}\u201D has the same keys. Pick another shortcut.";
        if (ClaimedByAnotherApp(k)) return $"Another app also uses {HotkeyText.Format(k)}. If it doesn't start recording, pick another shortcut.";
        if (SystemInformation.TerminalServerSession && (k & Keys.KeyCode) == Keys.PrintScreen)
            return "You're on Remote Desktop, which may keep PrtScn keys on your own computer. If they don't work, use Start recording, or click the tray icon.";
        return null;
    }

    /// <summary>True when another program has registered these keys as its own hotkey.</summary>
    static bool ClaimedByAnotherApp(Keys k)
    {
        uint mods = 0x4000;   // MOD_NOREPEAT
        if ((k & Keys.Alt) != 0) mods |= 1;
        if ((k & Keys.Control) != 0) mods |= 2;
        if ((k & Keys.Shift) != 0) mods |= 4;
        const int Probe = 0x5EC0;
        if (RegisterHotKey(IntPtr.Zero, Probe, mods, (uint)(k & Keys.KeyCode)))
        {
            UnregisterHotKey(IntPtr.Zero, Probe);
            return false;
        }
        return Marshal.GetLastWin32Error() == 1409;   // ERROR_HOTKEY_ALREADY_REGISTERED
    }

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    /// <summary>The hotkey to listen for, or none while recording is turned off and nothing is recording.</summary>
    public Keys Hotkey => Enabled || Busy ? Settings.HotkeyRecord : Keys.None;

    /// <summary>The record hotkey starts picking what to record, or stops the recording.</summary>
    public bool HandleHotkey(Keys keys)
    {
        if (keys == Keys.None || keys != Hotkey) return false;
        if (Busy) Stop();
        else host.StartCapture(recordPick: true);
        return true;
    }

    /// <summary>Starts recording an area of the screen (physical pixels), once the overlay or menu that chose it has gone.</summary>
    public async void Start(Rectangle area)
    {
        if (Busy) return;
        area = Rectangle.Intersect(area, SystemInformation.VirtualScreen);
        if (area.Width < 32 || area.Height < 32)
        {
            host.Notify("Couldn't start recording", "Pick a bigger area to record.", error: true);
            return;
        }
        starting = true;
        host.RecordingChanged();
        string path, name;
        try
        {
            await Task.Delay(250);   // the overlay is still fading off the screen
            // Recorded into the temp folder (blurred, like everything the recorder writes); Keep in review moves it to the
            // screenshots folder, Discard deletes it.
            Directory.CreateDirectory(TempFolder);
            path = Path.Combine(TempFolder, $"recording-{Guid.NewGuid():N}.mp4");
            name = ImageOutput.BuildFileName("Recording_{yyyy-MM-dd_HH-mm-ss}", DateTime.Now);
            var options = new RecordingOptions
            {
                HideText = Settings.RecordHidePersonalInfo,
                BlurFaces = Settings.RecordBlurFaces,
                Keywords = Settings.RedactKeywords.ToList(),
                Fps = Math.Clamp(Settings.RecordFps, 5, 30),
            };
            var source = new ScreenFrameSource(area);
            var r = new ScreenRecorder(source, path, options);   // owns the source from here on
            await Task.Run(r.Start);
            recorder = r;
            fileName = name;
            bar = new RecordingBar(area, r, Stop);
            r.Changed += () => { try { bar?.BeginInvoke(new Action(() => bar?.UpdateStatus())); } catch (InvalidOperationException) { } };
            bar.Show();
            // If it ends on its own (the encoder failed, the disk filled up), say so as if Stop had been pressed.
            _ = r.Completion.ContinueWith(_ => Stop(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
        }
        catch (Exception ex)
        {
            Program.Log(ex);
            host.Notify("Couldn't start recording", ex.Message, error: true);
        }
        finally
        {
            starting = false;
            host.RecordingChanged();
        }
    }

    /// <summary>Stops the recording and saves it (checking and blurring the last frames can take a moment).</summary>
    public void Stop()
    {
        if (recorder == null || stopping != null) return;
        stopping = StopAsync(recorder);
    }

    async Task StopAsync(ScreenRecorder r)
    {
        bar?.Saving();
        host.RecordingChanged();
        string name = fileName ?? "Recording";
        try
        {
            var result = await r.StopAsync();
            Review(result, name);
        }
        catch (Exception ex)
        {
            Program.Log(ex);
            host.Notify("Recording failed", ex.Message, error: true);
        }
        finally
        {
            recorder = null;
            stopping = null;
            bar?.Close();
            bar = null;
            host.RecordingChanged();
        }
    }

    /// <summary>Plays the recording back: Keep saves it to the screenshots folder, Discard deletes it.</summary>
    void Review(RecordingResult result, string name)
    {
        var review = new ReviewForm(result.Path, Settings.SaveFolder, name, result.FrameSize, result.Fps, (kept, error) =>
        {
            if (kept != null)
                host.Notify("Recording saved", $"{Path.GetFileName(kept)} — click to show it in the folder.", () => ImageOutput.RevealInExplorer(kept), force: true);
            else if (error != null) host.Notify("Couldn't remove the recording", error.Message, error: true);
            else host.Notify("Recording discarded", "Nothing was saved.");
        });
        reviews.Add(review);
        review.FormClosed += (_, _) => reviews.Remove(review);
        review.Show();
        review.Activate();
    }

    /// <summary>Where recordings wait for review: blurred already, and deleted by Discard.</summary>
    public static string TempFolder => Path.Combine(Path.GetTempPath(), "Secure Screenshot recordings");

    /// <summary>Recordings a crash left waiting for review (they're blurred) go after two days.</summary>
    static void CleanTempFolder()
    {
        try
        {
            if (!Directory.Exists(TempFolder)) return;
            foreach (var f in Directory.GetFiles(TempFolder, "recording-*.mp4"))
                if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-2)) File.Delete(f);
        }
        catch { /* best effort */ }
    }

    /// <summary>On exit: finish the file rather than leave half an MP4 that won't play, and keep what's in review.</summary>
    public void Dispose()
    {
        var r = recorder;
        if (r != null)
        {
            try
            {
                var result = r.StopAsync().Wait(TimeSpan.FromSeconds(15)) ? r.Completion.Result : null;
                if (result != null)
                {
                    // Not reviewed yet: keep it, as closing the review window would.
                    Directory.CreateDirectory(Settings.SaveFolder);
                    string dest = UniquePath(Path.Combine(Settings.SaveFolder, (fileName ?? "Recording") + ".mp4"));
                    File.Move(result.Path, dest);
                }
            }
            catch { /* logged by the recorder */ }
            bar?.Close();
        }
        foreach (var review in reviews.ToArray()) review.KeepNow();
    }

    static void Later(Action action, int ms = 220)
    {
        // Like the tray's own items: wait for the menu to close so it isn't in the first frames.
        var timer = new System.Windows.Forms.Timer { Interval = ms };
        timer.Tick += (_, _) => { timer.Dispose(); action(); };
        timer.Start();
    }

    static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path)!, stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            string candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    // ───────────────────────────── icons (24 × 24, like Icons) ─────────────────────────────

    /// <summary>record.circle</summary>
    public static void Record(Graphics g, Pen p, Brush f)
    {
        g.DrawEllipse(p, 3.5f, 3.5f, 17, 17);
        g.FillEllipse(f, 8, 8, 8, 8);
    }

    /// <summary>stop.fill</summary>
    public static void StopGlyph(Graphics g, Pen p, Brush f)
    {
        using var path = Ui.RoundRect(new RectangleF(6, 6, 12, 12), 2.5f);
        g.FillPath(f, path);
    }
}
