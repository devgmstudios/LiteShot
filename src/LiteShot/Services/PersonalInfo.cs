using System.Text;
using System.Text.RegularExpressions;
using LiteShot.Overlay;

namespace LiteShot;

/// <summary>Something "Hide personal info" will blur: a stretch of text, or a face (blurred as an oval).</summary>
internal readonly record struct Redaction(Rectangle Area, bool Face);

/// <summary>One scan's findings, the OCR lines they came from, and the error if faces couldn't be looked for.</summary>
internal sealed record PrivacyScan(List<Redaction> Found, List<List<OcrWord>> Lines, Exception? FaceError);

/// <summary>
/// Finds personal details in a capture, all on this PC: names (<see cref="NameFinder"/>, from the words and from the
/// layout), email addresses, phone numbers, card and social security numbers, the user's own keywords — read with the
/// OCR built into Windows — and
/// faces, found by <see cref="FaceFinder"/>.
/// </summary>
internal static class PersonalInfo
{
    // The part after the @ may hold an underscore: no address does, but OCR puts one in when an underline touches a letter.
    static readonly Regex Email = new(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)*\.[A-Za-z]{2,}", RegexOptions.Compiled);
    // One word that is an address still being typed ("daniel.reyes@ex", "maya@"): at least two letters or digits before
    // the @, so an @mention isn't one.
    static readonly Regex PartialEmail = new(@"^(?=(?:[^@]*[A-Za-z0-9]){2})[A-Za-z0-9._%+-]+@[A-Za-z0-9._-]*[,;:]?$", RegexOptions.Compiled);
    // An address at one of the big mail services whose @ OCR garbled ("lee.wong0gmail.com", "lee.wongßgmail.com",
    // "lee.wong(ögmail.com"): at least three characters, then at most two of anything, then the service's name. Checked
    // on the word as Mangled() rewrites it, so OCR's usual mix-ups (l, I and 1; o, 0 and Q; i and j) don't matter.
    static readonly Regex MailService = new(@"[a-z0-9._%+-]{3}.{0,2}?(?:gmai|googlemai|out[li]ook|hotmai|yahoo|ymai|ao[li][.,]?c|ic[li]oud|proton|gmx[.,]|yandex|[li]ive[.,]c|msn[.,]c)", RegexOptions.Compiled);
    // Not inside a longer run of digit groups (a card number), so the boundaries also refuse "digit, space, digit".
    static readonly Regex Phone = new(@"(?<![\w-]|\d\s)(?:\+?\d{1,3}[\s.-]?)?(?:\(\d{2,4}\)|\d{2,4})[\s.-]\d{3,4}[\s.-]\d{3,4}(?![\w-]|\s\d)", RegexOptions.Compiled);
    static readonly Regex Ssn = new(@"(?<!\d)\d{3}-\d{2}-\d{4}(?!\d)", RegexOptions.Compiled);
    static readonly Regex CardLike = new(@"(?<!\d)(?:\d[ -]?){12,18}\d(?!\d)", RegexOptions.Compiled);

    public static async Task<List<Redaction>> FindAsync(Bitmap image, IReadOnlyList<string> keywords, bool faces) =>
        (await ScanAsync(image, keywords, faces).ConfigureAwait(false)).Found;

