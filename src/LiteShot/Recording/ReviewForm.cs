using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using LiteShot.Overlay;

namespace LiteShot.Recording;

/// <summary>
/// A box drawn in review to blur part of the video the live pass didn't: over the whole clip, or from one time to
/// another. Kept in fractions of the frame, so it's the same on the preview and in the full-size video.
/// </summary>
internal sealed class ManualBlur
{
    public RectangleF Area;
    /// <summary>From and to, in 100 ns units; <see cref="long.MaxValue"/> for "to the end".</summary>
    public long Start, End = long.MaxValue;

    public bool WholeClip => Start == 0 && End == long.MaxValue;
    public bool Covers(long time) => time >= Start && time <= End;

    public Rectangle In(Size size) => Rectangle.Intersect(Rectangle.Round(new RectangleF(
        Area.X * size.Width, Area.Y * size.Height, Area.Width * size.Width, Area.Height * size.Height)), new Rectangle(Point.Empty, size));

    /// <summary>
    /// Blurs the boxes that cover <paramref name="time"/> into <paramref name="frame"/>: the screenshot editor's blur
    /// (shrink, box blur, smooth back up) with blocks of a sixth of the box and at least 12 video pixels, square to the
    /// corners. <paramref name="scale"/> is the frame's size against the video's (below 1 for the preview).
    /// </summary>
    public static void Apply(Bitmap frame, IReadOnlyList<ManualBlur> blurs, long time, float scale = 1)
    {
        var active = blurs.Where(b => b.Covers(time)).Select(b => b.In(frame.Size)).Where(r => r.Width > 1 && r.Height > 1).ToList();
        if (active.Count == 0) return;
        using var source = frame.Clone(new Rectangle(Point.Empty, frame.Size), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(frame);
        g.CompositingMode = CompositingMode.SourceCopy;
        foreach (var r in active)
        {
            int block = Math.Max((int)MathF.Ceiling(12 * scale), Math.Min(r.Width, r.Height) / 6);
            using var blurred = BlurShape.Build(source, r, Math.Max(3, block));
            g.DrawImage(blurred, r.X, r.Y, r.Width, r.Height);
        }
    }
}

/// <summary>
/// After a recording stops: play it back, trim its start and end, blur anything the live pass missed, then keep it or
/// throw it away.
/// The recording waits in the temp folder, already blurred (unblurred frames never reach the disk); Keep moves it to
/// the screenshots folder, re-encoding it first with any boxes drawn here, and Discard deletes it. Closing the window
/// keeps it, so a recording is never lost by accident.
/// </summary>
internal sealed class ReviewForm : Form
{
    static readonly Size MaxPreview = new(1280, 720);

    readonly string temp, folder, name;
    readonly Size videoSize, previewSize;
    readonly int fps;
    readonly Action<string?, Exception?> done;
    readonly SettingsTheme theme = new();
    readonly VideoView view;
    readonly Scrubber scrubber;
    readonly PillButton playButton, blurButton, wholeButton, fromButton, toButton, removeButton, discardButton, keepButton;
    readonly PillButton trimStartButton, trimEndButton, untrimButton;
    readonly Label timeLabel, statusLabel, thisBlurLabel;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 15 };

    // Decoded preview frames (JPEG), filled in the background while the window is up.
    readonly List<(long Time, byte[] Jpeg)> frames = new();
    readonly object framesLock = new();
    readonly Task loading;
    volatile bool stopLoading;
    Exception? loadError;
    long frameDuration;

    long position;
    bool playing;
    long playFrom;
    readonly Stopwatch playClock = new();
    int shownIndex = -1;
    Bitmap? shown;

    readonly List<ManualBlur> blurs = new();
    ManualBlur? selected;
    bool drawingMode;

    /// <summary>The part to keep: from the frame at <see cref="trimStart"/> to the frame at <see cref="trimEnd"/>.</summary>
    long trimStart, trimEnd = long.MaxValue;
    bool Trimmed => trimStart > 0 || trimEnd != long.MaxValue;

