using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace LiteShot.Recording;

/// <summary>
/// Screen recording, kept apart as a plugin: the tray app talks to it through this class only. It's an experiment, off
/// unless Settings › General › Experimental turns it on; until then it adds no menu items and no hotkey.
///
/// Recording works like a screenshot: pick an area, a window or the screen with the capture overlay, and an MP4 with
/// names, emails, phone and card numbers, the Keywords to hide and faces blurred is saved to the screenshots folder.
/// Everything happens on this PC (see <see cref="ScreenRecorder"/>).
/// </summary>
internal sealed class RecordingPlugin : IDisposable
{
    readonly TrayApp host;
    readonly ToolStripMenuItem recordItem, screenItem, stopItem;
    ScreenRecorder? recorder;
    RecordingBar? bar;
    Task? stopping;
    bool starting;

    static AppSettings Settings => AppSettings.Current;

    public static bool Enabled => Settings.ExperimentalRecording;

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
    }

    public ToolStripItem[] MenuItems => new ToolStripItem[] { stopItem, recordItem, screenItem };

    /// <summary>The menu items for the current state: none while the plugin is off (unless a recording is still running).</summary>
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
        string capture = Settings.HotkeyCapture == Keys.None ? "the tray icon" : HotkeyText.Format(Settings.HotkeyCapture);
        string start = $"Press {capture}, pick an area, then click Record";
        return Settings.HotkeyRecord == Keys.None ? start + "." : $"{start}, or press {HotkeyText.Format(Settings.HotkeyRecord)}.";
    }

    /// <summary>Once, when the experiment is first turned on: how to start a recording. Clicking it starts one.</summary>
    public void ShowIntro()
    {
        if (Settings.RecordingIntroShown) return;
        Settings.RecordingIntroShown = true;
        Settings.Save();
        host.Notify("Screen recording is on", HowTo() + " Click here to start one now.", StartPicking, force: true);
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
            return "You're on Remote Desktop, which usually keeps PrtScn on the computer you're sitting at. Use Start recording or the Record button, or pick a shortcut without PrtScn.";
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

    /// <summary>The hotkey to listen for, or none while the plugin is off and nothing is recording.</summary>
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
        string path;
        try
        {
            await Task.Delay(250);   // the overlay is still fading off the screen
            Directory.CreateDirectory(Settings.SaveFolder);
            path = UniquePath(Path.Combine(Settings.SaveFolder, ImageOutput.BuildFileName("Recording_{yyyy-MM-dd_HH-mm-ss}", DateTime.Now) + ".mp4"));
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
            bar = new RecordingBar(area, r, options, Stop);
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
        try
        {
            var result = await r.StopAsync();
            string length = result.Duration.TotalHours >= 1 ? result.Duration.ToString(@"h\:mm\:ss") : result.Duration.ToString(@"m\:ss");
            string what = (Settings.RecordHidePersonalInfo, Settings.RecordBlurFaces) switch
            {
                (true, true) => "personal info and faces blurred",
                (true, false) => "personal info blurred",
                (false, true) => "faces blurred",
                _ => "nothing blurred",
            };
            host.Notify("Recording saved", $"{Path.GetFileName(result.Path)} · {length}, {what}. Click to show it in the folder.",
                () => ImageOutput.RevealInExplorer(result.Path), force: true);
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

    /// <summary>On exit: finish the file rather than leave half an MP4 that won't play.</summary>
    public void Dispose()
    {
        var r = recorder;
        if (r == null) return;
        try { r.StopAsync().Wait(TimeSpan.FromSeconds(15)); }
        catch { /* logged by the recorder */ }
        bar?.Close();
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
