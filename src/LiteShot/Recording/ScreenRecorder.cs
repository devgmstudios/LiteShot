using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using LiteShot.Core;

namespace LiteShot.Recording;

internal sealed class RecordingOptions
{
    /// <summary>
    /// Hide names, emails, phone and card numbers, IP addresses and <see cref="Keywords"/>, as "Hide personal info" does: at the
    /// start. Either can be switched while recording (<see cref="ScreenRecorder.SetPrivacy"/>).
    /// </summary>
    public bool HideText { get; init; } = true;
    public bool BlurFaces { get; init; } = true;
    public IReadOnlyList<string> Keywords { get; init; } = Array.Empty<string>();
    public int Fps { get; init; } = 15;
    /// <summary>
    /// How long a frame may wait for a later keyframe to be checked. Past this it's written with what's known so far,
    /// and everything that changed since the last keyframe is blurred.
    /// </summary>
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(4);
    /// <summary>Memory for frames waiting on the detectors; when it's full, frames are skipped.</summary>
    public long MaxBufferBytes { get; init; } = 640L << 20;
    /// <summary>How far apart (in time) a keyframe's findings can still be "sticky" for a frame.</summary>
    public TimeSpan StickyWindow { get; init; } = TimeSpan.FromSeconds(8);
    /// <summary>
    /// What a keyframe finds is also hidden in the frames up to this long before it, whatever they show: an email being
    /// typed is only an email once it's finished, but its first letters shouldn't be readable either. Frames wait this
    /// much longer before they're written.
    /// </summary>
    public TimeSpan Lookahead { get; init; } = TimeSpan.FromSeconds(1.5);
    /// <summary>…and in the frames up to this long after it, also whatever they show.</summary>
    public TimeSpan Linger { get; init; } = TimeSpan.FromSeconds(1);

    public bool Private => HideText || BlurFaces;
}

/// <summary>What the detectors found in one keyframe, in its pixels. <paramref name="FacesFailed"/>: the face detector couldn't run.</summary>
/// <paramref name="Cut"/>: lines of text cut off by an edge (<see cref="CutLines"/>), blurred whatever they say.
internal sealed record Detection(List<Rectangle> Text, List<Rectangle> Faces, List<Rectangle> Lines, bool FacesFailed = false, List<CutLine>? Cut = null);

internal delegate Task<Detection> Detector(Bitmap frame);

internal sealed record RecordingResult(string Path, TimeSpan Duration, int Frames, int Skipped, int Keyframes, int FailedScans,
    TimeSpan AverageScan, int MostHidden, int BlurredWhole, int PartlyUnchecked, Size FrameSize, int Fps);

/// <summary>
/// Records a frame source to an H.264 MP4 with personal details blurred, all on this PC. Three threads:
///  • capture grabs frames at the frame rate and fingerprints them (<see cref="FrameHash"/>);
///  • whenever the detectors are free, the newest frame becomes a keyframe and is checked with the same OCR,
///    personal-info rules and face detector as screenshots (<see cref="PersonalInfo"/>, <see cref="FaceFinder"/>);
///  • the writer holds each frame back until a keyframe at or after it has been checked, blurs it as
///    <see cref="VideoPrivacy"/> decides, draws the pointer and hands it to the encoder.
/// Unblurred frames only ever exist in memory; the file gets nothing but finished frames. Text and faces can each be
/// switched off and on while recording; a switch counts from the frame captured after it. The detectors keep running
/// either way, so switching back on is covered from that moment.
/// </summary>
internal sealed class ScreenRecorder
{
    sealed class Frame
    {
        public long Index, Time, Captured;
        public required byte[] Pixels;
        public required FrameHash Hash;
        public PointerMark? Pointer;
        /// <summary>The writer has it (and blurs it in place); guarded by the recorder's lock.</summary>
        public bool Taken;
    }

