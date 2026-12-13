using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace LiteShot.Recording;

/// <summary>
/// The recording's own control: a small dark bar by the recorded area with the time, what's being hidden, two switches
/// (Faces: blur faces; Text: hide personal info in text) and a Stop button, plus a thin red border around the area.
/// Neither ever takes the focus, and both are left out of every capture (WDA_EXCLUDEFROMCAPTURE, Windows 10 2004 and
/// later), so they never appear in the video or in screenshots. The bar can be dragged out of the way.
/// </summary>
internal sealed class RecordingBar : Form
{
    enum Spot { None, Faces, Text, Stop }

    readonly ScreenRecorder recorder;
    readonly Action stop;
    readonly Border border;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    readonly float s;
    readonly Font timeFont, textFont;
    bool saving, blink = true;
    RectangleF stopButton, facesButton, textButton;
    Spot hover;

    public RecordingBar(Rectangle area, ScreenRecorder recorder, Action stop)
    {
        this.recorder = recorder;
        this.stop = stop;
        var anchor = new Point(area.X + area.Width / 2, area.Bottom);
        s = ScreenCapture.ScaleAt(anchor);
        timeFont = new Font("Segoe UI Semibold", 13f * s, GraphicsUnit.Pixel);
        textFont = new Font("Segoe UI", 12.5f * s, GraphicsUnit.Pixel);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        Text = "Secure Screenshot recording";
        BackColor = Color.FromArgb(30, 30, 34);
        DoubleBuffered = true;
        Size = new Size((int)(468 * s), (int)(44 * s));
        Location = Place(area, Size, (int)(10 * s));
        timer.Tick += (_, _) => { blink = !blink; Invalidate(); };
        border = new Border(area, Math.Max(2, (int)MathF.Round(2 * s)));
    }

    static Point Place(Rectangle area, Size size, int gap)
    {
        var work = Screen.FromPoint(new Point(area.X + area.Width / 2, area.Y + area.Height / 2)).WorkingArea;
        int x = Math.Clamp(area.X + (area.Width - size.Width) / 2, work.Left + gap, Math.Max(work.Left + gap, work.Right - size.Width - gap));
        if (area.Bottom + gap + size.Height <= work.Bottom) return new Point(x, area.Bottom + gap);   // below
        if (area.Top - gap - size.Height >= work.Top) return new Point(x, area.Top - gap - size.Height);   // above
        return new Point(x, Math.Min(area.Bottom, work.Bottom) - gap - size.Height);   // inside: left out of the video anyway
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 /* WS_EX_NOACTIVATE */ | 0x80 /* WS_EX_TOOLWINDOW */ | 0x8 /* WS_EX_TOPMOST */;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ExcludeFromCapture(Handle);
        Native.ApplyWindowChrome(Handle, dark: true, corner: Native.DWMWCP_ROUND, mica: false);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        border.Show();
        timer.Start();
    }

    /// <summary>Shows what the recorder is doing now.</summary>
    public void UpdateStatus() => Invalidate();

    public void Saving()
    {
        saving = true;
        Invalidate();
    }

    string Status()
    {
        if (saving) return "Saving…";
        bool text = recorder.HideText, faces = recorder.BlurFaces;
        // Hovering a switch says what clicking it does.
        if (hover == Spot.Faces) return faces ? "Click: stop blurring faces" : "Click: blur faces";
        if (hover == Spot.Text) return text ? "Click: stop hiding text" : "Click: hide names, emails…";
        if (!text && !faces) return "Nothing is hidden";
        if (recorder.ScanFailing) return "Couldn't check: blurring all";
        int n = recorder.Hidden;
        return n switch
        {
            0 => text ? "Hiding personal info" : "Blurring faces",
            1 => "Hiding 1 detail",
            _ => $"Hiding {n} details",
        };
    }

