using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace LiteShot.Harness;

/// <summary>
/// The website's face-blur demo: a video call of made-up people, before and after LiteShot's Shield blur.
///
///   --site-faces &lt;folder&gt;   generates the five portraits with FLUX through SyncNode, using the key saved in LiteShot's
///                            settings (it never leaves this process), about $0.06 each
///   --site-call &lt;folder&gt;    draws the call from those portraits (or the ones kept in Faces/site), finds the faces with LiteShot's own detector and writes
///                            call-before.png, call-after.png and call-faces.txt (the ovals, for data-faces on the page)
///
/// The people are invented and AI-generated, so no real person's face is on the site.
/// </summary>
internal static class SiteCall
{
    const string Model = "black-forest-labs/flux-1.1-pro";
    const string Webcam = "Candid webcam still from a video call, realistic photo, natural colors, face clearly visible, looking toward the camera. ";

    /// <summary>Who is on the call. The first is the speaker; the last has no camera on and shows initials.</summary>
    static readonly (string Name, string File, string Prompt, bool Muted)[] People =
    {
        ("Hannah Clarke", "hannah", "A woman in her mid-thirties with shoulder-length auburn hair and a navy sweater, smiling while she talks, in a bright home office with a plant and a bookshelf softly out of focus behind her, window light.", false),
        ("Daniel Reyes", "daniel", "A Latino man in his forties with short dark hair and light stubble, wearing a gray quarter-zip, listening with a slight smile, in a modern office with a whiteboard behind him.", false),
        ("Maya Okafor", "maya", "A Black woman in her early thirties with natural curly hair, wearing a mustard cardigan, smiling, in a cozy living room with warm lamp light.", true),
        ("Priya Nair", "priya", "A South Asian woman in her late twenties with long dark hair, wearing a white blouse, attentive, in a small apartment with a framed print on the wall, daylight.", false),
        ("Tom Becker", "tom", "A man in his fifties with a short gray beard and glasses, wearing a dark green shirt, nodding, in a home study with wooden shelves.", true),
        ("Elena Vasquez", "", "", false),
    };

