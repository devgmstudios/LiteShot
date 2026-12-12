namespace LiteShot.Overlay;

/// <summary>
/// Screen recording (experimental, see Recording/RecordingPlugin.cs) works like a screenshot: select an area or click a
/// window, then click Record on the toolbar (next to Copy and Save). Opened from the record shortcut, Settings or the
/// tray menu, the capture screen says so; nothing starts until Record is clicked (or Enter is pressed).
/// </summary>
internal sealed partial class CaptureOverlay
{
    bool pickForRecording;
    ToolButton? recordButton;

    /// <summary>
    /// While the experiment is on, a Record button (a red dot and its name) sits by Copy and Save: it records the selected
    /// area, live, as it is on screen (the annotations aren't part of a recording).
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
            Width = 92,
            PaintsFullButton = true,
            CustomPaint = PaintRecordButton,
            IsEnabled = () => host?.Recording.Busy != true,
            IsActive = () => pickForRecording && hasSel,   // opened to record: the button to click is lit
            OnClick = () => StartRecordingPicked(wholeScreen: false),
        };
        // Its own group, just before Copy and Save.
        actions.Insert(Math.Max(0, actions.Groups.Count - 2), recordButton);
    }

    void PaintRecordButton(Graphics g, RectangleF r, GlassTone tone)
    {
        bool enabled = recordButton?.Enabled ?? true;
        float dot = 11 * S;
        var red = !enabled ? tone.Disabled : SystemTheme.HighContrast ? SystemColors.Highlight : Color.FromArgb(255, 59, 48);
        using var fill = new SolidBrush(red);
        if (actions.LabelFont != null)
        {
            // Names are on: the toolbar writes "Record" under the button, so only the dot goes here.
            g.FillEllipse(fill, r.X + r.Width / 2 - dot / 2, r.Y + r.Height / 2 - dot / 2, dot, dot);
            return;
        }
        using var font = Ui.MakeFont(13.5f * S, semibold: true);
        var text = Ui.Measure("Record", font);
        float gap = 7 * S, total = dot + gap + text.Width, x = r.X + (r.Width - total) / 2;
        g.FillEllipse(fill, x, r.Y + r.Height / 2 - dot / 2, dot, dot);
        Ui.DrawText(g, "Record", font, enabled ? tone.Glyph : tone.Disabled, new PointF(x + dot + gap, r.Y + (r.Height - text.Height) / 2));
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