    /// <summary>
    /// What <see cref="FindAsync"/> finds, with the lines OCR read and why faces couldn't be looked for, if they
    /// couldn't. Screen recording needs both: which lines it checked, and never to take a failed face scan for "no faces".
    /// </summary>
    public static async Task<PrivacyScan> ScanAsync(Bitmap image, IReadOnlyList<string> keywords, bool faces)
    {
        var found = new List<Redaction>();
        Exception? faceError = null;
        // YuNet looks for faces while OCR reads the text (FaceFinder copies the pixels first). Windows' own face detector,
        // the fallback, reads the image as it goes, so it waits for OCR.
        var faceSearch = faces && FaceFinder.UsingYuNet ? FaceFinder.FindAsync(image) : null;
        var lines = await OcrService.RecognizeWordsAsync(image).ConfigureAwait(false);
        var look = SecondLook.Of(image, lines);
        void Add(IReadOnlyList<OcrWord> line, int start, int count)
        {
            var cover = NameFinder.Cover(line, start, count, image.Size);
            if (cover.IsEmpty) return;
            // An address is one unbroken run of characters: blur all of it, also where OCR read it in pieces or only partly.
            if (IsAddress(line.Skip(start).Take(count).Select(w => w.Text)))
            {
                var words = line.Skip(start).Take(count).Select(w => w.Bounds).Aggregate(RectangleF.Union);
                cover = Rectangle.Union(cover, NameFinder.Cover(new[] { new OcrWord("", look.RunAround(words)) }, 0, 1, image.Size));
            }
            found.Add(new Redaction(cover, false));
        }
        void Check(IReadOnlyList<OcrWord> line, Func<int, int, bool> keep)
        {
            foreach (var (start, count) in FindInLine(line.Select(w => w.Text).ToList(), keywords).Concat(SplitAddresses(line)))
                if (keep(start, count)) Add(line, start, count);
        }
        foreach (var line in lines) Check(line, (_, _) => true);
        // Names that only the page's layout gives away: a "Name" column, the rest of a list of people.
        foreach (var (line, start, count) in NameFinder.FromLayout(lines)) Add(lines[line], start, count);
        // Card numbers the text wraps onto the next line ("… is 4242 4242" / "4242 4242, expiring …").
        foreach (var (line, start, count) in WrappedCards(lines)) Add(lines[line], start, count);

        // Text OCR passed over in the rows it read, read again (SecondLook) and checked with the rest of its row. Only
        // what takes a newly read word counts: the rest of the row was checked above.
        // Each reading of an area on its own, as it reads at one size.
        var unread = look.Unread();
        var readings = await look.ReadAgainAsync(unread).ConfigureAwait(false);
        Looked?.Invoke(readings.Select(r => (unread[r.Area].Area, r.Words)).ToList());
        var firstRead = lines.SelectMany(l => l).ToList();
        foreach (var (area, words) in readings)
        {
            var row = look.Rows[unread[area].Row];
            // New is what no word OCR read anywhere covers: an area can reach into the row below or above it.
            var fresh = words.Where(w => !firstRead.Any(r => Overlap(r.Bounds, w.Bounds) > 0.5f * w.Bounds.Width * w.Bounds.Height)).ToList();
            if (fresh.Count == 0) continue;
            var merged = row.Words.Concat(fresh).OrderBy(w => w.Bounds.X).ToList();
            // Only the phrase the new words are in: the words that run on from them with no more than a space between.
            // A column or a toolbar further along the row is something else.
            bool Near(OcrWord a, OcrWord b) => b.Bounds.Left - a.Bounds.Right < 0.8f * Math.Max(a.Bounds.Height, b.Bounds.Height);
            int lo = merged.FindIndex(fresh.Contains), hi = merged.FindLastIndex(fresh.Contains);
            while (lo > 0 && Near(merged[lo - 1], merged[lo])) lo--;
            while (hi + 1 < merged.Count && Near(merged[hi], merged[hi + 1])) hi++;
            merged = merged.GetRange(lo, hi - lo + 1);
            var isNew = merged.Select(w => fresh.Contains(w)).ToArray();
            // A name that is one newly read word alone is too often a label read wrong ("Live" as "Liv."): from the second
            // look a name takes two words. Addresses, numbers and the user's own words count as one.
            bool LoneName(int start, int count) =>
                count == 1 && NameFinder.Find(new[] { merged[start].Text }).Count > 0 && FindInLine(new[] { merged[start].Text }, keywords).Count == 1;
            Check(merged, (start, count) => isNew.Skip(start).Take(count).Any(n => n) && !LoneName(start, count));
            lines.Add(fresh);
        }
        if (faces)
        {
            try
            {
                foreach (var face in await (faceSearch ?? FaceFinder.FindAsync(image)).ConfigureAwait(false)) found.Add(new Redaction(face, true));
            }
            catch (Exception ex) { faceError = ex; /* text is still hidden; faces can be blurred with F */ }
        }
        return new PrivacyScan(Distinct(found), lines, faceError);
    }