    readonly IFrameSource source;
    readonly string path;
    readonly RecordingOptions options;
    readonly Detector detect;
    readonly Size size;
    readonly int frameBytes;
    /// <summary>Memory a frame waiting to be written takes: its pixels and its strip hashes.</summary>
    readonly long frameCost;
    readonly VideoPrivacy privacy;
    readonly object gate = new();
    readonly Queue<Frame> pending = new();
    readonly List<KeyFrame> keyframes = new();
    readonly Stack<byte[]> pool = new();
    readonly Stack<ulong[]> stripPool = new();
    /// <summary>From when (frame time) text and faces were hidden or not; the first is the start. Guarded by <see cref="gate"/>.</summary>
    readonly List<(long Time, bool Text, bool Faces)> switches = new();
    long origin = -1;
    int lastText, lastFaces;
    bool lastFailed, lastFacesFailed;
    readonly AutoResetEvent wake = new(false);
    readonly ManualResetEventSlim opened = new();
    readonly Stopwatch clock = new();
    readonly TaskCompletionSource<RecordingResult> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    Thread? captureThread, writerThread;
    volatile bool stopping;
    long allocated;
    bool captureDone, scanning;
    long lastScanned = -1;
    Frame? newest;
    Exception? failure;
    long nextIndex;
    int written, skipped, scans, failedScans, mostHidden, blurredWhole, partlyUnchecked;
    long scanTicks;

    /// <summary>Raised on a worker thread when what's being hidden changes or the recording ends.</summary>
    public event Action? Changed;

    public TimeSpan Elapsed => clock.Elapsed;
    /// <summary>Personal details found in the newest keyframe, of the kinds being hidden now.</summary>
    public int Hidden
    {
        get { lock (gate) return (switches[^1].Text ? lastText : 0) + (switches[^1].Faces ? lastFaces : 0); }
    }
    /// <summary>The newest keyframe couldn't be checked for what's being hidden, so frames around it are blurred whole.</summary>
    public bool ScanFailing
    {
        get { lock (gate) return (switches[^1].Text || switches[^1].Faces) && (lastFailed || (switches[^1].Faces && lastFacesFailed)); }
    }
    /// <summary>Personal details in text are being hidden now.</summary>
    public bool HideText { get { lock (gate) return switches[^1].Text; } }
    /// <summary>Faces are being blurred now.</summary>
    public bool BlurFaces { get { lock (gate) return switches[^1].Faces; } }
    public Size FrameSize => size;

    public ScreenRecorder(IFrameSource source, string path, RecordingOptions options, Detector? detector = null)
    {
        this.source = source;
        this.path = path;
        this.options = options;
        detect = detector ?? DefaultDetector(options);
        size = source.Size;
        frameBytes = size.Width * size.Height * 4;
        privacy = new VideoPrivacy(size);
        frameCost = frameBytes + privacy.StripCount * 8L;
        switches.Add((0, options.HideText, options.BlurFaces));
    }

    /// <summary>
    /// Hides text and blurs faces, or not, from the next frame captured on. Frames already captured keep what was set
    /// when they were. Callable from any thread.
    /// </summary>
    public void SetPrivacy(bool text, bool faces)
    {
        lock (gate)
        {
            if (switches[^1].Text == text && switches[^1].Faces == faces) return;
            long start = Volatile.Read(ref origin);
            long at = start < 0 ? 0 : clock.Elapsed.Ticks - start;
            // Two switches at the same moment: the later one wins.
            if (switches.Count > 1 && switches[^1].Time >= at) switches.RemoveAt(switches.Count - 1);
            switches.Add((Math.Max(at, switches[^1].Time), text, faces));
        }
        Changed?.Invoke();
    }

    /// <summary>Opens the file and starts recording. Throws if the encoder can't be set up.</summary>
    public void Start()
    {
        writerThread = new Thread(WriteLoop) { IsBackground = true, Name = "Recording writer" };
        writerThread.Start();
        opened.Wait();
        if (failure != null) throw failure;
        clock.Start();
        captureThread = new Thread(CaptureLoop) { IsBackground = true, Name = "Recording capture", Priority = ThreadPriority.AboveNormal };
        captureThread.Start();
    }

    /// <summary>Completes when the recording has ended: stopped, or failed on its own.</summary>
    public Task<RecordingResult> Completion => done.Task;

    /// <summary>Stops capturing; completes once the last frames are checked, blurred and the file is finished.</summary>
    public Task<RecordingResult> StopAsync()
    {
        stopping = true;
        wake.Set();
        return done.Task;
    }

    // ───────────────────────────── capture ─────────────────────────────

