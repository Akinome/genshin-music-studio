using OpenCvSharp;
using System.Diagnostics;
using System.Text;

namespace GenshinMusicStudio_WinUI.Services;

/// <summary>
/// Transcribes a Genshin performance video by watching the 14 or 21 on-screen keys.
/// The keyboard sits at a slightly different place in every recording, so the grid is
/// measured from the frame itself and only falls back to the 1080p template when that
/// measurement fails.
/// </summary>
public static class VisualTranscriptionService
{
    private static readonly double[] KeyCentersX1080P = { 458, 625, 792, 959, 1127, 1294, 1461 };
    private static readonly double[] KeyCentersY1080P = { 670, 800, 930 };
    private const int PatchHalf1080P = 20;
    private static readonly double[] AlignmentShifts = { 0, 0.067, 0.133, 0.2, 0.267, 0.333 };

    public sealed record Result(List<NativeNote> Notes, double Duration, double AppliedShift, double AlignmentScore);

    /// <summary>Where the visible keys sit in frame pixels and which MIDI pitch each key plays.</summary>
    public sealed record KeyGrid(int[] Xs, int[] Ys, int[] Pitches, int PatchHalfX, int PatchHalfY, bool Measured);

    public static async Task<Result> TranscribeAsync(string videoPath, string? audioPath, Action<string>? log,
        CancellationToken cancellationToken)
    {
        return await Task.Run(() => Transcribe(videoPath, audioPath, log, cancellationToken), cancellationToken);
    }

    private static Result Transcribe(string videoPath, string? audioPath, Action<string>? log,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(videoPath)) throw new FileNotFoundException(L10n.F("vis.videoNotFound", videoPath));