    public static int Generate(string dir)
    {
        Directory.CreateDirectory(dir);
        string? key = AiService.ApiKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            Console.WriteLine("No SyncNode key in LiteShot's settings (Settings › Cloud & AI).");
            return 1;
        }
        var balance = Task.Run(() => SyncNodeClient.BalanceAsync(key)).GetAwaiter().GetResult();
        Console.WriteLine($"SyncNode balance before: {balance:0.00}");
        foreach (var p in People.Where(p => p.File != ""))
        {
            string path = Path.Combine(dir, p.File + ".jpg");
            if (File.Exists(path)) { Console.WriteLine($"have   {p.File}.jpg"); continue; }
            var input = new Dictionary<string, object>
            {
                ["prompt"] = Webcam + p.Prompt,
                ["aspect_ratio"] = "4:3",
                ["output_format"] = "jpg",
                ["output_quality"] = 92,
                ["safety_tolerance"] = 2,
            };
            string job = Task.Run(() => SyncNodeClient.SubmitAsync(key, Model, input, CancellationToken.None)).GetAwaiter().GetResult();
            string url = Task.Run(() => SyncNodeClient.WaitAsync(key, job, null, TimeSpan.FromMinutes(4), CancellationToken.None)).GetAwaiter().GetResult();
            byte[] bytes = Task.Run(() => SyncNodeClient.DownloadAsync(url, CancellationToken.None)).GetAwaiter().GetResult();
            File.WriteAllBytes(path, bytes);
            Console.WriteLine($"wrote  {p.File}.jpg ({bytes.Length / 1024} KB)");
        }
        balance = Task.Run(() => SyncNodeClient.BalanceAsync(key)).GetAwaiter().GetResult();
        Console.WriteLine($"SyncNode balance after: {balance:0.00}");
        return 0;
    }

    public static void Render(string dir, Action<bool, string> check)
    {
        // Freshly generated portraits in the folder win; otherwise the ones kept in Faces/site.
        string from = File.Exists(Path.Combine(dir, "hannah.jpg")) ? dir : Path.Combine(AppContext.BaseDirectory, "Faces", "site");
        var photos = People.Where(p => p.File != "").ToDictionary(p => p.File, p => new Bitmap(Path.Combine(from, p.File + ".jpg")));
        try
        {
            // Where each portrait's face is, so tiles and avatars are framed on it.
            var faceIn = new Dictionary<string, Rectangle>();
            foreach (var (file, photo) in photos)
            {
                var found = Task.Run(() => FaceFinder.FindAsync(photo)).GetAwaiter().GetResult();
                check(found.Count == 1, $"site call: one face in {file}.jpg ({found.Count})");
                if (found.Count > 0) faceIn[file] = found.OrderByDescending(f => f.Width * f.Height).First();
            }
            if (faceIn.Count != photos.Count) return;

            using var call = Draw(photos, faceIn);
            var ovals = Task.Run(() => FaceFinder.FindAsync(call)).GetAwaiter().GetResult();
            check(ovals.Count == 10, $"site call: LiteShot finds the 10 faces (5 on camera, 5 avatars): {ovals.Count}");

            using var blurred = (Bitmap)call.Clone();
            using (var g = Graphics.FromImage(blurred))
                foreach (var o in ovals) PersonalInfo.BlurFor(new Redaction(o, true)).Draw(g, call);

            call.Save(Path.Combine(dir, "call-before.png"), ImageFormat.Png);
            blurred.Save(Path.Combine(dir, "call-after.png"), ImageFormat.Png);
            string faces = string.Join(", ", ovals.OrderBy(o => o.Y).ThenBy(o => o.X).Select(o => $"{o.X} {o.Y} {o.Width} {o.Height}"));
            File.WriteAllText(Path.Combine(dir, "call-faces.txt"), faces);
            Console.WriteLine($"data-faces=\"{faces}\"");

            // The hero's "Account team" card: three of the same people as round avatars, sharp and blurred.
            using var team = TeamStrip(photos, faceIn);
            var heads = Task.Run(() => FaceFinder.FindAsync(team)).GetAwaiter().GetResult();
            check(heads.Count == 3, $"site call: LiteShot finds the 3 faces in the team strip ({heads.Count})");
            using var teamBlurred = (Bitmap)team.Clone();
            using (var g = Graphics.FromImage(teamBlurred))
                foreach (var o in heads) PersonalInfo.BlurFor(new Redaction(o, true)).Draw(g, team);
            team.Save(Path.Combine(dir, "hero-team.png"), ImageFormat.Png);
            teamBlurred.Save(Path.Combine(dir, "hero-team-blurred.png"), ImageFormat.Png);
        }
        finally
        {
            foreach (var p in photos.Values) p.Dispose();
        }
    }

    /// <summary>A 1620 × 942 call: the speaker large, four tiles beside, the people list under them, controls below.</summary>
    static Bitmap Draw(Dictionary<string, Bitmap> photos, Dictionary<string, Rectangle> faceIn)
    {
        var bmp = new Bitmap(1620, 942, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(28, 29, 33));
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        using var title = new Font("Segoe UI Semibold", 25, GraphicsUnit.Pixel);
        using var text = new Font("Segoe UI", 22, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 19, GraphicsUnit.Pixel);
        using var label = new Font("Segoe UI Semibold", 18, GraphicsUnit.Pixel);
        using var ink = new SolidBrush(Color.FromArgb(236, 238, 242));
        using var dim = new SolidBrush(Color.FromArgb(160, 164, 172));
        using var red = new SolidBrush(Color.FromArgb(234, 67, 53));

        // Top bar.
        g.DrawString("Weekly design review", title, ink, 32, 22);
        float tw = g.MeasureString("Weekly design review", title).Width;
        g.DrawString("·  00:42:18", small, dim, 32 + tw + 6, 27);
        g.FillEllipse(red, 1382, 33, 13, 13);
        g.DrawString("Recording", small, dim, 1402, 27);
        using (var pen = new Pen(Color.FromArgb(200, 204, 212), 2f))
        {
            g.DrawEllipse(pen, 1530, 27, 12, 12);
            g.DrawArc(pen, 1524, 41, 24, 18, 180, 180);
        }
        g.DrawString("6", small, dim, 1556, 27);

        // The speaker, and four tiles.
        var speaker = new RectangleF(24, 78, 1011, 747);
        Tile(g, photos["hannah"], faceIn["hannah"], speaker, 0.29f, 12);
        using (var ring = new Pen(Color.FromArgb(84, 146, 255), 3f)) using (var path = Round(speaker, 12)) g.DrawPath(ring, path);
        NameTag(g, People[0].Name, false, speaker, label);
        var tiles = new[] { new RectangleF(1060, 78, 260, 195), new RectangleF(1336, 78, 260, 195), new RectangleF(1060, 288, 260, 195), new RectangleF(1336, 288, 260, 195) };
        for (int i = 0; i < 4; i++)
        {
            var p = People[i + 1];
            Tile(g, photos[p.File], faceIn[p.File], tiles[i], 0.34f, 10);
            NameTag(g, p.Name, p.Muted, tiles[i], label);
        }

        // Who's in the call.
        g.DrawString("In this call", text, ink, 1060, 506);
        g.DrawString("·  6", text, dim, 1060 + g.MeasureString("In this call", text).Width + 4, 506);
        for (int i = 0; i < People.Length; i++)
        {
            var p = People[i];
            var avatar = new RectangleF(1062, 556 + i * 47, 36, 36);
            if (p.File != "") Avatar(g, photos[p.File], faceIn[p.File], avatar);
            else Initials(g, "EV", avatar);
            g.DrawString(i == 0 ? p.Name + " (presenting)" : p.Name, text, i == 0 ? ink : dim, 1118, avatar.Y + 3);
            if (p.Muted) MicOff(g, new PointF(1572, avatar.Y + 18));
        }

        // Controls.
        using var control = new SolidBrush(Color.FromArgb(52, 54, 60));
        using var glyph = new Pen(Color.FromArgb(232, 234, 238), 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float cx = 573, cy = 884;
        for (int i = 0; i < 5; i++)
        {
            var c = new RectangleF(cx + i * 80 - 32, cy - 32, 64, 64);
            g.FillEllipse(control, c);
            Glyph(g, glyph, i, new PointF(c.X + 32, c.Y + 32));
        }
        using (var leave = Round(new RectangleF(950, 852, 128, 64), 32)) g.FillPath(red, leave);
        using (var white = new SolidBrush(Color.White))
        {
            var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("Leave", text, white, new RectangleF(950, 852, 128, 64), fmt);
        }
        return bmp;
    }

    /// <summary>312 × 96, on the KPI card's gray: three round avatars with a white ring, as the hero mock-up shows them.</summary>
    static Bitmap TeamStrip(Dictionary<string, Bitmap> photos, Dictionary<string, Rectangle> faceIn)
    {
        var bmp = new Bitmap(312, 96, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(245, 246, 250));
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var ring = new SolidBrush(Color.White);
        string[] who = { "maya", "daniel", "priya" };
        for (int i = 0; i < who.Length; i++)
        {
            var c = new RectangleF(6 + i * 104, 4, 88, 88);
            g.FillEllipse(ring, c);
            Avatar(g, photos[who[i]], faceIn[who[i]], RectangleF.Inflate(c, -4, -4));
        }
        return bmp;
    }

    /// <summary>Fills <paramref name="tile"/> with the photo, scaled so the face takes <paramref name="share"/> of its height and centered on it.</summary>
    static void Tile(Graphics g, Bitmap photo, Rectangle face, RectangleF tile, float share, float radius)
    {
        float scale = Math.Max(tile.Height * share / face.Height, Math.Max(tile.Width / photo.Width, tile.Height / photo.Height));
        float w = tile.Width / scale, h = tile.Height / scale;
        float x = Math.Clamp(face.X + face.Width / 2f - w / 2, 0, photo.Width - w);
        float y = Math.Clamp(face.Y + face.Height / 2f - h * 0.42f, 0, photo.Height - h);
        var state = g.Save();
        using (var clip = Round(tile, radius)) g.SetClip(clip);
        g.DrawImage(photo, tile, new RectangleF(x, y, w, h), GraphicsUnit.Pixel);
        g.Restore(state);
    }

    static void Avatar(Graphics g, Bitmap photo, Rectangle face, RectangleF r)
    {
        float side = face.Height * 1.25f;
        var src = new RectangleF(face.X + face.Width / 2f - side / 2, face.Y + face.Height / 2f - side / 2, side, side);
        var state = g.Save();
        using (var clip = new GraphicsPath()) { clip.AddEllipse(r); g.SetClip(clip); }
        g.DrawImage(photo, r, src, GraphicsUnit.Pixel);
        g.Restore(state);
    }

    static void Initials(Graphics g, string initials, RectangleF r)
    {
        using var fill = new SolidBrush(Color.FromArgb(120, 98, 200));
        g.FillEllipse(fill, r);
        using var f = new Font("Segoe UI Semibold", 14, GraphicsUnit.Pixel);
        using var white = new SolidBrush(Color.White);
        g.DrawString(initials, f, white, r, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
    }

    static void NameTag(Graphics g, string name, bool muted, RectangleF tile, Font font)
    {
        float w = g.MeasureString(name, font).Width + (muted ? 50 : 26);
        var tag = new RectangleF(tile.X + 10, tile.Bottom - 44, w, 34);
        using (var bg = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) using (var p = Round(tag, 17)) g.FillPath(bg, p);
        float x = tag.X + 13;
        if (muted) { MicOff(g, new PointF(x + 8, tag.Y + 17)); x += 24; }
        using var white = new SolidBrush(Color.White);
        g.DrawString(name, font, white, x, tag.Y + 6);
    }

    static void MicOff(Graphics g, PointF c)
    {
        using var pen = new Pen(Color.FromArgb(240, 90, 80), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using (var body = Round(new RectangleF(c.X - 4, c.Y - 9, 8, 12), 4)) g.DrawPath(pen, body);
        g.DrawArc(pen, c.X - 7, c.Y - 4, 14, 10, 0, 180);
        g.DrawLine(pen, c.X, c.Y + 6, c.X, c.Y + 9);
        g.DrawLine(pen, c.X - 8, c.Y - 9, c.X + 8, c.Y + 8);
    }

    /// <summary>Microphone, camera, share screen, raise hand, more.</summary>
    static void Glyph(Graphics g, Pen pen, int which, PointF c)
    {
        switch (which)
        {
            case 0:
                using (var body = Round(new RectangleF(c.X - 5, c.Y - 12, 10, 16), 5)) g.DrawPath(pen, body);
                g.DrawArc(pen, c.X - 9, c.Y - 6, 18, 14, 0, 180);
                g.DrawLine(pen, c.X, c.Y + 8, c.X, c.Y + 12);
                break;
            case 1:
                using (var body = Round(new RectangleF(c.X - 13, c.Y - 8, 18, 16), 3)) g.DrawPath(pen, body);
                g.DrawPolygon(pen, new[] { new PointF(c.X + 7, c.Y - 2), new PointF(c.X + 13, c.Y - 6), new PointF(c.X + 13, c.Y + 6), new PointF(c.X + 7, c.Y + 2) });
                break;
            case 2:
                using (var body = Round(new RectangleF(c.X - 13, c.Y - 9, 26, 18), 3)) g.DrawPath(pen, body);
                g.DrawLine(pen, c.X, c.Y + 4, c.X, c.Y - 4);
                g.DrawLines(pen, new[] { new PointF(c.X - 4, c.Y), new PointF(c.X, c.Y - 4), new PointF(c.X + 4, c.Y) });
                break;
            case 3:
                for (int f = 0; f < 4; f++) g.DrawLine(pen, c.X - 7 + f * 4.5f, c.Y + 2, c.X - 7 + f * 4.5f, c.Y - 9 + Math.Abs(f - 1.5f) * 2);
                g.DrawArc(pen, c.X - 9, c.Y - 4, 18, 16, 0, 180);
                break;
            default:
                using (var dot = new SolidBrush(pen.Color)) for (int d = -1; d <= 1; d++) g.FillEllipse(dot, c.X + d * 8 - 2.2f, c.Y - 2.2f, 4.4f, 4.4f);
                break;
        }
    }

    static GraphicsPath Round(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