    void CaptureLoop()
    {
        TimeBeginPeriod(1);
        try
        {
            long interval = Stopwatch.Frequency / options.Fps, next = 0;
            while (!stopping && failure == null)
            {
                long now = clock.ElapsedTicks;
                if (now < next)
                {
                    Thread.Sleep(Math.Max(1, (int)((next - now) * 1000 / Stopwatch.Frequency)));
                    continue;
                }
                next = now - next > interval ? now + interval : next + interval;   // fell behind: don't try to catch up
                var pixels = Rent();
                if (pixels == null) { Interlocked.Increment(ref skipped); continue; }
                source.Grab(pixels, out var pointer);
                long elapsed = clock.Elapsed.Ticks;
                if (origin < 0) lock (gate) origin = elapsed;   // the video starts at 0 with the first frame
                ulong[]? strips;
                lock (gate) stripPool.TryPop(out strips);
                var frame = new Frame
                {
                    Index = nextIndex++,
                    Time = elapsed - origin,
                    Captured = clock.ElapsedTicks,
                    Pixels = pixels,
                    Hash = privacy.Hash(pixels, strips),
                    Pointer = pointer,
                };
                lock (gate)
                {
                    pending.Enqueue(frame);
                    newest = frame;
                }
                ScanIfIdle();
                wake.Set();
            }
        }
        catch (Exception ex) { failure ??= ex; }
        finally
        {
            TimeEndPeriod(1);
            lock (gate) captureDone = true;
            // The last stretch needs a keyframe after it, or it would all be written with only the earlier one's say-so.
            ScanIfIdle();
            wake.Set();
        }
    }

    byte[]? Rent()
    {
        lock (gate)
        {
            if (pool.Count > 0) return pool.Pop();
            if (allocated + frameCost > Math.Max(options.MaxBufferBytes, frameCost * 6L)) return null;
            allocated += frameCost;
        }
        return new byte[frameBytes];
    }

    // ───────────────────────────── detection ─────────────────────────────

    /// <summary>Makes the newest frame a keyframe, unless the detectors are busy or have already seen it.</summary>
    void ScanIfIdle()
    {
        Bitmap copy;
        long index, time;
        FrameHash hash;
        lock (gate)
        {
            if (scanning || newest == null || newest.Index <= lastScanned) return;
            lastScanned = newest.Index;
            // The writer blurs frames in place, so one it has taken can't be read any more (and needs no keyframe).
            if (newest.Taken) return;
            newest.Hash.Kept = true;
            // Nothing changed since the last keyframe: it would find the same, so reuse that instead of scanning again.
            if (keyframes.Count > 0 && keyframes[^1] is { Failed: false } last && last.Tiles.AsSpan().SequenceEqual(newest.Hash.Tiles))
            {
                var same = new KeyFrame { Index = newest.Index, Time = newest.Time, Hash = newest.Hash, Reused = true, FacesFailed = last.FacesFailed };
                same.Text.AddRange(last.Text);
                same.Cut.AddRange(last.Cut);
                same.Faces.AddRange(last.Faces);
                same.Lines.AddRange(last.Lines);
                keyframes.Add(same);
                wake.Set();
                return;
            }
            scanning = true;
            index = newest.Index;
            time = newest.Time;
            hash = newest.Hash;
            try { copy = ToBitmap(newest.Pixels); }
            catch (Exception ex)
            {
                Program.Log(ex);
                scanning = false;
                keyframes.Add(new KeyFrame { Index = index, Time = time, Hash = hash, Failed = true });
                return;
            }
        }
        Task.Run(async () =>
        {
            var started = Stopwatch.GetTimestamp();
            KeyFrame key;
            try
            {
                var found = await detect(copy).ConfigureAwait(false);
                key = new KeyFrame { Index = index, Time = time, Hash = hash, FacesFailed = found.FacesFailed };
                var bounds = new Rectangle(Point.Empty, size);
                foreach (var r in found.Text)
                {
                    int pad = Math.Max(3, (int)(r.Height * 0.15f));
                    var padded = Rectangle.Intersect(Rectangle.Inflate(r, pad, pad), bounds);
                    if (padded.Width > 1 && padded.Height > 1) key.Text.Add(padded);
                }
                if (found.Cut != null) key.Cut.AddRange(found.Cut);
                KeyFrame? previous;
                lock (gate) previous = keyframes.LastOrDefault(k => !k.Failed);
                foreach (var face in found.Faces)
                {
                    var area = Rectangle.Intersect(face, bounds);
                    if (area.Width < 2 || area.Height < 2) continue;
                    // Shield blur is random. A face that hasn't changed (or only scrolled) keeps the blur it had, so a
                    // video never shows many different blurs of one face that could be averaged back towards it.
                    var same = previous == null ? null : privacy.SameFace(hash, previous, area);
                    if (same != null) { key.Faces.Add(same); continue; }
                    var patch = BitmapPixels.Read(copy, (bgra, stride) =>
                        ShieldBlur.Render(bgra, copy.Width, copy.Height, stride, area, ShieldShape.Ellipse, ShieldBlur.DefaultStrength));
                    key.Faces.Add(new FaceCover(area, patch));
                }
                key.Lines.AddRange(found.Lines);
            }
            catch (Exception ex)
            {
                Program.Log(ex);
                key = new KeyFrame { Index = index, Time = time, Hash = hash, Failed = true };
            }
            finally { copy.Dispose(); }
            Interlocked.Add(ref scanTicks, Stopwatch.GetTimestamp() - started);
            bool tail;
            lock (gate)
            {
                keyframes.Add(key);
                scanning = false;
                scans++;
                if (key.Failed) failedScans++;
                lastText = key.Text.Count;
                lastFaces = key.Faces.Count;
                lastFailed = key.Failed;
                lastFacesFailed = key.FacesFailed;
                mostHidden = Math.Max(mostHidden, key.Hidden);
                tail = captureDone;
            }
            wake.Set();
            Changed?.Invoke();
            // While capturing, the next frame starts the next scan; after the last one, this does.
            if (tail) ScanIfIdle();
        });
    }