    bool decided, keeping;
    Task<string>? saving;
    readonly TaskCompletionSource<string?> decision = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="done">Called once on the UI thread: the kept file's path, or null when discarded (with the error if keeping failed).</param>
    public ReviewForm(string tempFile, string saveFolder, string fileName, Size size, int framesPerSecond, Action<string?, Exception?> done)
    {
        temp = tempFile;
        folder = saveFolder;
        name = fileName;
        videoSize = size;
        fps = Math.Max(1, framesPerSecond);
        frameDuration = TimeSpan.TicksPerSecond / fps;
        this.done = done;
        float fit = Math.Min(1f, Math.Min((float)MaxPreview.Width / size.Width, (float)MaxPreview.Height / size.Height));
        previewSize = new Size(Math.Max(2, (int)(size.Width * fit)), Math.Max(2, (int)(size.Height * fit)));

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10F);
        Text = "Review recording · Secure Screenshot";
        Icon = TrayApp.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = theme.Window;
        ForeColor = theme.Text;
        KeyPreview = true;
        MinimumSize = new Size(640, 480);

        view = new VideoView(this) { Dock = DockStyle.Fill };
        scrubber = new Scrubber(this) { Dock = DockStyle.Fill };
        playButton = new PillButton(theme, "Play", 84);
        playButton.Click += (_, _) => TogglePlay();
        timeLabel = new Label { AutoSize = false, Width = 140, TextAlign = ContentAlignment.MiddleCenter, ForeColor = theme.Text, BackColor = theme.Window };