    /// <summary>A switch: lit with a tick when on, an outline with a struck-out ring when off.</summary>
    void Switch(Graphics g, RectangleF r, string label, bool on, bool over)
    {
        using (var path = Ui.RoundRect(r, r.Height / 2))
        {
            if (on)
            {
                using var fill = new SolidBrush(over ? Color.White : Color.FromArgb(228, 228, 234));
                g.FillPath(fill, path);
            }
            else
            {
                if (over) using (var fill = new SolidBrush(Color.FromArgb(52, 52, 58))) g.FillPath(fill, path);
                using var line = new Pen(Color.FromArgb(96, 96, 104), Math.Max(1, s));
                g.DrawPath(line, path);
            }
        }
        float mark = 9 * s, mx = r.X + 10 * s, my = r.Y + (r.Height - mark) / 2;
        var ink = on ? Color.FromArgb(30, 30, 34) : Color.FromArgb(150, 150, 158);
        using (var pen = new Pen(ink, 1.7f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            if (on) g.DrawLines(pen, new[] { new PointF(mx, my + mark * 0.55f), new PointF(mx + mark * 0.38f, my + mark * 0.9f), new PointF(mx + mark, my + mark * 0.1f) });
            else
            {
                g.DrawEllipse(pen, mx, my, mark, mark);
                g.DrawLine(pen, mx + mark * 0.15f, my + mark * 0.85f, mx + mark * 0.85f, my + mark * 0.15f);
            }
        }
        var box = Rectangle.Round(RectangleF.FromLTRB(mx + mark + 5 * s, r.Top, r.Right - 8 * s, r.Bottom));
        TextRenderer.DrawText(g, label, textFont, box, ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        float pad = 14 * s, mid = Height / 2f;

        // ● 1:23
        float dot = 10 * s;
        using (var red = new SolidBrush(saving || blink ? Color.FromArgb(255, 69, 58) : Color.FromArgb(110, 40, 36)))
            g.FillEllipse(red, pad, mid - dot / 2, dot, dot);
        var t = recorder.Elapsed;
        string time = t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        float x = pad + dot + 8 * s;
        TextRenderer.DrawText(g, time, timeFont, new Point((int)x, (int)(mid - timeFont.Height / 2f)), Color.White, TextFormatFlags.NoPadding);
        x += TextRenderer.MeasureText(g, "00:00", timeFont, Size.Empty, TextFormatFlags.NoPadding).Width + 12 * s;

        // Faces, Text, Stop
        float bw = 74 * s, bh = 30 * s, sh = 26 * s;
        stopButton = new RectangleF(Width - pad / 2 - bw, mid - bh / 2, bw, bh);
        textButton = new RectangleF(stopButton.Left - 10 * s - 62 * s, mid - sh / 2, 62 * s, sh);
        facesButton = new RectangleF(textButton.Left - 6 * s - 70 * s, mid - sh / 2, 70 * s, sh);
        var statusBox = new Rectangle((int)x, 0, (int)(facesButton.Left - x - 8 * s), Height);
        TextRenderer.DrawText(g, Status(), textFont, statusBox, Color.FromArgb(200, 200, 206),
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        Switch(g, facesButton, "Faces", recorder.BlurFaces, hover == Spot.Faces && !saving);
        Switch(g, textButton, "Text", recorder.HideText, hover == Spot.Text && !saving);
        using (var path = Ui.RoundRect(stopButton, 7 * s))
        using (var fill = new SolidBrush(saving ? Color.FromArgb(70, 70, 76) : hover == Spot.Stop ? Color.FromArgb(255, 82, 72) : Color.FromArgb(232, 60, 52)))
            g.FillPath(fill, path);
        float icon = 9 * s;
        using (var square = Ui.RoundRect(new RectangleF(stopButton.X + 12 * s, mid - icon / 2, icon, icon), 2 * s))
            g.FillPath(Brushes.White, square);
        var label = Rectangle.Round(RectangleF.FromLTRB(stopButton.X + 12 * s + icon + 6 * s, stopButton.Top, stopButton.Right - 6 * s, stopButton.Bottom));
        TextRenderer.DrawText(g, "Stop", textFont, label, Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }

    Spot At(Point p) => stopButton.Contains(p) ? Spot.Stop : facesButton.Contains(p) ? Spot.Faces : textButton.Contains(p) ? Spot.Text : Spot.None;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var spot = At(e.Location);
        if (spot != hover) { hover = spot; Invalidate(); }
        Cursor = spot != Spot.None ? Cursors.Hand : Cursors.SizeAll;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (hover != Spot.None) { hover = Spot.None; Invalidate(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        switch (At(e.Location))
        {
            case Spot.Stop:
                if (!saving) stop();
                return;
            case Spot.Faces:
                if (!saving) Toggle(faces: true);
                return;
            case Spot.Text:
                if (!saving) Toggle(faces: false);
                return;
        }
        // Anywhere else drags the bar.
        ReleaseCapture();
        SendMessage(Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
    }

    /// <summary>Switches faces or text from the next frame on (not the frames already recorded).</summary>
    internal void Toggle(bool faces)
    {
        bool text = recorder.HideText, blur = recorder.BlurFaces;
        if (faces) blur = !blur;
        else text = !text;
        recorder.SetPrivacy(text, blur);
        Invalidate();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Dispose();
        border.Close();
        timeFont.Dispose();
        textFont.Dispose();
        base.OnFormClosed(e);
    }

    /// <summary>True when Windows will leave the window out of screen captures.</summary>
    internal static bool ExcludeFromCapture(IntPtr hwnd)
    {
        try { return SetWindowDisplayAffinity(hwnd, 0x11 /* WDA_EXCLUDEFROMCAPTURE */); }
        catch (EntryPointNotFoundException) { return false; }
    }

    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>A thin red line just outside the recorded area; clicks go through it.</summary>
    sealed class Border : Form
    {
        public Border(Rectangle area, int width)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            BackColor = Color.FromArgb(255, 69, 58);
            Opacity = 0.9;   // makes it a layered window, so it can be click-through
            Bounds = Rectangle.Inflate(area, width, width);
            var ring = new Region(new Rectangle(Point.Empty, Bounds.Size));
            ring.Exclude(new Rectangle(width, width, area.Width, area.Height));
            Region = ring;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x80 | 0x8 | 0x20 /* WS_EX_TRANSPARENT */ | 0x80000 /* WS_EX_LAYERED */;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Without the exclusion it would only be outside the area, so it could still show in another capture; hide it then.
            if (!ExcludeFromCapture(Handle)) Opacity = 0;
        }
    }
}
