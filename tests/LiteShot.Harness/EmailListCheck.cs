using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using LiteShot;

/// <summary>
/// Email addresses as small underlined links in a dark activity list, the kind of admin page where Windows OCR drops
/// some addresses, reads others in pieces, or garbles their @ (a user's capture of such a page left four readable).
/// Every address, email and IP, must be blurred whole at 100 to 200%, and the dates, titles and countries around them
/// must stay readable. All of it is made up; the IP addresses are from the ranges set aside for documentation.
/// </summary>
static class EmailListCheck
{
    static readonly (string Title, string Email, string After)[] Rows =
    {
        ("Chat", "theodoros.kallis27@gmail.com", "GR · 198.51.100.23"),
        ("Chat", "priyanka.raghunath404@gmail.com", "IN · 2001:db8:4f2a:91::7c1e"),
        ("Login", "mikkojohansson81@gmail.com", "FI · 203.0.113.58"),
        ("Chat", "tomasz.wierzbicki9@gmail.com", "PL · 192.0.2.144"),
        ("Chat", "lucia.ferrandez1234@outlook.com", "ES · 198.51.100.201"),
        ("Email sent", "ayumi.kawabata55@yahoo.com", "612 ms"),
        ("Login", "olusegun.adebayo3@icloud.com", "NG · 203.0.113.9"),
        ("Image edit", "nkemdirim77@aol.com", "US · 2001:db8:7a1::42"),
        ("Chat", "jacquesdupontel@hotmail.com", "FR · 192.0.2.77"),
        ("Chat", "j.halvorsen@northwind-tools.com", "NO · 198.51.100.64"),
        ("Login", "raphael_gonzaga@proton.me", "BR · 203.0.113.120"),
        ("Chat", "priyanka.raghunath404@gmail.com", "IN · 2001:db8:4f2a:91::7c1e"),
    };