    /// <summary>Word spans in one OCR line that hold personal details. Spans may overlap; callers merge the areas.</summary>
    public static List<(int Start, int Count)> FindInLine(IReadOnlyList<string> words, IReadOnlyList<string> keywords)
    {
        var spans = new List<(int Start, int Count)>(NameFinder.Find(words));
        if (words.Count == 0) return spans;

        // Join the words with single spaces, remembering where each starts, so a pattern can run across words.
        var text = new StringBuilder();
        var starts = new int[words.Count];
        for (int i = 0; i < words.Count; i++)
        {
            if (i > 0) text.Append(' ');
            starts[i] = text.Length;
            text.Append(words[i]);
        }
        string line = text.ToString();
        void Add(int index, int length)
        {
            int first = WordAt(starts, index), last = WordAt(starts, index + length - 1);
            spans.Add((first, last - first + 1));
        }

        foreach (Match m in Email.Matches(line)) Add(m.Index, m.Length);
        // Half typed: a screen recording catches an address before its end is on screen, and so can a screenshot.
        for (int i = 0; i < words.Count; i++) if (PartialEmail.IsMatch(words[i]) || MailService.IsMatch(Mangled(words[i]))) spans.Add((i, 1));
        foreach (Match m in Phone.Matches(line)) if (Digits(m.Value) is >= 7 and <= 15) Add(m.Index, m.Length);
        foreach (Match m in Ssn.Matches(line)) Add(m.Index, m.Length);
        foreach (Match m in CardLike.Matches(line)) if (Luhn(m.Value)) Add(m.Index, m.Length);
        foreach (var raw in keywords)
        {
            string k = raw.Trim();
            if (k.Length < 2) continue;
            for (int at = line.IndexOf(k, StringComparison.OrdinalIgnoreCase); at >= 0; at = line.IndexOf(k, at + k.Length, StringComparison.OrdinalIgnoreCase))
                Add(at, k.Length);
        }
        return spans;
    }

    /// <summary>Test hook: each reading the second look made, with the area it read.</summary>
    internal static Action<List<(Rectangle Area, List<OcrWord> Words)>>? Looked;

    static float Overlap(RectangleF a, RectangleF b)
    {
        var i = RectangleF.Intersect(a, b);
        return i.IsEmpty ? 0 : i.Width * i.Height;
    }

    /// <summary>Whether these words, run together, are an email address or the start of one.</summary>
    static bool IsAddress(IEnumerable<string> words)
    {
        string s = string.Concat(words);
        return s.Contains('@') && (Email.IsMatch(s) || PartialEmail.IsMatch(s)) || MailService.IsMatch(Mangled(s));
    }

    /// <summary>A word as <see cref="MailService"/> reads it: lower case, with 0 and Q as o, 1 as l and j as i.</summary>
    static string Mangled(string word) =>
        string.Create(word.Length, word, (span, w) =>
        {
            for (int i = 0; i < w.Length; i++)
                span[i] = char.ToLowerInvariant(w[i]) switch { '0' or 'q' => 'o', '1' => 'l', 'j' => 'i', var c => c };
        });

    /// <summary>
    /// Email addresses OCR read in pieces ("maria.kowalska1" "6@example.com", "lee" "@example.com"): words that nearly
    /// touch, closer than a space between words, run together and checked again. Returns the word spans that make one.
    /// </summary>
    internal static List<(int Start, int Count)> SplitAddresses(IReadOnlyList<OcrWord> line)
    {
        var spans = new List<(int, int)>();
        for (int i = 0; i < line.Count;)
        {
            int j = i;
            while (j + 1 < line.Count && line[j + 1].Bounds.Left - line[j].Bounds.Right < 0.3f * Math.Max(line[j].Bounds.Height, line[j + 1].Bounds.Height)) j++;
            if (j > i)
            {
                var text = new StringBuilder();
                var starts = new int[j - i + 1];
                for (int k = i; k <= j; k++) { starts[k - i] = text.Length; text.Append(line[k].Text); }
                string s = text.ToString();
                void Add(int index, int length)
                {
                    int first = WordAt(starts, index), last = WordAt(starts, index + length - 1);
                    spans.Add((i + first, last - first + 1));
                }
                foreach (Match m in Email.Matches(s)) Add(m.Index, m.Length);
                // A whole address or a mail service's name, not just "x@word": OCR also puts a word next to an @mention.
                if (MailService.IsMatch(Mangled(s))) Add(0, s.Length);
            }
            i = j + 1;
        }
        return spans;
    }

    static readonly Regex DigitGroup = new(@"^\+?\d[\d-]*[.,;:]?$", RegexOptions.Compiled);

