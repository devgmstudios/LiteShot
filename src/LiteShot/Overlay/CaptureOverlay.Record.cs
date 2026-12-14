namespace LiteShot.Overlay;

/// <summary>
/// Screen recording (see Recording/RecordingPlugin.cs) works like a screenshot: select an area or click a
/// window, then click Record on the toolbar (next to Copy and Save). Opened from the record shortcut, Settings or the
/// tray menu, the capture screen says so; nothing starts until Record is clicked (or Enter is pressed).
/// </summary>
internal sealed partial class CaptureOverlay
{
    bool pickForRecording;
    ToolButton? recordButton;

    /// <summary>
    /// While screen recording is on, a Record button (a red dot in a ring, the same size as the other icons) sits by Copy and
    /// Save: it records the selected area, live, as it is on screen (the annotations aren't part of a recording).
    /// </summary>
    void AddRecordButton()
    {
        if (!Recording.RecordingPlugin.Enabled) return;
        string key = AppSettings.Current.HotkeyRecord == Keys.None ? "" : HotkeyText.Format(AppSettings.Current.HotkeyRecord);
        recordButton = new ToolButton
        {
            Tip = "Record this area as a video · personal info and faces blurred",
            Label = "Record",
            Shortcut = key.Length > 0 ? key : null,
            CustomPaint = PaintRecordButton,
            IsEnabled = () => host?.Recording.Busy != true,
            IsActive = () => pickForRecording && hasSel,   // opened to record: the button to click is lit
            OnClick = () => StartRecordingPicked(wholeScreen: false),
        };
        // Its own group, just before Copy and Save.
        actions.Insert(Math.Max(0, actions.Groups.Count - 2), recordButton);
    }

    /// <summary>The record icon in the usual icon square: a ring drawn like the other icons, with a red dot inside.</summary>
    void PaintRecordButton(Graphics g, RectangleF r, GlassTone tone)
    {
        bool enabled = recordButton?.Enabled ?? true;
        var red = !enabled ? tone.Disabled : SystemTheme.HighContrast ? SystemColors.Highlight : Color.FromArgb(255, 59, 48);
        var state = g.Save();
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        // On the icons' 24-unit grid: a ring 18 across and a dot 10 across.
        float unit = r.Width / 24f, cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        var ring = !enabled ? tone.Disabled : recordButton?.Active == true ? tone.OnGlyph : tone.Glyph;
        using (var pen = new Pen(ring, (tone.Bright ? 2.3f : 1.8f) * unit))
            g.DrawEllipse(pen, cx - 9 * unit, cy - 9 * unit, 18 * unit, 18 * unit);
        using (var fill = new SolidBrush(red))
            g.FillEllipse(fill, cx - 5 * unit, cy - 5 * unit, 10 * unit, 10 * unit);
        g.Restore(state);
    }

    /// <summary>The record shortcut while the capture screen is open: record the selection, or say how to pick one.</summary>
    public void RecordNow()
    {
        if (closing) return;
        if (hasSel && page == null) StartRecordingPicked(wholeScreen: false);
        else if (!pickForRecording) PickForRecording();
    }

    /// <summary>Opened by the record shortcut, Settings or the tray menu: the same capture screen, with a hint.</summary>
    public void PickForRecording()
    {
        pickForRecording = true;
        LongFlash("Select an area or click a window, then click Record", mouse);
    }

    /// <summary>After a selection in record mode: say where Record is.</summary>
    void PointAtRecord()
    {
        if (recordButton == null || closing) return;
        var b = recordButton.Bounds;
        LongFlash("Click Record to start recording", new Point((int)(b.X + b.Width / 2), (int)b.Y - Px(26)));
    }

    bool HandleRecordKey(Keys k)
    {
        if (!pickForRecording || k is not (Keys.Enter or Keys.Space)) return false;
        StartRecordingPicked(wholeScreen: !hasSel);
        return true;
    }

    void StartRecordingPicked(bool wholeScreen)
    {
        if (closing) return;
        if (host == null) { ShowFlash("Recording needs the tray app"); return; }
        var area = wholeScreen ? monitors[MonitorIndexAt(mouse)] : hasSel ? sel : hoverWindow ?? Rectangle.Empty;
        if (area.Width < Px(32) || area.Height < Px(32)) { ShowFlash("Select a bigger area to record"); return; }
        var screen = new Rectangle(area.X + virt.X, area.Y + virt.Y, area.Width, area.Height);
        CloseOverlay();
        host.StartRecording(screen);
    }
}
