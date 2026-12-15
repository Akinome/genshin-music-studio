namespace GenshinMusicStudio.Core;

/// <summary>
/// Turns per-frame key-highlight measurements from a Genshin performance video
/// into note events. A pressed key briefly flashes uniform white, which drops
/// the spatial brightness deviation inside its circular button.
/// </summary>
public static class VisualKeyTranscription
{
    /// <summary>Normalized deviation drop required to treat a key as pressed.</summary>
    public const double PressThreshold = 0.5;

    /// <summary>Minimum visible brightness relative to the baseline for a usable frame.</summary>
    public const double VisibleFraction = 0.7;

    /// <summary>Fallback frame duration when the video timestamps cannot provide an interval.</summary>
    public const double FallbackFrameDuration = 1.0 / 30.0;

    /// <summary>
    /// Largest difference between the frame indices of two consecutive pressed frames that
    /// still belongs to the same highlight. A difference of two is a single dropped frame.
    /// </summary>
    public const int MaxGapFrames = 2;

    /// <summary>Converts per-key frame statistics from the standard 21-key layout into notes.</summary>
    /// <param name="times">Frame timestamps in seconds, strictly increasing.</param>
    /// <param name="meanBrightness">Per frame, per key mean brightness (frames x 21).</param>
    /// <param name="brightnessDeviation">Per frame, per key spatial brightness deviation (frames x 21).</param>
    /// <returns>Detected notes ordered by start time.</returns>
    public static List<NativeNote> DetectNotes(
        IReadOnlyList<double> times,
        IReadOnlyList<double[]> meanBrightness,
        IReadOnlyList<double[]> brightnessDeviation)
    {
        var pitches = Enumerable.Range(0, Key21Layout.KeyCount).Select(PitchForKey).ToArray();
        return DetectNotes(times, meanBrightness, brightnessDeviation, pitches);
    }

    /// <summary>Converts per-key frame statistics into notes using the supplied visual key pitches.</summary>
    /// <param name="times">Frame timestamps in seconds, strictly increasing.</param>
    /// <param name="meanBrightness">Per frame, per visible key mean brightness.</param>
    /// <param name="brightnessDeviation">Per frame, per visible key spatial brightness deviation.</param>
    /// <param name="keyPitches">MIDI pitch for each visible key, in row-major visual order.</param>
    /// <returns>Detected notes ordered by start time.</returns>
    public static List<NativeNote> DetectNotes(
        IReadOnlyList<double> times,
        IReadOnlyList<double[]> meanBrightness,
        IReadOnlyList<double[]> brightnessDeviation,
        IReadOnlyList<int> keyPitches)
    {
        return DetectNotes(times, meanBrightness, brightnessDeviation, keyPitches, null);
    }

    /// <summary>Converts per-key frame statistics and optional hold-glow measurements into notes.</summary>
    /// <param name="times">Frame timestamps in seconds, strictly increasing.</param>
    /// <param name="meanBrightness">Per frame, per visible key mean brightness.</param>
    /// <param name="brightnessDeviation">Per frame, per visible key spatial brightness deviation.</param>
    /// <param name="keyPitches">MIDI pitch for each visible key, in row-major visual order.</param>
    /// <param name="holdBrightness">Optional per-frame brightness of the glow outside each key.</param>
    /// <returns>Detected notes ordered by start time.</returns>
    public static List<NativeNote> DetectNotes(
        IReadOnlyList<double> times,
        IReadOnlyList<double[]> meanBrightness,
        IReadOnlyList<double[]> brightnessDeviation,
        IReadOnlyList<int> keyPitches,
        IReadOnlyList<double[]>? holdBrightness)
    {
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(meanBrightness);
        ArgumentNullException.ThrowIfNull(brightnessDeviation);
        ArgumentNullException.ThrowIfNull(keyPitches);
        if (times.Count != meanBrightness.Count || times.Count != brightnessDeviation.Count)
        {
            throw new ArgumentException("Frame statistics must align with timestamps.");
        }
        if (holdBrightness is not null &&
            (holdBrightness.Count != times.Count ||
             holdBrightness.Any(values => values.Length < keyPitches.Count)))
        {
            throw new ArgumentException("Hold brightness must align with timestamps and visual keys.");
        }
        if (keyPitches.Count == 0)
        {
            throw new ArgumentException("At least one visual key pitch is required.", nameof(keyPitches));
        }
        for (var frame = 0; frame < times.Count; frame++)
        {
            if (meanBrightness[frame].Length < keyPitches.Count ||
                brightnessDeviation[frame].Length < keyPitches.Count)
            {
                throw new ArgumentException("Frame statistics must contain every visual key.");
            }
        }

        var notes = new List<NativeNote>();
        if (times.Count == 0) return notes;
        var frameDuration = EstimateFrameDuration(times);

        for (var key = 0; key < keyPitches.Count; key++)
        {
            var means = new double[times.Count];
            var deviations = new double[times.Count];
            var holds = holdBrightness is null ? null : new double[times.Count];
            for (var frame = 0; frame < times.Count; frame++)
            {
                means[frame] = meanBrightness[frame][key];
                deviations[frame] = brightnessDeviation[frame][key];
                if (holds is not null) holds[frame] = holdBrightness![frame][key];
            }

            var meanBaseline = Median(means);
            var deviationBaseline = Median(deviations);
            var holdBaseline = holds is null ? 0 : Median(holds);

            var strengths = new double[times.Count];
            for (var frame = 0; frame < times.Count; frame++)
            {
                if (means[frame] > VisibleFraction * meanBaseline)
                {
                    strengths[frame] = (deviationBaseline - deviations[frame]) / Math.Max(deviationBaseline, 1.0);
                }
            }

            // Collect the pressed frames first, then split runs wherever the gap grows past
            // MaxGapFrames, so a dropped frame inside a highlight never cuts a note in two.
            var pressed = new List<int>();
            for (var frame = 0; frame < times.Count; frame++)
            {
                if (strengths[frame] > PressThreshold) pressed.Add(frame);
            }

            var index = 0;
            while (index < pressed.Count)
            {
                var runStart = pressed[index];
                var runLast = runStart;
                var runStrength = strengths[runStart];
                while (index + 1 < pressed.Count && pressed[index + 1] - pressed[index] <= MaxGapFrames)
                {
                    index++;
                    runLast = pressed[index];
                    runStrength = Math.Max(runStrength, strengths[runLast]);
                }
                index++;

                var start = times[runStart];
                // A highlighted frame remains on screen until the next frame is
                // presented. Using the release frame keeps short flashes from being
                // flattened into a fixed 0.15s note and preserves sustained holds.
                var releaseFrame = runLast + 1;
                if (holds is not null)
                {
                    // A selected key is filled with a warmer color. Its blue-channel
                    // brightness drops relative to the unfilled key face and remains low
                    // for as long as the note is held.
                    var holdThreshold = holdBaseline * 0.82;
                    while (releaseFrame < times.Count)
                    {
                        // A low blue value only means "still held" while the key face is
                        // actually visible. Scene changes and hidden performance UIs also
                        // darken this sample, but must not stretch the note for seconds.
                        var keyVisible = means[releaseFrame] > VisibleFraction * meanBaseline;
                        if (keyVisible && holds[releaseFrame] <= holdThreshold)
                            releaseFrame++;
                        else
                            break;
                    }
                }
                var end = releaseFrame < times.Count
                    ? times[releaseFrame]
                    : times[runLast] + frameDuration;
                var velocity = Math.Clamp(Math.Round(60 + runStrength / 2), 40, 120);
                notes.Add(new NativeNote(start, end, keyPitches[key], velocity / 127.0));
            }
        }

        return notes.OrderBy(note => note.Start).ToList();
    }