        blurButton = new PillButton(theme, "Blur an area (B)", 150);
        blurButton.Click += (_, _) => SetDrawing(!drawingMode);
        wholeButton = new PillButton(theme, "Whole clip", 104);
        wholeButton.Click += (_, _) => { if (selected != null) { selected.Start = 0; selected.End = long.MaxValue; Changed(); } };
        fromButton = new PillButton(theme, "From here", 100);
        fromButton.Click += (_, _) => SetRange(start: true);
        toButton = new PillButton(theme, "To here", 86);
        toButton.Click += (_, _) => SetRange(start: false);
        removeButton = new PillButton(theme, "Remove", 88);
        removeButton.Click += (_, _) => RemoveSelected();
        thisBlurLabel = new Label { Text = "This blur:", AutoSize = true, ForeColor = theme.SubText, BackColor = theme.Window, Padding = new Padding(6, 7, 0, 0) };
        trimStartButton = new PillButton(theme, "Trim start (I)", 124);
        trimStartButton.Click += (_, _) => SetTrim(start: true);
        trimEndButton = new PillButton(theme, "Trim end (O)", 120);
        trimEndButton.Click += (_, _) => SetTrim(start: false);
        untrimButton = new PillButton(theme, "Undo trim", 100);
        untrimButton.Click += (_, _) => { trimStart = 0; trimEnd = long.MaxValue; UpdateControls(); };
        discardButton = new PillButton(theme, "Discard", 96);
        discardButton.Click += (_, _) => Decide(keep: false);
        keepButton = new PillButton(theme, "Keep", 96, primary: true);
        keepButton.Click += (_, _) => Decide(keep: true);
        statusLabel = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = theme.SubText, BackColor = theme.Window, Font = new Font("Segoe UI", 9F) };

        var timeline = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = theme.Window, Padding = new Padding(14, 8, 14, 0) };
        var playCell = new Panel { Dock = DockStyle.Left, Width = 92, BackColor = theme.Window };
        playCell.Controls.Add(playButton);
        playButton.Location = new Point(0, 4);
        timeLabel.Dock = DockStyle.Right;
        timeline.Controls.Add(scrubber);
        timeline.Controls.Add(timeLabel);
        timeline.Controls.Add(playCell);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = theme.Window, Padding = new Padding(10, 10, 0, 0) };
        bar.Controls.AddRange(new Control[] { blurButton, trimStartButton, trimEndButton, untrimButton, thisBlurLabel, wholeButton, fromButton, toButton, removeButton });
        var choice = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = theme.Window, Padding = new Padding(0, 10, 10, 0) };
        choice.Controls.AddRange(new Control[] { discardButton, keepButton });
        foreach (Control c in bar.Controls.Cast<Control>().Concat(choice.Controls.Cast<Control>())) c.Margin = new Padding(4, 0, 4, 0);
        var actions = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = theme.Window };
        actions.Controls.Add(bar);
        actions.Controls.Add(choice);
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 26, BackColor = theme.Window, Padding = new Padding(16, 0, 16, 6) };
        footer.Controls.Add(statusLabel);

        Controls.Add(view);
        Controls.Add(timeline);
        Controls.Add(actions);
        Controls.Add(footer);
        ClientSize = new Size(previewSize.Width + 32, previewSize.Height + 48 + 56 + 26 + 16);
        view.Padding = new Padding(16, 16, 16, 0);
        ResumeLayout(false);
        PerformLayout();

        timer.Tick += (_, _) => Tick();
        loading = Task.Run(LoadFrames);
        UpdateControls();
    }

    // ───────────────────────────── for checks ─────────────────────────────

    public Task<string?> Decision => decision.Task;
    public bool Loaded => loading.IsCompleted;
    public int FrameCount { get { lock (framesLock) return frames.Count; } }
    public long Duration { get { lock (framesLock) return frames.Count == 0 ? 0 : frames[^1].Time + frameDuration; } }
    public long Position => position;
    public bool Playing => playing;
    public Bitmap? ShownFrame => shown;

    public ManualBlur AddBlur(RectangleF area)
    {
        var b = new ManualBlur { Area = area };
        blurs.Add(b);
        selected = b;
        Changed();
        return b;
    }

    public void Seek(long time) => ShowAt(time, pause: true);
    public void TrimStartHere() => SetTrim(start: true);
    public void TrimEndHere() => SetTrim(start: false);
    public void Keep() => Decide(keep: true);
    public void Discard() => Decide(keep: false);

    // ───────────────────────────── loading ─────────────────────────────

    void LoadFrames()
    {
        try
        {
            using var reader = new Mp4Reader(temp);
            var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var quality = new EncoderParameters(1);
            quality.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
            while (!stopLoading && reader.Next(out long time) is { } frame)
            {
                using (frame)
                using (var small = new Bitmap(previewSize.Width, previewSize.Height, PixelFormat.Format32bppRgb))
                {
                    using (var g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        var source = new Rectangle(0, 0, Math.Min(frame.Width, videoSize.Width), Math.Min(frame.Height, videoSize.Height));
                        g.DrawImage(frame, new Rectangle(Point.Empty, previewSize), source, GraphicsUnit.Pixel);
                    }
                    using var ms = new MemoryStream();
                    small.Save(ms, jpeg, quality);
                    lock (framesLock) frames.Add((time, ms.ToArray()));
                }
                if (frames.Count == 1 || frames.Count % 10 == 0) Post(() => { if (shownIndex < 0) ShowAt(0, pause: false); UpdateControls(); });
            }
        }
        catch (Exception ex)
        {
            loadError = ex;
            Program.Log(ex);
        }
        Post(() => { if (shownIndex < 0) ShowAt(0, pause: false); UpdateControls(); });
    }

    void Post(Action action)
    {
        try { if (IsHandleCreated && !IsDisposed) BeginInvoke(action); }
        catch (InvalidOperationException) { /* closing */ }
    }

    // ───────────────────────────── playback ─────────────────────────────

    void TogglePlay()
    {
        if (playing) { Pause(); return; }
        if (FrameCount == 0) return;
        // Outside the part being kept, or at its end: from its start again.
        if (position < trimStart || position >= Math.Min(Duration, trimEnd + frameDuration) - frameDuration) position = trimStart;
        playing = true;
        playFrom = position;
        playClock.Restart();
        timer.Start();
        UpdateControls();
    }

    void Pause()
    {
        playing = false;
        timer.Stop();
        UpdateControls();
    }

    public void Play() { if (!playing) TogglePlay(); }

    void Tick()
    {
        long at = playFrom + playClock.Elapsed.Ticks;
        long end = Math.Min(Duration, trimEnd == long.MaxValue ? long.MaxValue : trimEnd + frameDuration);
        if ((Loaded || trimEnd != long.MaxValue) && at >= end - 1)
        {
            ShowAt(Math.Max(0, end - frameDuration), pause: true);
            return;
        }
        ShowAt(Math.Min(at, Math.Max(0, end - 1)), pause: false);
    }

    void ShowAt(long time, bool pause)
    {
        if (pause && playing) Pause();
        position = Math.Max(0, time);
        int index;
        byte[]? bytes = null;
        lock (framesLock)
        {
            index = IndexAt(position);
            if (index >= 0 && index != shownIndex) bytes = frames[index].Jpeg;
        }
        if (bytes != null) Present(index, bytes);
        UpdateTime();
    }

    int IndexAt(long time)
    {
        if (frames.Count == 0) return -1;
        int lo = 0, hi = frames.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (frames[mid].Time <= time) lo = mid;
            else hi = mid - 1;
        }
        return lo;
    }

    void Present(int index, byte[] jpeg)
    {
        using var ms = new MemoryStream(jpeg);
        using var decoded = new Bitmap(ms);
        var frame = new Bitmap(decoded.Width, decoded.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(frame)) g.DrawImage(decoded, 0, 0, decoded.Width, decoded.Height);
        long time;
        lock (framesLock) time = frames[index].Time;
        ManualBlur.Apply(frame, blurs, time, previewSize.Width / (float)videoSize.Width);
        shown?.Dispose();
        shown = frame;
        shownIndex = index;
        view.Invalidate();
    }

    /// <summary>Draws the current frame again (after the boxes changed).</summary>
    void Redraw()
    {
        int index = shownIndex;
        shownIndex = -1;
        if (index >= 0) ShowAt(position, pause: false);
        view.Invalidate();
    }

    void UpdateTime()
    {
        timeLabel.Text = $"{Clock(position)} / {Clock(Duration)}";
        scrubber.Invalidate();
    }

    /// <summary>"1:02.5": tenths of a second, so trims and blur ranges in a short clip can be told apart.</summary>
    static string Clock(long ticks)
    {
        var t = TimeSpan.FromTicks((Math.Max(0, ticks) + TimeSpan.TicksPerSecond / 20) / (TimeSpan.TicksPerSecond / 10) * (TimeSpan.TicksPerSecond / 10));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss\.f") : t.ToString(@"m\:ss\.f");
    }

    // ───────────────────────────── blur boxes ─────────────────────────────

    void SetDrawing(bool on)
    {
        drawingMode = on && !decided;
        blurButton.Text = drawingMode ? "Drag over the video…" : "Blur an area (B)";
        blurButton.Invalidate();
        view.Cursor = drawingMode ? Cursors.Cross : Cursors.Default;
        UpdateControls();
    }

    /// <summary>Cuts the recording to start, or end, at the frame showing now.</summary>
    void SetTrim(bool start)
    {
        if (FrameCount == 0 || decided) return;
        long at;
        lock (framesLock) at = frames[Math.Max(0, IndexAt(position))].Time;
        if (start)
        {
            trimStart = at;
            if (trimEnd != long.MaxValue && trimEnd < trimStart) trimEnd = long.MaxValue;
        }
        else
        {
            trimEnd = at;
            if (trimStart > trimEnd) trimStart = 0;
        }
        UpdateControls();
    }

    void SetRange(bool start)
    {
        if (selected == null) return;
        if (start) selected.Start = position;
        else selected.End = position;
        if (selected.End < selected.Start) (selected.Start, selected.End) = (selected.End, selected.Start);
        Changed();
    }

    void RemoveSelected()
    {
        if (selected == null) return;
        blurs.Remove(selected);
        selected = null;
        Changed();
    }

    void Changed()
    {
        Redraw();
        UpdateControls();
    }

    void UpdateControls()
    {
        bool busy = decided;
        int count = FrameCount;
        playButton.Text = playing ? "Pause" : "Play";
        playButton.Invalidate();
        playButton.Enabled = !busy && count > 0;
        blurButton.Enabled = !busy && count > 0;
        // With a blur box picked, its own buttons; otherwise trimming.
        bool boxButtons = selected != null;
        wholeButton.Visible = fromButton.Visible = toButton.Visible = removeButton.Visible = thisBlurLabel.Visible = boxButtons;
        trimStartButton.Visible = trimEndButton.Visible = !boxButtons;
        untrimButton.Visible = !boxButtons && Trimmed;
        wholeButton.Enabled = fromButton.Enabled = toButton.Enabled = removeButton.Enabled = !busy && boxButtons;
        trimStartButton.Enabled = trimEndButton.Enabled = untrimButton.Enabled = !busy && count > 0;
        discardButton.Enabled = keepButton.Enabled = !busy;
        if (saving == null)
        {
            string loadingText = loadError != null ? "This recording couldn't be played back here; Keep still saves it."
                : !Loaded ? $"Loading… {count} frames"
                : "Closing the window keeps the recording.";
            string boxes = blurs.Count == 0 ? "" : blurs.Count == 1 ? " · 1 extra blur" : $" · {blurs.Count} extra blurs";
            string range = selected == null ? "" : selected.WholeClip ? " · selected box: whole clip"
                : $" · selected box: {Clock(selected.Start)} to {(selected.End == long.MaxValue ? "the end" : Clock(selected.End))}";
            string trim = !Trimmed ? "" : $" · keeping {Clock(trimStart)} to {(trimEnd == long.MaxValue ? Clock(Duration) : Clock(trimEnd + frameDuration))}";
            statusLabel.Text = (drawingMode ? "Drag over the video to blur that area. " : "") + loadingText + trim + boxes + range;
        }
        UpdateTime();
    }

    // ───────────────────────────── keep or discard ─────────────────────────────

    // What follows the loading and the saving is posted back to this window's thread rather than awaited: an await
    // resumes wherever the caller's synchronization context says, and without the window's one it resumed on a pool
    // thread, whose Close could land while a control was being created and leave the window half disposed.

    void Decide(bool keep)
    {
        if (decided) return;
        decided = true;
        keeping = keep;
        Pause();
        SetDrawing(false);
        UpdateControls();
        stopLoading = true;
        loading.ContinueWith(_ => Post(() => Decided(keep)), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    void Decided(bool keep)
    {
        if (decision.Task.IsCompleted || saving != null) return;   // KeepNow got there first
        if (!keep)
        {
            Exception? error = null;
            try { DeleteTemp(); }
            catch (Exception ex) { error = ex; }
            Finish(null, error);
            return;
        }
        statusLabel.Text = blurs.Count == 0 && !Trimmed ? "Saving…" : "Saving your changes…";
        var snapshot = blurs.Select(b => new ManualBlur { Area = b.Area, Start = b.Start, End = b.End }).ToList();
        int shownPercent = -1;
        var progress = new Reporter(p =>
        {
            int percent = (int)(p * 100);
            if (percent == shownPercent) return;
            shownPercent = percent;
            Post(() => { if (saving != null && !decision.Task.IsCompleted) statusLabel.Text = $"Saving your changes… {percent}%"; });
        });
        long from = trimStart, to = trimEnd;
        var task = Task.Run(() => Save(snapshot, from, to, progress));
        saving = task;
        task.ContinueWith(t => Post(() => Saved(t)), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    void Saved(Task<string> task)
    {
        if (decision.Task.IsCompleted) return;
        if (task.IsCompletedSuccessfully)
        {
            Finish(task.Result, null);
            return;
        }
        var ex = task.Exception?.GetBaseException() ?? new OperationCanceledException();
        Program.Log(ex);
        // The blurred recording is still in the temp folder; let them try again.
        saving = null;
        decided = false;
        UpdateControls();
        statusLabel.Text = $"Couldn't save the recording: {ex.Message}";
    }

    sealed class Reporter(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    /// <summary>Keeps the recording synchronously (Secure Screenshot is quitting), or finishes what was chosen.</summary>
    public void KeepNow()
    {
        if (decision.Task.IsCompleted) return;
        if (saving != null) { try { saving.Wait(); } catch { } return; }
        bool keep = !decided || keeping;
        decided = true;
        stopLoading = true;
        try { loading.Wait(); } catch { }
        if (!keep)
        {
            Exception? error = null;
            try { DeleteTemp(); }
            catch (Exception ex) { error = ex; }
            Finish(null, error);
            return;
        }
        try { Finish(Save(blurs.ToList(), trimStart, trimEnd, null), null); }
        catch (Exception ex) { Program.Log(ex); Finish(null, ex); }
    }

    /// <summary>
    /// Saves the recording to the folder: moved as it is, or, with extra blur or a trim, decoded, blurred, cut and encoded
    /// again (the frames only ever get more blur). The trimmed copy starts at 0.
    /// </summary>
    string Save(List<ManualBlur> extra, long from, long to, IProgress<double>? progress)
    {
        Directory.CreateDirectory(folder);
        string dest = UniquePath(Path.Combine(folder, name + ".mp4"));
        if (extra.Count == 0 && from == 0 && to == long.MaxValue)
        {
            MoveFile(temp, dest);
            return dest;
        }
        string work = Path.Combine(Path.GetDirectoryName(temp)!, Path.GetFileNameWithoutExtension(temp) + ".blurred.mp4");
        long total = Math.Max(1, Math.Min(Duration, to == long.MaxValue ? Duration : to + frameDuration) - from);
        try
        {
            using (var reader = new Mp4Reader(temp))
            using (var writer = new Mp4Writer(work, videoSize.Width, videoSize.Height, fps))
            {
                while (reader.Next(out long time) is { } decoded)
                    using (decoded)
                    {
                        if (time < from) continue;
                        if (time > to) break;
                        // The decoder may pad the frame (1080 lines are coded as 1088): keep the recorded size.
                        using var frame = decoded.Size == videoSize ? (Bitmap)decoded.Clone()
                            : decoded.Clone(new Rectangle(Point.Empty, videoSize), PixelFormat.Format32bppArgb);
                        ManualBlur.Apply(frame, extra, time);
                        BitmapPixels.Read(frame, (bgra, stride) => { writer.Write(bgra, stride, time - from, frameDuration); return 0; });
                        progress?.Report(Math.Min(1, (time - from) / (double)total));
                    }
                writer.Finish();
            }
            MoveFile(work, dest);
        }
        catch
        {
            try { File.Delete(work); } catch { }
            throw;
        }
        DeleteTemp();
        return dest;
    }

    void Finish(string? path, Exception? error)
    {
        decision.TrySetResult(path);
        done(path, error);
        if (!IsDisposed) Close();
    }

    void DeleteTemp()
    {
        if (File.Exists(temp)) File.Delete(temp);
    }

    static void MoveFile(string from, string to)
    {
        try { File.Move(from, to); }
        catch (IOException)
        {
            File.Copy(from, to);
            File.Delete(from);
        }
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

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Closing without choosing keeps the recording: wait for that to finish, then close.
        if (!decision.Task.IsCompleted && e.CloseReason != CloseReason.WindowsShutDown)
        {
            e.Cancel = true;
            Decide(keep: true);
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Dispose();
        shown?.Dispose();
        base.OnFormClosed(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Space: TogglePlay(); return true;
            case Keys.B: SetDrawing(!drawingMode); return true;
            case Keys.Escape when drawingMode: SetDrawing(false); return true;
            case Keys.Delete: RemoveSelected(); return true;
            case Keys.Left: ShowAt(position - frameDuration, pause: true); return true;
            case Keys.Right: ShowAt(position + frameDuration, pause: true); return true;
            case Keys.Home: ShowAt(0, pause: true); return true;
            case Keys.I: SetTrim(start: true); return true;
            case Keys.O: SetTrim(start: false); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.ApplyWindowChrome(Handle, theme.Dark);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // At most 92% of the screen, whatever the scaling; the video shrinks to fit.
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        int w = Math.Min(Width, (int)(work.Width * 0.92)), h = Math.Min(Height, (int)(work.Height * 0.92));
        Bounds = new Rectangle(work.X + (work.Width - w) / 2, work.Y + (work.Height - h) / 2, w, h);
    }

    // ───────────────────────────── the video ─────────────────────────────

    /// <summary>The current frame, fitted and letterboxed, with the blur boxes drawn on it. Drag to add a box.</summary>
    sealed class VideoView : Control
    {
        readonly ReviewForm owner;
        Point? dragFrom;
        Point dragTo;
        bool moving;
        PointF moveFrom;
        RectangleF moveArea;

        public VideoView(ReviewForm owner)
        {
            this.owner = owner;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = owner.theme.Window;
        }

        RectangleF ImageRect
        {
            get
            {
                var box = new RectangleF(Padding.Left, Padding.Top, Width - Padding.Horizontal, Height - Padding.Vertical);
                var size = owner.previewSize;
                float scale = Math.Min(box.Width / size.Width, box.Height / size.Height);
                float w = size.Width * scale, h = size.Height * scale;
                return new RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
            }
        }

        PointF ToVideo(Point p)
        {
            var r = ImageRect;
            return new PointF(Math.Clamp((p.X - r.X) / r.Width, 0, 1), Math.Clamp((p.Y - r.Y) / r.Height, 0, 1));
        }

        RectangleF ToScreen(RectangleF area)
        {
            var r = ImageRect;
            return new RectangleF(r.X + area.X * r.Width, r.Y + area.Y * r.Height, area.Width * r.Width, area.Height * r.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            var r = ImageRect;
            using (var black = new SolidBrush(Color.Black)) g.FillRectangle(black, r);
            if (owner.shown is { } frame)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(frame, r);
            }
            else
            {
                TextRenderer.DrawText(g, owner.loadError != null ? "Couldn't play this recording back" : "Loading…", Font, Rectangle.Round(r), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var b in owner.blurs)
            {
                bool on = b.Covers(owner.position), sel = b == owner.selected;
                if (!on && !sel) continue;
                var box = ToScreen(b.Area);
                using var pen = new Pen(sel ? owner.theme.Accent : Color.FromArgb(on ? 220 : 120, 255, 255, 255), sel ? 2.2f : 1.4f) { DashStyle = on ? DashStyle.Solid : DashStyle.Dash };
                g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
            }
            if (dragFrom is Point from)
            {
                var box = RectangleF.FromLTRB(Math.Min(from.X, dragTo.X), Math.Min(from.Y, dragTo.Y), Math.Max(from.X, dragTo.X), Math.Max(from.Y, dragTo.Y));
                using var fill = new SolidBrush(Color.FromArgb(60, owner.theme.Accent));
                using var pen = new Pen(owner.theme.Accent, 2f);
                g.FillRectangle(fill, box);
                g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || owner.decided) return;
            Focus();
            var at = ToVideo(e.Location);
            // A box under the pointer (the selected one first) is picked and can be dragged; elsewhere, Blur an area draws one.
            var hit = owner.blurs.Where(b => b.Covers(owner.position) || b == owner.selected).Reverse()
                .OrderByDescending(b => b == owner.selected).FirstOrDefault(b => b.Area.Contains(at));
            if (hit != null && !owner.drawingMode)
            {
                owner.selected = hit;
                moving = true;
                moveFrom = at;
                moveArea = hit.Area;
                owner.Changed();
                return;
            }
            if (owner.drawingMode)
            {
                dragFrom = e.Location;
                dragTo = e.Location;
                Capture = true;
                return;
            }
            if (owner.selected != null) { owner.selected = null; owner.Changed(); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragFrom != null)
            {
                dragTo = e.Location;
                Invalidate();
            }
            else if (moving && owner.selected is { } b)
            {
                var at = ToVideo(e.Location);
                b.Area = new RectangleF(Math.Clamp(moveArea.X + at.X - moveFrom.X, 0, 1 - moveArea.Width),
                    Math.Clamp(moveArea.Y + at.Y - moveFrom.Y, 0, 1 - moveArea.Height), moveArea.Width, moveArea.Height);
                Invalidate();
            }
            else Cursor = owner.drawingMode ? Cursors.Cross : owner.blurs.Any(x => (x.Covers(owner.position) || x == owner.selected) && x.Area.Contains(ToVideo(e.Location))) ? Cursors.SizeAll : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (moving)
            {
                moving = false;
                owner.Changed();
                return;
            }
            if (dragFrom is not Point from) return;
            dragFrom = null;
            Capture = false;
            var a = ToVideo(from);
            var b = ToVideo(e.Location);
            var area = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
            if (area.Width * owner.previewSize.Width >= 6 && area.Height * owner.previewSize.Height >= 6) owner.AddBlur(area);
            Invalidate();
        }
    }

    // ───────────────────────────── the timeline ─────────────────────────────

    /// <summary>The scrubber: what's loaded, where playback is, and the selected box's time range.</summary>
    sealed class Scrubber : Control
    {
        readonly ReviewForm owner;
        bool dragging;

        public Scrubber(ReviewForm owner)
        {
            this.owner = owner;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = owner.theme.Window;
            Cursor = Cursors.Hand;
        }

        RectangleF Track
        {
            get
            {
                float s = DeviceDpi / 96f, h = 6 * s;
                return new RectangleF(10 * s, Height / 2f - h / 2 - 4 * s, Math.Max(1, Width - 20 * s), h);
            }
        }

        float X(long time, long duration) => Track.X + Track.Width * (duration <= 0 ? 0 : Math.Clamp(time / (float)duration, 0, 1));

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = DeviceDpi / 96f;
            var t = Track;
            long duration = owner.Loaded ? owner.Duration : Math.Max(owner.Duration, 1);
            using (var rail = new SolidBrush(owner.theme.FieldBorder))
            using (var path = Ui.RoundRect(t, t.Height / 2)) g.FillPath(rail, path);
            if (owner.selected is { } b)
            {
                float x0 = X(b.Start, duration), x1 = b.End == long.MaxValue ? t.Right : X(b.End, duration);
                using var band = new SolidBrush(Color.FromArgb(110, owner.theme.Accent));
                g.FillRectangle(band, x0, t.Y - 5 * s, Math.Max(2 * s, x1 - x0), t.Height + 10 * s);
            }
            float px = X(owner.position, duration);
            using (var played = new SolidBrush(owner.theme.Accent))
            using (var path = Ui.RoundRect(new RectangleF(t.X, t.Y, Math.Max(t.Height, px - t.X), t.Height), t.Height / 2)) g.FillPath(played, path);
            if (owner.Trimmed)
            {
                // What's cut off is greyed out, with a bracket at each end of what's kept.
                float k0 = X(owner.trimStart, duration), k1 = owner.trimEnd == long.MaxValue ? t.Right : X(owner.trimEnd + owner.frameDuration, duration);
                using var cut = new SolidBrush(Color.FromArgb(150, owner.theme.Window));
                g.FillRectangle(cut, t.X - 2 * s, t.Y - 8 * s, k0 - t.X + 2 * s, t.Height + 16 * s);
                g.FillRectangle(cut, k1, t.Y - 8 * s, t.Right - k1 + 2 * s, t.Height + 16 * s);
                using var bracket = new Pen(owner.theme.Text, 2.2f * s);
                g.DrawLines(bracket, new[] { new PointF(k0 + 4 * s, t.Y - 7 * s), new PointF(k0, t.Y - 7 * s), new PointF(k0, t.Bottom + 7 * s), new PointF(k0 + 4 * s, t.Bottom + 7 * s) });
                g.DrawLines(bracket, new[] { new PointF(k1 - 4 * s, t.Y - 7 * s), new PointF(k1, t.Y - 7 * s), new PointF(k1, t.Bottom + 7 * s), new PointF(k1 - 4 * s, t.Bottom + 7 * s) });
            }
            float knob = 14 * s;
            using (var fill = new SolidBrush(Color.White))
            using (var ring = new Pen(owner.theme.Accent, 2 * s))
            {
                g.FillEllipse(fill, px - knob / 2, t.Y + t.Height / 2 - knob / 2, knob, knob);
                g.DrawEllipse(ring, px - knob / 2, t.Y + t.Height / 2 - knob / 2, knob, knob);
            }
            if (!owner.Loaded)
                TextRenderer.DrawText(g, "loading…", owner.statusLabel.Font, new Point((int)t.Right - 60, (int)(t.Bottom + 4 * s)), owner.theme.SubText);
        }

        void SeekTo(int x)
        {
            var t = Track;
            long duration = owner.Duration;
            long time = (long)(Math.Clamp((x - t.X) / t.Width, 0, 1) * duration);
            owner.ShowAt(Math.Min(time, Math.Max(0, duration - 1)), pause: true);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || owner.FrameCount == 0) return;
            dragging = true;
            Capture = true;
            SeekTo(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) SeekTo(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
            Capture = false;
        }
    }
}