    Bitmap ToBitmap(byte[] pixels)
    {
        var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            int row = size.Width * 4;
            for (int y = 0; y < size.Height; y++)
            {
                Marshal.Copy(pixels, y * row, data.Scan0 + y * data.Stride, row);
                // Screen grabs leave alpha at 0; make it opaque so OCR and the face detector see the picture.
                unsafe
                {
                    byte* p = (byte*)(data.Scan0 + y * data.Stride);
                    for (int x = 3; x < row; x += 4) p[x] = 255;
                }
            }
        }
        finally { bitmap.UnlockBits(data); }
        return bitmap;
    }

    /// <summary>
    /// The default detectors: the ones screenshots use. Both always run, whatever is switched on, so switching text or
    /// faces back on mid-recording is covered from that moment.
    /// </summary>
    internal static Detector DefaultDetector(RecordingOptions o)
    {
        int logged = 0;
        return async frame =>
    {
        var text = new List<Rectangle>();
        var faces = new List<Rectangle>();
        var lines = new List<Rectangle>();
        var scan = await PersonalInfo.ScanAsync(frame, o.Keywords, faces: true).ConfigureAwait(false);
        foreach (var r in scan.Found) (r.Face ? faces : text).Add(r.Area);
        foreach (var line in scan.Lines) if (Band(line, frame.Size) is { IsEmpty: false } band) lines.Add(band);
        var cut = CutLines.Find(frame);
        // A face detector that fails mustn't pass for one that found nothing: noted, and counted while faces are blurred.
        if (scan.FaceError != null && Interlocked.Exchange(ref logged, 1) == 0) Program.Log(scan.FaceError);
        return new Detection(text, faces, lines, FacesFailed: scan.FaceError != null, Cut: cut);
    };
    }

    /// <summary>A line of text and the words that could sit either side of it: two line heights left and right.</summary>
    internal static Rectangle Band(IReadOnlyList<OcrWord> line, Size image)
    {
        if (line.Count == 0) return Rectangle.Empty;
        var r = line[0].Bounds;
        foreach (var w in line) r = RectangleF.Union(r, w.Bounds);
        float h = Math.Max(4, r.Height);
        return Rectangle.Intersect(Rectangle.Round(RectangleF.Inflate(r, h * 2, h * 0.4f)), new Rectangle(Point.Empty, image));
    }

    // ───────────────────────────── writing ─────────────────────────────

    void WriteLoop()
    {
        Mp4Writer? mp4 = null;
        try
        {
            try { mp4 = new Mp4Writer(path, size.Width, size.Height, options.Fps); }
            catch (Exception ex) { failure = ex; }
            finally { opened.Set(); }
            if (mp4 == null) return;

            var redactor = new FrameRedactor(size);
            long duration = TimeSpan.TicksPerSecond / options.Fps;
            while (true)
            {
                wake.WaitOne(100);
                while (failure == null && TryTake(out var frame, out var plan))
                {
                    redactor.Apply(frame.Pixels, plan, frame.Pointer);
                    mp4.Write(frame.Pixels, size.Width * 4, frame.Time, duration);
                    Wrote?.Invoke(frame.Index, frame.Pixels);
                    written++;
                    lock (gate)
                    {
                        pool.Push(frame.Pixels);
                        // A keyframe made from this frame keeps its strips; otherwise the next frame can have them.
                        if (!frame.Hash.Kept && frame.Hash.Strips != null) stripPool.Push(frame.Hash.Strips);
                    }
                }
                if (failure != null) break;
                lock (gate)
                    if (captureDone && pending.Count == 0 && !scanning) break;
            }
            if (failure == null && written > 0) mp4.Finish();
        }
        catch (Exception ex) { failure ??= ex; }
        finally
        {
            stopping = true;
            captureThread?.Join(2000);
            mp4?.Dispose();
            source.Dispose();
            Complete();
        }
    }

    /// <summary>Tests only: each frame written to the file, in order: its index and its pixels as the encoder got them.</summary>
    internal static Action<long, byte[]>? Wrote;

    /// <summary>Tests only: each frame's index, the keyframes it was judged against, and what was blurred.</summary>
    internal static Action<long, KeyFrame?, KeyFrame?, List<KeyFrame>, RedactionPlan>? Judged;

    /// <summary>The oldest frame, once it can be judged, and what to blur in it.</summary>
    bool TryTake(out Frame frame, out RedactionPlan plan)
    {
        frame = null!;
        plan = RedactionPlan.None;
        KeyFrame? before = null, after = null;
        List<KeyFrame> held, nearby;
        bool text, faces;
        lock (gate)
        {
            if (pending.Count == 0) return false;
            var f = pending.Peek();
            after = keyframes.FirstOrDefault(k => k.Index >= f.Index);
            // Wait for the keyframes a little ahead too: what they find is hidden in this frame already (text being typed).
            bool seenAhead = keyframes.Count > 0 && keyframes[^1].Time >= f.Time + options.Lookahead.Ticks;
            if (after == null || !seenAhead)
            {
                long waited = clock.ElapsedTicks - f.Captured;
                bool noMoreScans = captureDone && !scanning && (newest == null || lastScanned >= newest.Index);
                bool tooLong = waited > options.MaxDelay.TotalSeconds * Stopwatch.Frequency;
                bool full = pool.Count == 0 && allocated + frameCost > Math.Max(options.MaxBufferBytes, frameCost * 6L) && pending.Count > 2;
                if (!noMoreScans && !tooLong && !full) return false;
            }
            before = keyframes.LastOrDefault(k => k.Index <= f.Index);
            long window = options.StickyWindow.Ticks;
            held = keyframes.Where(k => k.Time >= f.Time - options.Linger.Ticks && k.Time <= f.Time + options.Lookahead.Ticks).ToList();
            nearby = keyframes.Where(k => Math.Abs(k.Time - f.Time) <= window).ToList();
            // Keyframes that can't matter to any later frame are dropped (keep the one before, for the frames after it).
            keyframes.RemoveAll(k => k.Time < f.Time - window && k != before);
            // What was switched on when this frame was captured.
            (_, text, faces) = switches.Last(s => s.Time <= f.Time);
            frame = pending.Dequeue();
            frame.Taken = true;
        }
        plan = privacy.Plan(frame.Hash, before, after, held, nearby, text, faces);
        Judged?.Invoke(frame.Index, before, after, held, plan);
        if (plan.Everything) blurredWhole++;
        else if (plan.Unsure.Count > 0) partlyUnchecked++;
        return true;
    }

    void Complete()
    {
        Changed?.Invoke();
        if (failure != null || written == 0)
        {
            try { File.Delete(path); } catch { /* nothing usable was written */ }
            done.TrySetException(failure ?? new InvalidOperationException("Nothing was recorded."));
            return;
        }
        var average = scans == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(scanTicks / (double)Stopwatch.Frequency / scans);
        done.TrySetResult(new RecordingResult(path, clock.Elapsed, written, skipped, scans, failedScans, average, mostHidden, blurredWhole,
            partlyUnchecked, size, options.Fps));
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")] static extern uint TimeBeginPeriod(uint ms);
    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")] static extern uint TimeEndPeriod(uint ms);
}