    /// <summary>Maps a visual key index (row-major, top row first) to its MIDI pitch.</summary>
    /// <param name="keyIndex">Key index from zero (top-left) to twenty (bottom-right).</param>
    /// <returns>The MIDI pitch played by that on-screen key.</returns>
    public static int PitchForKey(int keyIndex)
    {
        var row = keyIndex / 7;
        var column = keyIndex % 7;
        return PitchForVisualRow(row, rowCount: 3, column);
    }

    /// <summary>
    /// Maps a key in a two- or three-row on-screen layout to its MIDI pitch.
    /// Three-row instruments use the treble, alto, and bass octaves. Two-row
    /// instruments in Genshin's performance UI show the treble and bass rows,
    /// omitting the middle alto row.
    /// </summary>
    /// <param name="row">Zero-based visual row, from top to bottom.</param>
    /// <param name="rowCount">Number of visible rows (two or three).</param>
    /// <param name="column">Zero-based scale degree from left to right.</param>
    /// <returns>The MIDI pitch for the visible key.</returns>
    public static int PitchForVisualRow(int row, int rowCount, int column)
    {
        if (rowCount is not (2 or 3))
            throw new ArgumentOutOfRangeException(nameof(rowCount), "Only two- and three-row layouts are supported.");
        if (row < 0 || row >= rowCount)
            throw new ArgumentOutOfRangeException(nameof(row), "The visual row must exist in the layout.");
        if (column < 0 || column >= Key21Layout.DegreeNames.Length)
            throw new ArgumentOutOfRangeException(nameof(column), "The visual column must be between zero and six.");

        var octaveStep = rowCount == 2 ? 24 : 12;
        var highestOctavePitch = Key21Layout.LowPitch + 24;
        return highestOctavePitch - row * octaveStep + Key21Layout.DegreeToSemitone(column);
    }

    /// <summary>Shifts every note by a fixed offset, clamping starts at zero.</summary>
    /// <param name="notes">Notes to shift.</param>
    /// <param name="offsetSeconds">Offset added to each note.</param>
    /// <returns>The shifted notes.</returns>
    public static List<NativeNote> ShiftNotes(IReadOnlyList<NativeNote> notes, double offsetSeconds)
    {
        return notes.Select(note =>
        {
            var start = Math.Max(0, note.Start + offsetSeconds);
            var end = Math.Max(start + 0.01, note.End + offsetSeconds);
            return note with { Start = start, End = end };
        }).ToList();
    }

    private static double Median(double[] values)
    {
        var sorted = (double[])values.Clone();
        Array.Sort(sorted);
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    private static double EstimateFrameDuration(IReadOnlyList<double> times)
    {
        if (times.Count < 2) return FallbackFrameDuration;
        var intervals = new double[times.Count - 1];
        for (var frame = 1; frame < times.Count; frame++)
        {
            intervals[frame - 1] = times[frame] - times[frame - 1];
        }
        var median = Median(intervals);
        return median > 0 ? median : FallbackFrameDuration;
    }
}