    public static void Run(string outDir, Action<bool, string> check)
    {
        foreach (float zoom in new[] { 1f, 1.25f, 1.5f, 2f })
        {
            using var page = Draw(zoom, out var emails, out var keep, out var ips);
            var found = Task.Run(() => PersonalInfo.FindAsync(page, Array.Empty<string>(), faces: false)).GetAwaiter().GetResult()
                .Select(r => r.Area).ToList();
            // What OCR's own reading and the word rules hide, without the second look: shows the page is a hard one.
            // Off the main thread, as the full run has a WinForms context there by now that the OCR call would wait for.
            var lines = Task.Run(() => OcrService.RecognizeWordsAsync(page)).GetAwaiter().GetResult();
            var firstLook = lines.SelectMany(l => PersonalInfo.FindInLine(l.Select(w => w.Text).ToList(), Array.Empty<string>())
                .Select(s => (Rectangle)NameFinder.Cover(l, s.Start, s.Count, page.Size))).ToList();

            string what = $"dark activity list at {zoom * 100:F0}%";
            var missed = emails.Where(e => !Whole(found, e.Value)).Select(e => e.Key).ToList();
            int shown = emails.Sum(e => e.Value.Count), before = emails.Sum(e => e.Value.Count(b => Whole(firstLook, new() { b })));
            check(missed.Count == 0, $"{what}: all {shown} underlined addresses blurred whole (OCR's reading alone: {before})"
                + (missed.Count > 0 ? $"; still readable: {string.Join(", ", missed)}" : ""));
            var openIps = ips.Where(ip => !Whole(found, new() { ip.Value })).Select(ip => ip.Key).ToList();
            check(openIps.Count == 0, $"{what}: all {ips.Count} IP addresses blurred whole" + (openIps.Count > 0 ? $"; still readable: {string.Join(", ", openIps)}" : ""));
            var hidden = keep.Where(k => found.Any(f => f.IntersectsWith(Rectangle.Round(k.Value)))).Select(k => k.Key).Distinct().ToList();
            check(hidden.Count == 0, $"{what}: titles, dates and countries stay readable" + (hidden.Count > 0 ? $" (blurred: {string.Join(", ", hidden)})" : ""));

            page.Save(Path.Combine(outDir, $"36-email-list-{zoom * 100:F0}-page.png"), ImageFormat.Png);
            using var blurred = (Bitmap)page.Clone();
            using (var g = Graphics.FromImage(blurred))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                foreach (var r in found) PersonalInfo.BlurFor(new Redaction(r, false)).Draw(g, page);
            }
            blurred.Save(Path.Combine(outDir, $"36-email-list-{zoom * 100:F0}.png"), ImageFormat.Png);
        }
        Table(outDir, check);
    }

    /// <summary>
    /// A light table whose ruled lines run just under each row's text, from touching the letters to a few pixels below:
    /// an address is blurred to its own ends, not along the line to the cells beside it.
    /// </summary>
    static void Table(string outDir, Action<bool, string> check)
    {
        var cells = new[] { ("Billing", 20f), ("Active", 420f), ("Updated 2 days ago", 560f) };
        var sizes = new[] { (13f, 1), (14f, 2), (14f, 4), (16f, 3), (20f, 4), (20f, 1) };
        using var bmp = new Bitmap(900, 40 + sizes.Length * 60, PixelFormat.Format32bppArgb);
        var emails = new List<RectangleF>();
        var keep = new List<KeyValuePair<string, RectangleF>>();
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var ink = new SolidBrush(Color.FromArgb(30, 30, 40));
            using var rule = new SolidBrush(Color.FromArgb(200, 200, 205));
            var format = StringFormat.GenericTypographic;
            for (int i = 0; i < sizes.Length; i++)
            {
                var (size, under) = sizes[i];
                using var font = new Font("Segoe UI", size, GraphicsUnit.Pixel);
                float y = 30 + i * 60;
                using var path = new GraphicsPath();
                path.AddString("jane.doe@example.com", font.FontFamily, (int)FontStyle.Regular, font.Size, new PointF(140, y), format);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(ink, path);
                var box = path.GetBounds();
                emails.Add(box);
                foreach (var (text, x) in cells)
                {
                    g.DrawString(text, font, ink, x, y, format);
                    keep.Add(new($"{text} ({size} px, line {under} px under)", new RectangleF(x, y, g.MeasureString(text, font, 1000, format).Width, box.Height)));
                }
                g.SmoothingMode = SmoothingMode.None;
                g.FillRectangle(rule, 10, MathF.Ceiling(box.Bottom) + under, 880, 1);
            }
        }
        var found = Task.Run(() => PersonalInfo.FindAsync(bmp, Array.Empty<string>(), faces: false)).GetAwaiter().GetResult().Select(r => r.Area).ToList();
        int missed = emails.Count(e => !Whole(found, new() { e }));
        check(missed == 0, $"table with lines under its rows: all {emails.Count} addresses blurred whole" + (missed > 0 ? $" ({missed} not)" : ""));
        var spread = keep.Where(k => found.Any(f => f.IntersectsWith(Rectangle.Round(k.Value)))).Select(k => k.Key).ToList();
        check(spread.Count == 0, "table with lines under its rows: the blur stops at the address, not along the line" + (spread.Count > 0 ? $" (blurred: {string.Join(", ", spread)})" : ""));
        bmp.Save(Path.Combine(outDir, "36-email-table.png"), ImageFormat.Png);
    }

    // Whether the blurs cover the address from end to end and top to bottom (a pixel of slack at each end).
    static bool Whole(List<Rectangle> found, List<RectangleF> boxes) => boxes.All(box =>
    {
        var over = found.Where(f => f.Top <= box.Top + 1 && f.Bottom >= box.Bottom - 1 && f.Right > box.Left && f.Left < box.Right)
            .OrderBy(f => f.Left).ToList();
        float reached = box.Left + 1;
        foreach (var f in over)
        {
            if (f.Left > reached) break;
            reached = Math.Max(reached, f.Right);
        }
        return reached >= box.Right - 1;
    });

    /// <summary>
    /// The list at <paramref name="zoom"/>: a card per row with a title and a line of details, the address a light grey
    /// link underlined as browsers do it: on whole pixels, broken where letters hang below the line. <paramref name="emails"/> maps each
    /// row's address to its box (an address shown twice has two); <paramref name="keep"/> holds what must stay readable.
    /// </summary>
    static Bitmap Draw(float zoom, out Dictionary<string, List<RectangleF>> emails, out List<KeyValuePair<string, RectangleF>> keep,
        out List<KeyValuePair<string, RectangleF>> ips)
    {
        ips = new List<KeyValuePair<string, RectangleF>>();
        float Z(float v) => v * zoom;
        int width = (int)Z(1100), rowHeight = (int)Z(86);
        var bmp = new Bitmap(width, (int)Z(24) + Rows.Length * rowHeight, PixelFormat.Format32bppArgb);
        emails = new Dictionary<string, List<RectangleF>>();
        keep = new List<KeyValuePair<string, RectangleF>>();
        var background = Color.FromArgb(17, 19, 24);
        using var g = Graphics.FromImage(bmp);
        g.Clear(background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var card = new SolidBrush(Color.FromArgb(23, 25, 31));
        using var border = new Pen(Color.FromArgb(38, 41, 50), Math.Max(1, Z(1)));
        using var titleFont = new Font("Segoe UI Semibold", Z(15), GraphicsUnit.Pixel);
        using var metaFont = new Font("Segoe UI", Z(12.5f), GraphicsUnit.Pixel);
        using var monoFont = new Font("Consolas", Z(12), GraphicsUnit.Pixel);
        using var white = new SolidBrush(Color.FromArgb(236, 237, 242));
        using var grey = new SolidBrush(Color.FromArgb(150, 153, 164));
        using var link = new SolidBrush(Color.FromArgb(196, 199, 210));
        var format = StringFormat.GenericTypographic;
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;

        for (int i = 0; i < Rows.Length; i++)
        {
            var (title, email, after) = Rows[i];
            float top = Z(12) + i * rowHeight;
            g.FillRectangle(card, Z(12), top, width - Z(24), rowHeight - Z(10));
            g.DrawRectangle(border, Z(12), top, width - Z(24), rowHeight - Z(10));
            // A checkbox and an icon tile, as admin lists have.
            g.FillRectangle(white, Z(32), top + Z(24), Z(16), Z(16));
            g.FillEllipse(card, Z(62), top + Z(18), Z(28), Z(28));
            g.DrawEllipse(border, Z(62), top + Z(18), Z(28), Z(28));

            float x = Z(108), y = top + Z(14);
            g.DrawString(title, titleFont, white, x, y, format);
            keep.Add(new(title, new RectangleF(x, y, g.MeasureString(title, titleFont, 1000, format).Width, Z(18))));

            y = top + Z(42);
            using (var clock = new Pen(grey.Color, Math.Max(1, Z(1.2f)))) g.DrawEllipse(clock, x, y + Z(2), Z(11), Z(11));
            x += Z(17);
            string when = $"Dec 18, 2026 12:{19 - i / 3:D2} PM";
            g.DrawString(when, metaFont, grey, x, y, format);
            keep.Add(new(when, new RectangleF(x, y, g.MeasureString(when, metaFont, 1000, format).Width, Z(15))));
            x += g.MeasureString(when + " · ", metaFont, 1000, format).Width;
            g.DrawString("·", metaFont, grey, x - g.MeasureString("· ", metaFont, 1000, format).Width, y, format);

            // The address: filled as a path so the underline can be broken around its letters, as browsers draw it.
            using var path = new GraphicsPath();
            path.AddString(email, metaFont.FontFamily, (int)FontStyle.Regular, metaFont.Size, new PointF(x, y), format);
            var box = path.GetBounds();
            float baseline = y + metaFont.FontFamily.GetCellAscent(FontStyle.Regular) * metaFont.Size / metaFont.FontFamily.GetEmHeight(FontStyle.Regular);
            // Snapped to whole pixels, as browsers draw underlines.
            var line = new RectangleF(MathF.Round(box.Left), MathF.Round(baseline + Z(1.5f)), MathF.Round(box.Width), Math.Max(1, MathF.Round(Z(1))));
            g.SmoothingMode = SmoothingMode.None;
            g.FillRectangle(link, line);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var clip = g.Clip;
            g.SetClip(RectangleF.Inflate(line, 0, Z(1)));
            using (var halo = new Pen(card.Color, Z(3))) g.DrawPath(halo, path);
            g.Clip = clip;
            g.FillPath(link, path);
            var whole = RectangleF.Union(box, line);
            if (!emails.TryGetValue(email, out var list)) emails[email] = list = new List<RectangleF>();
            list.Add(whole);
            x = box.Right + g.MeasureString(" ", metaFont, 1000, format).Width;

            g.DrawString("· ", metaFont, grey, x, y, format);
            x += g.MeasureString("· ", metaFont, 1000, format).Width;
            var parts = after.Split(" · ");
            if (parts.Length == 2)
            {
                g.DrawString(parts[0], metaFont, grey, x, y, format);
                keep.Add(new(parts[0], new RectangleF(x, y, g.MeasureString(parts[0], metaFont, 1000, format).Width, Z(15))));
                x += g.MeasureString(parts[0] + " · ", metaFont, 1000, format).Width;
                g.DrawString("·", metaFont, grey, x - g.MeasureString("· ", metaFont, 1000, format).Width, y, format);
                using (var ip = new GraphicsPath())
                {
                    ip.AddString(parts[1], monoFont.FontFamily, (int)FontStyle.Regular, monoFont.Size, new PointF(x, y + Z(1)), format);
                    g.FillPath(grey, ip);
                    ips.Add(new(parts[1], ip.GetBounds()));
                }
                x += g.MeasureString(parts[1] + " ", monoFont, 1000, format).Width;
            }
            else
            {
                g.DrawString(after, metaFont, grey, x, y, format);
                x += g.MeasureString(after + " ", metaFont, 1000, format).Width;
            }
            g.DrawString("· router-lime", metaFont, grey, x, y, format);
        }
        return bmp;
    }
}