        // OpenCvSharp marshals the file name through the ANSI code page, so paths holding
        // characters outside it (Japanese kana, emoji, ...) never open. When the direct open
        // fails, decode from an ASCII working copy instead.
        string? tempDirectory = null;
        try
        {
            var decodePath = videoPath;
            using (var probe = new VideoCapture(videoPath))
            {
                if (!probe.IsOpened())
                {
                    tempDirectory = Path.Combine(Path.GetTempPath(),
                        "genshin-visual-" + Guid.NewGuid().ToString("n")[..8]);
                    Directory.CreateDirectory(tempDirectory);
                    decodePath = Path.Combine(tempDirectory, "source" + AsciiExtension(videoPath));
                    log?.Invoke(L10n.T("vis.copyTemp"));
                    try
                    {
                        File.Copy(videoPath, decodePath);
                    }
                    catch (Exception copyError)
                    {
                        throw new InvalidOperationException(L10n.F("vis.cannotOpenVideo", videoPath), copyError);
                    }
                }
            }

            return TranscribeFrames(decodePath, audioPath, log, cancellationToken);
        }
        finally
        {
            if (tempDirectory is not null)
            {
                try
                {
                    Directory.Delete(tempDirectory, true);
                }
                catch (Exception)
                {
                    // Best effort: a leftover temp folder is harmless.
                }
            }
        }
    }

    private static string AsciiExtension(string videoPath)
    {
        var extension = new string(Path.GetExtension(videoPath).Where(char.IsAscii).ToArray());
        return extension.Length == 0 ? ".mp4" : extension;
    }

    private static Result TranscribeFrames(string videoPath, string? audioPath, Action<string>? log,
        CancellationToken cancellationToken)
    {
        double fps;
        int width;
        int height;
        using (var probe = new VideoCapture(videoPath))
        {
            if (!probe.IsOpened())
                throw new InvalidOperationException(L10n.F("vis.cannotOpenVideoCorrupt", videoPath));
            fps = probe.Fps;
            if (fps <= 1 || fps > 240) fps = 30;
            width = probe.FrameWidth;
            height = probe.FrameHeight;
        }
        if (width < 320 || height < 180) throw new InvalidOperationException(L10n.T("vis.resolutionTooLow"));

        var grid = MeasureKeyGrid(videoPath, width, height, log, cancellationToken) ??
                   DefaultKeyGrid(width, height);
        var rowYs = Enumerable.Range(0, grid.Xs.Length / 7).Select(row => grid.Ys[row * 7]);
        log?.Invoke(L10n.F("vis.gridInfo", width, height, fps, grid.Xs.Length / 7, grid.Xs.Length, (grid.Measured ? L10n.T("vis.gridMeasured") : L10n.T("vis.gridTemplate")), string.Join("/", rowYs), grid.PatchHalfX));

        var crop = CreateKeyCrop(width, height, grid);
        FrameStatistics? fastStatistics = null;
        try
        {
            fastStatistics = ReadFrameStatisticsWithFfmpeg(videoPath, crop, fps, grid, log,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            log?.Invoke(L10n.F("vis.ffmpegFallbackCv", ex.Message));
        }

        var statistics = fastStatistics;
        if (statistics is null)
        {
            if (NativeAudioTools.FindTool("ffmpeg") is null)
                log?.Invoke(L10n.T("vis.ffmpegMissingCv"));
            statistics = ReadFrameStatisticsWithOpenCv(videoPath, width, height, fps, grid, log,
                cancellationToken);
        }

        var times = statistics.Times;
        var means = statistics.Means;
        var deviations = statistics.Deviations;
        var duration = times.Count == 0 ? 0 : times[^1];
        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations, grid.Pitches,
            statistics.HoldBrightness);
        log?.Invoke(L10n.F("vis.detectDone", notes.Count));
        if (notes.Count == 0)
        {
            throw new InvalidOperationException(L10n.T("vis.noHighlights"));
        }

        var appliedShift = 0.0;
        var alignmentScore = 0.0;
        if (!string.IsNullOrWhiteSpace(audioPath) && File.Exists(audioPath))
        {
            try
            {
                log?.Invoke(L10n.T("vis.aligningAudio"));
                var samples = NativeAudioTools.DecodeToMono22050Async(audioPath, cancellationToken)
                    .GetAwaiter().GetResult();
                (appliedShift, alignmentScore) = VisualAudioAlignment.EstimateShift(samples, notes, AlignmentShifts);
                if (appliedShift != 0)
                {
                    notes = VisualKeyTranscription.ShiftNotes(notes, appliedShift);
                }
                log?.Invoke(L10n.F("vis.audioAligned", appliedShift, alignmentScore));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log?.Invoke(L10n.F("vis.audioAlignFailed", ex.Message));
            }
        }

        return new Result(notes, duration, appliedShift, alignmentScore);
    }

    private sealed record FrameStatistics(List<double> Times, List<double[]> Means, List<double[]> Deviations,
        List<double[]> HoldBrightness);

    private readonly record struct KeyCrop(int X, int Y, int Width, int Height);

    private static KeyCrop CreateKeyCrop(int width, int height, KeyGrid grid)
    {
        // FFmpeg's YUV420 crop requires even coordinates and dimensions. Aligning the
        // region outwards changes no key samples but prevents the output frame size from
        // being silently rounded and shifting every frame after the first.
        var left = Math.Clamp(grid.Xs.Min() - grid.PatchHalfX, 0, width - 1) & ~1;
        var top = Math.Clamp(grid.Ys.Min() - grid.PatchHalfY, 0, height - 1) & ~1;
        var right = Math.Clamp(grid.Xs.Max() + grid.PatchHalfX, left + 1, width);
        var bottom = Math.Clamp(grid.Ys.Max() + grid.PatchHalfY, top + 1, height);
        right = Math.Min(width, (right + 1) & ~1);
        bottom = Math.Min(height, (bottom + 1) & ~1);

        return new KeyCrop(left, top, right - left, bottom - top);
    }

    private static FrameStatistics? ReadFrameStatisticsWithFfmpeg(string videoPath, KeyCrop crop,
        double fps, KeyGrid grid, Action<string>? log, CancellationToken cancellationToken)
    {
        var ffmpeg = NativeAudioTools.FindTool("ffmpeg");
        if (ffmpeg is null) return null;

        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in new[]
                 {
                     "-hide_banner", "-nostdin", "-loglevel", "error", "-noautorotate",
                     "-i", videoPath,
                     "-map", "0:v:0", "-an", "-sn", "-fps_mode", "passthrough",
                     "-vf", $"crop={crop.Width}:{crop.Height}:{crop.X}:{crop.Y},format=bgr24",
                     "-pix_fmt", "bgr24",
                     "-f", "rawvideo", "pipe:1",
                 })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
            throw new InvalidOperationException(L10n.T("vis.ffmpegStartFailed"));
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        using var cancellationRegistration = cancellationToken.Register(() => NativeAudioTools.KillTree(process));

        try
        {
            var times = new List<double>();
            var means = new List<double[]>();
            var deviations = new List<double[]>();
            var holdBrightness = new List<double[]>();
            var frameBytes = checked(crop.Width * crop.Height * 3);
            var pixels = new byte[frameBytes];
            var grayPixels = new byte[crop.Width * crop.Height];
            var bluePixels = new byte[crop.Width * crop.Height];
            using var input = new BufferedStream(process.StandardOutput.BaseStream, 1 << 20);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = 0;
                while (read < frameBytes)
                {
                    var count = input.Read(pixels, read, frameBytes - read);
                    if (count == 0) break;
                    read += count;
                }
                if (read == 0) break;
                if (read != frameBytes)
                {
                    // Some FFmpeg builds truncate the final rawvideo frame while shutting
                    // down. The complete frames already read are valid, so ignore only that
                    // trailing partial frame and still verify the process exit code below.
                    break;
                }

                for (var pixel = 0; pixel < grayPixels.Length; pixel++)
                    bluePixels[pixel] = pixels[pixel * 3];
                using var bgr = new Mat(crop.Height, crop.Width, MatType.CV_8UC3);
                System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bgr.Data, frameBytes);
                using var gray = new Mat();
                Cv2.CvtColor(bgr, gray, ColorConversionCodes.BGR2GRAY);
                System.Runtime.InteropServices.Marshal.Copy(gray.Data, grayPixels, 0, grayPixels.Length);
                AddCropFrameStatistics(times, means, deviations, holdBrightness, grayPixels, bluePixels,
                    crop, fps, grid);
                if (times.Count % 300 == 0)
                    log?.Invoke(L10n.F("vis.analyzedSeconds", times.Count / fps));
            }

            process.WaitForExit();
            var error = errorTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
                throw new InvalidOperationException(L10n.F("vis.ffmpegDecodeFailed", error));
            return new FrameStatistics(times, means, deviations, holdBrightness);
        }
        catch
        {
            NativeAudioTools.KillTree(process);
            throw;
        }
    }

    private static FrameStatistics ReadFrameStatisticsWithOpenCv(string videoPath, int width, int height,
        double fps, KeyGrid grid, Action<string>? log, CancellationToken cancellationToken)
    {
        using var capture = new VideoCapture(videoPath);
        if (!capture.IsOpened())
            throw new InvalidOperationException(L10n.F("vis.cannotOpenVideoCorrupt", videoPath));
        using var frame = new Mat();
        using var grayFrame = new Mat();
        var times = new List<double>();
        var means = new List<double[]>();
        var deviations = new List<double[]>();
        var holdBrightness = new List<double[]>();
        byte[]? grayPixels = null;
        byte[]? bgrPixels = null;
        byte[]? bluePixels = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!capture.Read(frame) || frame.Empty()) break;
            Cv2.CvtColor(frame, grayFrame, ColorConversionCodes.BGR2GRAY);
            var totalBytes = (int)grayFrame.Total();
            if (grayPixels is null || grayPixels.Length != totalBytes)
            {
                grayPixels = new byte[totalBytes];
                bluePixels = new byte[totalBytes];
            }
            var bgrBytes = checked(totalBytes * 3);
            if (bgrPixels is null || bgrPixels.Length != bgrBytes) bgrPixels = new byte[bgrBytes];
            System.Runtime.InteropServices.Marshal.Copy(grayFrame.Data, grayPixels, 0, totalBytes);
            System.Runtime.InteropServices.Marshal.Copy(frame.Data, bgrPixels, 0, bgrBytes);
            for (var pixel = 0; pixel < totalBytes; pixel++)
                bluePixels![pixel] = bgrPixels[pixel * 3];
            AddFrameStatistics(times, means, deviations, holdBrightness, grayPixels, bluePixels!,
                width, height, fps, grid);
            if (times.Count % 300 == 0)
                log?.Invoke(L10n.F("vis.analyzedSeconds", times.Count / fps));
        }
        return new FrameStatistics(times, means, deviations, holdBrightness);
    }

    private static void AddFrameStatistics(List<double> times, List<double[]> means, List<double[]> deviations,
        List<double[]> holdBrightness, byte[] grayPixels, byte[] bluePixels, int width, int height,
        double fps, KeyGrid grid)
    {
        var frameMeans = new double[grid.Xs.Length];
        var frameDeviations = new double[grid.Xs.Length];
        var frameHoldBrightness = new double[grid.Xs.Length];
        for (var key = 0; key < grid.Xs.Length; key++)
        {
            var x0 = Math.Clamp(grid.Xs[key] - grid.PatchHalfX, 0, width - 1);
            var y0 = Math.Clamp(grid.Ys[key] - grid.PatchHalfY, 0, height - 1);
            var x1 = Math.Clamp(grid.Xs[key] + grid.PatchHalfX, x0 + 1, width);
            var y1 = Math.Clamp(grid.Ys[key] + grid.PatchHalfY, y0 + 1, height);
            var sum = 0.0;
            var sumSquares = 0.0;
            for (var y = y0; y < y1; y++)
            {
                var rowOffset = y * width;
                for (var x = x0; x < x1; x++)
                {
                    var luminance = (double)grayPixels[rowOffset + x];
                    sum += luminance;
                    sumSquares += luminance * luminance;
                }
            }
            var sampled = (x1 - x0) * (y1 - y0);
            var mean = sum / sampled;
            var variance = Math.Max(0, sumSquares / sampled - mean * mean);
            frameMeans[key] = mean;
            frameDeviations[key] = Math.Sqrt(variance);
            frameHoldBrightness[key] = MeasureHoldBrightness(bluePixels, width, grid.Xs[key], grid.Ys[key],
                Math.Max(grid.PatchHalfX, grid.PatchHalfY));
        }
        times.Add(times.Count / fps);
        means.Add(frameMeans);
        deviations.Add(frameDeviations);
        holdBrightness.Add(frameHoldBrightness);
    }

    private static void AddCropFrameStatistics(List<double> times, List<double[]> means,
        List<double[]> deviations, List<double[]> holdBrightness, byte[] grayPixels, byte[] bluePixels,
        KeyCrop crop, double fps, KeyGrid grid)
    {
        var frameMeans = new double[grid.Xs.Length];
        var frameDeviations = new double[grid.Xs.Length];
        var frameHoldBrightness = new double[grid.Xs.Length];
        for (var key = 0; key < grid.Xs.Length; key++)
        {
            var x0 = Math.Max(grid.Xs[key] - grid.PatchHalfX, crop.X);
            var y0 = Math.Max(grid.Ys[key] - grid.PatchHalfY, crop.Y);
            var x1 = Math.Min(grid.Xs[key] + grid.PatchHalfX, crop.X + crop.Width);
            var y1 = Math.Min(grid.Ys[key] + grid.PatchHalfY, crop.Y + crop.Height);

            var sum = 0.0;
            var sumSquares = 0.0;
            for (var y = y0; y < y1; y++)
            {
                var rowOffset = (y - crop.Y) * crop.Width;
                for (var x = x0; x < x1; x++)
                {
                    var luminance = grayPixels[rowOffset + x - crop.X];
                    sum += luminance;
                    sumSquares += luminance * luminance;
                }
            }
            var sampled = (x1 - x0) * (y1 - y0);
            var mean = sum / sampled;
            var variance = Math.Max(0, sumSquares / sampled - mean * mean);
            frameMeans[key] = mean;
            frameDeviations[key] = Math.Sqrt(variance);
            frameHoldBrightness[key] = MeasureHoldBrightness(bluePixels, crop.Width,
                grid.Xs[key] - crop.X, grid.Ys[key] - crop.Y,
                Math.Max(grid.PatchHalfX, grid.PatchHalfY));
        }
        times.Add(times.Count / fps);
        means.Add(frameMeans);
        deviations.Add(frameDeviations);
        holdBrightness.Add(frameHoldBrightness);
    }

    private static double MeasureHoldBrightness(byte[] grayPixels, int width, int centerX, int centerY,
        int patchHalf)
    {
        // The filled key body changes color while held, including after the onset flash
        // fades. Measure its blue channel instead of the short-lived white center flash.
        var innerRadius = 0;
        var outerRadius = patchHalf * 1.55;
        var innerRadiusSquared = innerRadius * innerRadius;
        var outerRadiusSquared = outerRadius * outerRadius;
        var radius = (int)Math.Ceiling(outerRadius);
        var height = grayPixels.Length / width;
        var sum = 0.0;
        var sampled = 0;
        for (var y = Math.Max(0, centerY - radius); y < Math.Min(height, centerY + radius); y++)
        {
            for (var x = Math.Max(0, centerX - radius); x < Math.Min(width, centerX + radius); x++)
            {
                var dx = x - centerX;
                var dy = y - centerY;
                var radiusSquared = dx * dx + dy * dy;
                if (radiusSquared <= innerRadiusSquared || radiusSquared > outerRadiusSquared) continue;
                sampled++;
                sum += grayPixels[y * width + x];
            }
        }
        return sampled == 0 ? 0 : sum / sampled;
    }

    /// <summary>The 1080p key template, scaled to the actual frame size.</summary>
    private static KeyGrid DefaultKeyGrid(int width, int height)
    {
        var scaleX = width / 1920.0;
        var scaleY = height / 1080.0;
        var xs = new int[Key21Layout.KeyCount];
        var ys = new int[Key21Layout.KeyCount];
        var pitches = new int[Key21Layout.KeyCount];
        for (var key = 0; key < Key21Layout.KeyCount; key++)
        {
            xs[key] = (int)Math.Round(KeyCentersX1080P[key % 7] * scaleX);
            ys[key] = (int)Math.Round(KeyCentersY1080P[key / 7] * scaleY);
            pitches[key] = VisualKeyTranscription.PitchForKey(key);
        }
        var patchHalf = Math.Max(4, (int)Math.Round(PatchHalf1080P * scaleX));
        return new KeyGrid(xs, ys, pitches, patchHalf, patchHalf, false);
    }

    /// <summary>
    /// Measures where the keys actually are. Recordings of the same instrument land up to
    /// fifty pixels apart, so a few frames in the first ten seconds are probed for the
    /// 7x2 / 7x3 grid of bright key faces and the template is only used when no frame
    /// yields a clean grid.
    /// </summary>
    private static KeyGrid? MeasureKeyGrid(string videoPath, int width, int height, Action<string>? log,
        CancellationToken cancellationToken)
    {
        using var probe = new VideoCapture(videoPath);
        if (!probe.IsOpened()) return null;
        var frameCount = probe.FrameCount;
        if (frameCount <= 0) return null;
        var fps = probe.Fps;
        if (fps <= 1 || fps > 240) fps = 30;
        var earlyFrames = new[] { 0.0, 0.5, 2.5, 5.0, 7.5, 9.5 }
            .Select(seconds => (int)Math.Min(frameCount - 1, Math.Round(seconds * fps)))
            .Distinct()
            .ToList();
        var fallbackFrames = new[] { 0.15, 0.4, 0.7, 0.95 }
            .Select(fraction => (int)Math.Min(frameCount - 1, Math.Round(frameCount * fraction)))
            .ToList();

        var candidate = MeasureKeyGridWithFfmpeg(videoPath, width, height, earlyFrames, log,
            cancellationToken);
        if (candidate is not null)
        {
            if (candidate.Grid.Xs.Length == KeyGrid21KeyCount)
                return candidate.Grid;

            // Use one exact OpenCV decode at the candidate position. This keeps the
            // original pixel mapping while avoiding the six random seeks that made AV1
            // recordings slow.
            probe.PosFrames = candidate.FrameIndex;
            using var frame = new Mat();
            if (probe.Read(frame) && !frame.Empty())
            {
                using var gray = new Mat();
                Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);
                foreach (var threshold in KeyThresholds)
                {
                    var exact = FindKeyGrid(gray, threshold);
                    if (exact is not null) return exact;
                }
            }
            return candidate.Grid;
        }

        KeyGrid? bestGrid = null;
        // If FFmpeg is unavailable, decode the early samples sequentially as well. This
        // avoids codec-specific random-seek stalls and still locks a layout immediately.
        probe.PosFrames = 0;
        var earlyFrameSet = earlyFrames.ToHashSet();
        var lastEarlyFrame = earlyFrames.Max();
        using (var frame = new Mat())
        {
            for (var frameIndex = 0; frameIndex <= lastEarlyFrame; frameIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!probe.Read(frame) || frame.Empty()) break;
                if (earlyFrameSet.Contains(frameIndex) && ScanFrame(frame)) break;
            }
        }
        if (bestGrid is null)
            ScanFrames(fallbackFrames);
        return bestGrid;

        bool ScanFrame(Mat frame)
        {
            using var gray = new Mat();
            Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);
            foreach (var threshold in KeyThresholds)
            {
                var grid = FindKeyGrid(gray, threshold);
                if (grid is null) continue;
                if (bestGrid is null || grid.Xs.Length > bestGrid.Xs.Length)
                    bestGrid = grid;
                if (bestGrid.Xs.Length == KeyGrid21KeyCount)
                    return true;
            }
            return false;
        }

        void ScanFrames(IEnumerable<int> frameIndexes)
        {
            foreach (var frameIndex in frameIndexes.Distinct())
            {
                probe.PosFrames = frameIndex;
                using var frame = new Mat();
                if (!probe.Read(frame) || frame.Empty()) continue;
                // Key faces are the brightest thing in the lower half, but how bright depends
                // on the recording, so a ladder of thresholds is tried from strict to loose.
                if (ScanFrame(frame)) return;
            }
        }
    }

    private sealed record GridCandidate(KeyGrid Grid, int FrameIndex);

    private static GridCandidate? MeasureKeyGridWithFfmpeg(string videoPath, int width, int height,
        IReadOnlyList<int> frameIndexes, Action<string>? log, CancellationToken cancellationToken)
    {
        var ffmpeg = NativeAudioTools.FindTool("ffmpeg");
        if (ffmpeg is null || frameIndexes.Count == 0) return null;

        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        var selectExpression = string.Join("+", frameIndexes.Distinct()
            .Select(index => $"eq(n,{index})"));
        foreach (var argument in new[]
                 {
                     "-hide_banner", "-nostdin", "-loglevel", "error", "-noautorotate",
                     "-t", "10", "-i", videoPath,
                     "-map", "0:v:0", "-an", "-sn", "-fps_mode", "passthrough",
                     "-vf", $"select='{selectExpression}',format=gray",
                     "-pix_fmt", "gray",
                     "-f", "rawvideo", "pipe:1",
                 })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
            throw new InvalidOperationException(L10n.T("vis.ffmpegSampleStartFailed"));
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        using var cancellationRegistration = cancellationToken.Register(() => NativeAudioTools.KillTree(process));

        try
        {
            var frameBytes = checked(width * height);
            var pixels = new byte[frameBytes];
            using var input = new BufferedStream(process.StandardOutput.BaseStream, 1 << 20);
            KeyGrid? bestGrid = null;
            var bestFrameIndex = -1;
            var sample = 0;
            var sampledFrames = frameIndexes.Distinct().ToArray();
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = 0;
                while (read < frameBytes)
                {
                    var count = input.Read(pixels, read, frameBytes - read);
                    if (count == 0) break;
                    read += count;
                }
                if (read != frameBytes) break;

                if (bestGrid?.Xs.Length != KeyGrid21KeyCount)
                {
                    using var gray = new Mat(height, width, MatType.CV_8UC1);
                    System.Runtime.InteropServices.Marshal.Copy(pixels, 0, gray.Data, frameBytes);
                    foreach (var threshold in KeyThresholds)
                    {
                        var grid = FindKeyGrid(gray, threshold);
                        if (grid is null) continue;
                        if (bestGrid is null || grid.Xs.Length > bestGrid.Xs.Length)
                        {
                            bestGrid = grid;
                            bestFrameIndex = sampledFrames[sample];
                        }
                        if (bestGrid.Xs.Length == KeyGrid21KeyCount)
                            break;
                    }
                }
                sample++;
            }

            process.WaitForExit();
            var error = errorTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
                throw new InvalidOperationException(L10n.F("vis.ffmpegSampleFailed", error));
            return bestGrid is null ? null : new GridCandidate(bestGrid, bestFrameIndex);
        }
        catch (OperationCanceledException)
        {
            NativeAudioTools.KillTree(process);
            throw;
        }
        catch (Exception ex)
        {
            NativeAudioTools.KillTree(process);
            log?.Invoke(L10n.F("vis.ffmpegSampleFallbackCv", ex.Message));
            return null;
        }
    }

    private static readonly int[] KeyThresholds = { 235, 220, 205, 190, 175 };
    private const int KeyGrid21KeyCount = Key21Layout.KeyCount;

    private static KeyGrid? FindKeyGrid(Mat gray, int threshold)
    {
        var width = gray.Width;
        var height = gray.Height;
        var bandTop = (int)(height * 0.45);
        using var band = new Mat(gray, new Rect(0, bandTop, width, height - bandTop));
        using var binary = new Mat();
        Cv2.Threshold(band, binary, threshold, 255, ThresholdTypes.Binary);
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        var components = Cv2.ConnectedComponentsWithStats(binary, labels, stats, centroids,
            PixelConnectivity.Connectivity8);

        var blobs = new List<(double X, double Y, int Area, int Size)>();
        for (var component = 1; component < components; component++)
        {
            var area = stats.At<int>(component, (int)ConnectedComponentsTypes.Area);
            var blobWidth = stats.At<int>(component, (int)ConnectedComponentsTypes.Width);
            var blobHeight = stats.At<int>(component, (int)ConnectedComponentsTypes.Height);
            if (area < 300) continue;
            if (blobWidth < width * 0.01 || blobHeight < height * 0.01) continue;
            if (blobWidth > width * 0.3 || blobHeight > (height - bandTop) * 0.45) continue;
            if (blobWidth > 3 * blobHeight || blobHeight > 3 * blobWidth) continue;
            blobs.Add((centroids.At<double>(component, 0), centroids.At<double>(component, 1) + bandTop,
                area, (blobWidth + blobHeight) / 2));
        }

        if (blobs.Count < 14) return null;
        var largestArea = blobs.Max(blob => blob.Area);
        var keys = blobs.Where(blob => blob.Area >= largestArea * 0.3).ToList();
        if (keys.Count < 14) return null;

        var keySize = Median(keys.Select(key => (double)key.Size).ToArray());
        var rows = new List<List<(double X, double Y, int Area)>>();
        foreach (var key in keys.OrderBy(key => key.Y))
        {
            if (rows.Count > 0 && key.Y - rows[^1][^1].Y <= keySize * 0.5)
            {
                rows[^1].Add((key.X, key.Y, key.Area));
            }
            else
            {
                rows.Add(new List<(double X, double Y, int Area)> { (key.X, key.Y, key.Area) });
            }
        }

        // A row is only a key row when its seven widest blobs sit at an even spacing.
        var keyRows = new List<List<(double X, double Y)>>();
        foreach (var row in rows)
        {
            if (row.Count < 7) continue;
            var picked = row.OrderByDescending(key => key.Area).Take(7).OrderBy(key => key.X).ToList();
            if (!EvenlySpaced(picked.Select(key => key.X).ToArray(), 0.2)) continue;
            keyRows.Add(picked.Select(key => (key.X, key.Y)).ToList());
        }

        if (keyRows.Count is not (2 or 3)) return null;
        if (!EvenlySpaced(keyRows.Select(row => row.Average(key => key.Y)).ToArray(), 0.25)) return null;

        // The columns have to line up across every visible row, otherwise a stray bright
        // blob has been mistaken for a key.
        var reference = keyRows[0].OrderBy(key => key.X).Select(key => key.X).ToArray();
        foreach (var row in keyRows.Skip(1))
        {
            var columns = row.OrderBy(key => key.X).Select(key => key.X).ToArray();
            for (var column = 0; column < 7; column++)
            {
                if (Math.Abs(columns[column] - reference[column]) > keySize * 0.35) return null;
            }
        }

        var ordered = keyRows.OrderBy(row => row.Average(key => key.Y)).ToList();
        var keyCount = ordered.Count * 7;
        var xs = new int[keyCount];
        var ys = new int[keyCount];
        var pitches = new int[keyCount];
        for (var row = 0; row < ordered.Count; row++)
        {
            var columns = ordered[row].OrderBy(key => key.X).ToList();
            for (var column = 0; column < 7; column++)
            {
                var keyIndex = row * 7 + column;
                xs[keyIndex] = (int)Math.Round(columns[column].X);
                ys[keyIndex] = (int)Math.Round(columns[column].Y);
                pitches[keyIndex] = VisualKeyTranscription.PitchForVisualRow(row, ordered.Count, column);
            }
        }

        // The prototype samples a 40x40 patch on a key roughly 113 px across.
        var patchHalf = (int)Math.Clamp(Math.Round(keySize * (PatchHalf1080P / 113.0)), 4, 80);
        return new KeyGrid(xs, ys, pitches, patchHalf, patchHalf, true);
    }

    private static bool EvenlySpaced(double[] values, double tolerance)
    {
        if (values.Length < 2) return false;
        var spacing = (values[^1] - values[0]) / (values.Length - 1);
        if (spacing <= 0) return false;
        for (var index = 1; index < values.Length; index++)
        {
            if (Math.Abs(values[index] - values[index - 1] - spacing) > spacing * tolerance) return false;
        }
        return true;
    }

    private static double Median(double[] values)
    {
        var sorted = (double[])values.Clone();
        Array.Sort(sorted);
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
