using OpenCvSharp;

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
        if (!File.Exists(videoPath)) throw new FileNotFoundException("找不到视频文件：" + videoPath);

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
                    log?.Invoke("视频路径包含特殊字符，正在复制到临时目录后识别…");
                    try
                    {
                        File.Copy(videoPath, decodePath);
                    }
                    catch (Exception copyError)
                    {
                        throw new InvalidOperationException("无法打开视频文件：" + videoPath, copyError);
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
        using var capture = new VideoCapture(videoPath);
        if (!capture.IsOpened())
            throw new InvalidOperationException("无法打开视频文件（格式不受支持或文件已损坏）：" + videoPath);
        var fps = capture.Fps;
        if (fps <= 1 || fps > 240) fps = 30;
        var width = capture.FrameWidth;
        var height = capture.FrameHeight;
        if (width < 320 || height < 180) throw new InvalidOperationException("视频分辨率过低，无法识别按键。");

        var grid = MeasureKeyGrid(videoPath, width, height) ?? DefaultKeyGrid(width, height);
        var rowYs = Enumerable.Range(0, grid.Xs.Length / 7).Select(row => grid.Ys[row * 7]);
        log?.Invoke($"视觉扒谱：{width}x{height} @ {fps:F1}fps，" +
                    $"{grid.Xs.Length / 7} 排 {grid.Xs.Length} 键，键位{(grid.Measured ? "自动识别" : "默认模板")}" +
                    $"（行 {string.Join("/", rowYs)}，采样半径 {grid.PatchHalfX}），逐帧检测高亮…");

        var times = new List<double>();
        var means = new List<double[]>();
        var deviations = new List<double[]>();
        using var frame = new Mat();
        using var grayFrame = new Mat();
        var frameIndex = 0;
        byte[]? grayPixels = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!capture.Read(frame) || frame.Empty()) break;
            Cv2.CvtColor(frame, grayFrame, ColorConversionCodes.BGR2GRAY);
            var totalBytes = (int)grayFrame.Total();
            if (grayPixels is null || grayPixels.Length != totalBytes) grayPixels = new byte[totalBytes];
            System.Runtime.InteropServices.Marshal.Copy(grayFrame.Data, grayPixels, 0, totalBytes);
            var frameMeans = new double[grid.Xs.Length];
            var frameDeviations = new double[grid.Xs.Length];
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
            }
            times.Add(frameIndex / fps);
            means.Add(frameMeans);
            deviations.Add(frameDeviations);
            frameIndex++;
            if (frameIndex % 300 == 0)
            {
                log?.Invoke($"已分析 {frameIndex / fps:F0} 秒…");
            }
        }

        var duration = times.Count == 0 ? 0 : times[^1];
        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations, grid.Pitches);
        log?.Invoke($"按键识别完成：{notes.Count} 个音符。");
        if (notes.Count == 0)
        {
            throw new InvalidOperationException("没有识别到按键高亮。请确认视频是全屏原琴演奏画面（两排或三排键，1080p 效果最佳）。");
        }

        var appliedShift = 0.0;
        var alignmentScore = 0.0;
        if (!string.IsNullOrWhiteSpace(audioPath) && File.Exists(audioPath))
        {
            try
            {
                log?.Invoke("正在用音频校准画面与声音的时间差…");
                var samples = NativeAudioTools.DecodeToMono22050Async(audioPath, cancellationToken)
                    .GetAwaiter().GetResult();
                (appliedShift, alignmentScore) = VisualAudioAlignment.EstimateShift(samples, notes, AlignmentShifts);
                if (appliedShift != 0)
                {
                    notes = VisualKeyTranscription.ShiftNotes(notes, appliedShift);
                }
                log?.Invoke($"音频校准：时移 {appliedShift:F3}s，音高确认率 {alignmentScore:P0}。");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log?.Invoke("音频校准失败（不影响结果）：" + ex.Message);
            }
        }

        return new Result(notes, duration, appliedShift, alignmentScore);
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
    /// fifty pixels apart, so a few frames are probed for the 7x3 grid of bright key faces
    /// and the template is only used when no frame yields a clean grid.
    /// </summary>
    private static KeyGrid? MeasureKeyGrid(string videoPath, int width, int height)
    {
        using var probe = new VideoCapture(videoPath);
        if (!probe.IsOpened()) return null;
        var frameCount = probe.FrameCount;
        var positions = frameCount > 30 ? new[] { 0.0, 0.15, 0.4, 0.7, 0.95 } : new[] { 0.0 };
        foreach (var fraction in positions)
        {
            if (fraction > 0) probe.PosFrames = (int)(frameCount * fraction);
            using var frame = new Mat();
            if (!probe.Read(frame) || frame.Empty()) continue;
            using var gray = new Mat();
            Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);
            // Key faces are the brightest thing in the lower half, but how bright depends
            // on the recording, so a ladder of thresholds is tried from strict to loose.
            foreach (var threshold in KeyThresholds)
            {
                var grid = FindKeyGrid(gray, threshold);
                if (grid is not null) return grid;
            }
        }
        return null;
    }

    private static readonly int[] KeyThresholds = { 235, 220, 205, 190, 175 };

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
