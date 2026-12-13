using LiteShot.Recording;

namespace LiteShot.Harness;

/// <summary>
/// The review window's Keep, over and over: once in a while closing it after saving threw
/// "Dispose() cannot be called while doing CreateHandle()". With exceptions thrown rather than shown, the full stack
/// says where it came from.
/// </summary>
internal static partial class RecordingCheck
{
    internal static void ReviewStress(string outDir, Action<bool, string> check, string source, int rounds)
    {
        string folder = Path.Combine(outDir, "stress-kept");
        int failed = 0, kept = 0;
        for (int i = 0; i < rounds; i++)
        {
            string temp = Path.Combine(outDir, $"stress-{i}.mp4");
            File.Copy(source, temp, overwrite: true);
            (string? Path, Exception? Error)? outcome = null;
            var form = new ReviewForm(temp, folder, $"Stress_{i}", ClipSize, Fps, (p, e) => outcome = (p, e))
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-10000, -10000),
            };
            try
            {
                form.Show();
                Until(() => form.Loaded, 60);
                form.Play();
                Pump(TimeSpan.FromMilliseconds(200 + 37 * (i % 7)));
                form.AddBlur(new RectangleF(0.05f, 0.05f, 0.3f, 0.1f));
                var ranged = form.AddBlur(new RectangleF(0.1f, 0.5f, 0.2f, 0.1f));
                ranged.Start = TimeSpan.FromSeconds(1).Ticks;
                ranged.End = TimeSpan.FromSeconds(2).Ticks;
                form.Seek(TimeSpan.FromSeconds(1.5).Ticks);
                Pump(TimeSpan.FromMilliseconds(50));
                using (var shot = new Bitmap(form.Width, form.Height)) form.DrawToBitmap(shot, new Rectangle(Point.Empty, form.Size));
                form.Keep();
                if (!Until(() => outcome != null && form.IsDisposed, 60))
                {
                    failed++;
                    Console.WriteLine($"    round {i}: not closed after Keep (decided: {outcome != null}, disposed: {form.IsDisposed})");
                }
                else if (outcome?.Path is { } p && File.Exists(p)) kept++;
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"    round {i}: {ex}");
                try { form.Dispose(); } catch { /* already broken */ }
            }
        }
        check(failed == 0 && kept == rounds, $"review: Keep saves and closes the window every time ({kept} of {rounds} kept, {failed} went wrong)");
        try { Directory.Delete(folder, recursive: true); } catch { }

        static bool Until(Func<bool> done, double seconds)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (!done() && DateTime.UtcNow < until) Pump(TimeSpan.FromMilliseconds(30));
            return done();
        }
    }
}