    /// <summary>
    /// Card numbers split over two lines: digit groups at the end of one line and at the start of the line just below it,
    /// in the same column, that together make 13 to 19 digits and pass the Luhn check. Returns both parts.
    /// </summary>
    internal static List<(int Line, int Start, int Count)> WrappedCards(IReadOnlyList<IReadOnlyList<OcrWord>> lines)
    {
        var found = new List<(int, int, int)>();
        static RectangleF Box(IReadOnlyList<OcrWord> line) => line.Skip(1).Aggregate(line[0].Bounds, (r, w) => RectangleF.Union(r, w.Bounds));
        for (int i = 0; i < lines.Count; i++)
        {
            var a = lines[i];
            if (a.Count == 0 || !DigitGroup.IsMatch(a[^1].Text)) continue;
            int tail = a.Count;
            while (tail > 0 && DigitGroup.IsMatch(a[tail - 1].Text)) tail--;
            var boxA = Box(a);
            float h = Math.Max(1, boxA.Height);
            // The next line down in the same column: starts below this one, within two line heights, overlapping it sideways.
            int next = -1;
            float best = float.MaxValue;
            for (int j = 0; j < lines.Count; j++)
            {
                if (j == i || lines[j].Count == 0) continue;
                var boxB = Box(lines[j]);
                float gap = boxB.Top - boxA.Bottom;
                if (boxB.Top <= boxA.Top + h * 0.5f || gap > h * 1.5f) continue;
                if (boxB.Left >= boxA.Right || boxB.Right <= boxA.Left || Math.Abs(boxB.Left - boxA.Left) > h * 1.5f) continue;
                if (gap < best) { best = gap; next = j; }
            }
            if (next < 0) continue;
            var b = lines[next];
            int head = 0;
            while (head < b.Count && DigitGroup.IsMatch(b[head].Text)) head++;
            if (head == 0) continue;
            string digits = string.Concat(a.Skip(tail).Concat(b.Take(head)).SelectMany(w => w.Text.Where(char.IsDigit)));
            string first = string.Concat(a.Skip(tail).SelectMany(w => w.Text.Where(char.IsDigit)));
            // Only if it takes both lines to make a card number: one already complete on its own line is found there.
            if (digits.Length is < 13 or > 19 || first.Length >= 13 || !Luhn(digits)) continue;
            found.Add((i, tail, a.Count - tail));
            found.Add((next, 0, head));
        }
        return found;
    }

    /// <summary>Finds personal details in <paramref name="image"/> and blurs them in place (for captures that skip the editor).</summary>
    public static async Task<int> BlurAsync(Bitmap image, IReadOnlyList<string> keywords)
    {
        var found = await FindAsync(image, keywords, faces: true).ConfigureAwait(false);
        if (found.Count == 0) return 0;
        using var source = image.Clone(new Rectangle(Point.Empty, image.Size), image.PixelFormat);
        using var g = Graphics.FromImage(image);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        foreach (var r in found) BlurFor(r).Draw(g, source);
        return found.Count;
    }

    /// <summary>The blur for one finding: about a block per letter for text, an oval of Shield blur for a face.</summary>
    public static BlurShape BlurFor(Redaction r) => r.Face
        ? new BlurShape { A = r.Area.Location, B = new PointF(r.Area.Right, r.Area.Bottom), Oval = true, Size = Core.ShieldBlur.DefaultStrength, Auto = true }
        : new BlurShape { A = r.Area.Location, B = new PointF(r.Area.Right, r.Area.Bottom), Size = Math.Max(3, r.Area.Height * 0.32f), Auto = true };

    static int WordAt(int[] starts, int index)
    {
        int i = Array.BinarySearch(starts, index);
        return i >= 0 ? i : Math.Max(0, ~i - 1);
    }

    static int Digits(string s) => s.Count(char.IsDigit);

    static bool Luhn(string s)
    {
        var digits = s.Where(char.IsDigit).Select(c => c - '0').ToArray();
        if (digits.Length is < 13 or > 19) return false;
        int sum = 0;
        for (int i = 0; i < digits.Length; i++)
        {
            int d = digits[digits.Length - 1 - i];
            if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
        }
        return sum % 10 == 0;
    }

    /// <summary>Drops findings that sit inside another one (a name inside a keyword match, say).</summary>
    static List<Redaction> Distinct(List<Redaction> all)
    {
        var kept = new List<Redaction>();
        foreach (var r in all.OrderByDescending(x => x.Area.Width * x.Area.Height))
        {
            bool inside = kept.Any(k => k.Face == r.Face && Rectangle.Intersect(k.Area, r.Area) is var i
                && i.Width * i.Height >= 0.85 * r.Area.Width * r.Area.Height);
            if (!inside) kept.Add(r);
        }
        return kept;
    }
}
