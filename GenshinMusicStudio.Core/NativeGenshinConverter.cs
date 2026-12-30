namespace GenshinMusicStudio.Core;

public sealed record NativeConvertOptions(
    bool MelodyOnly = false,
    bool PreserveDuration = true,
    int MinGapMs = 40,
    double ChordWindowMs = 30,
    bool AutoTranspose = true);

public sealed record NativeConvertResult(
    List<NativeNote> Notes,
    double DurationSeconds,
    double Scale,
    int TransposeSemitones = 0,
    int RemainingBlackNotes = 0);

/// <summary>
/// Pure C# arrangement for Basic Pitch notes or imported MIDI files. All output
/// pitches land on the 21 white lyre keys and keep their detected note lengths.
/// </summary>
public static class NativeGenshinConverter
{
    private static readonly HashSet<int> WhitePitchClasses = new() { 0, 2, 4, 5, 7, 9, 11 };

    public static NativeConvertResult Convert(
        IReadOnlyList<NativeNote> notes,
        double sourceDurationSeconds,
        NativeConvertOptions options)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(options);
        var minGapMs = Math.Max(20, options.MinGapMs);

        var validNotes = notes.Where(note => note.End > note.Start && note.Start >= 0).ToList();
        if (validNotes.Count == 0)
            return new NativeConvertResult(new List<NativeNote>(), Math.Max(0, sourceDurationSeconds), 1.0);

        var transpose = SelectBestTranspose(validNotes, options.AutoTranspose);
        var prepared = validNotes
            .Select(note => note with { Pitch = note.Pitch + transpose })
            .ToList();
        var blackBefore = CountBlackKeys(prepared);
        prepared = prepared
            .Select(note => note with { Pitch = ToLyreWhiteKey(note.Pitch) })
            .OrderBy(note => note.Start)
            .ThenByDescending(note => note.Pitch)
            .ToList();

        if (prepared.Count == 0)
            return new NativeConvertResult(new List<NativeNote>(), Math.Max(0, sourceDurationSeconds), 1.0, transpose, blackBefore);

        var duration = Math.Max(sourceDurationSeconds, prepared.Max(note => note.End));
        if (options.MelodyOnly)
        {
            var melody = NativeArrangement.ExtractMelody(
                    NativeArrangement.OptimizeNotes(prepared, gridMs: 20, minimumMs: 25, mergeGapMs: 10),
                    minGapMs)
                .Select(note => note with { Pitch = ToLyreWhiteKey(note.Pitch) })
                .ToList();
            melody = KeepNoteLengths(melody, duration);
            return new NativeConvertResult(melody, duration, 1.0, transpose, blackBefore);
        }

        var groups = GroupByOnset(prepared, options.ChordWindowMs / 1000.0);
        var scale = 1.0;
        if (!options.PreserveDuration)
        {
            var smallestGap = double.MaxValue;
            for (var i = 1; i < groups.Count; i++)
            {
                var gap = groups[i][0].Start - groups[i - 1][0].Start;
                if (gap > 1e-4 && gap < smallestGap) smallestGap = gap;
            }
            var minGapSec = minGapMs / 1000.0;
            if (smallestGap < minGapSec)
                scale = Math.Min(20.0, minGapSec / smallestGap * 1.02);
        }

        var scaledDuration = duration * scale;
        var minGap = minGapMs / 1000.0;
        var scheduled = new List<NativeNote>();
        var lastStart = -1.0;

        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            var groupStart = group[0].Start * scale;
            var limit = i + 1 < groups.Count
                ? Math.Max(groupStart, groups[i + 1][0].Start * scale - minGap)
                : scaledDuration - 0.01;

            var candidates = group
                .OrderByDescending(note => note.Pitch)
                .ThenByDescending(note => note.Amplitude);
            foreach (var note in candidates)
            {
                var candidate = Math.Max(groupStart, lastStart < 0 ? groupStart : lastStart + minGap);
                if (candidate > limit + 1e-6) continue;
                var end = note.End * scale;
                scheduled.Add(note with { Start = candidate, End = Math.Max(candidate + 0.04, end) });
                lastStart = candidate;
            }
        }

        var result = KeepNoteLengths(scheduled, scaledDuration);
        return new NativeConvertResult(result, scaledDuration, scale, transpose, blackBefore);
    }

    /// <summary>
    /// Picks a signed semitone shift (-6..+5) that minimizes duration-weighted
    /// black-key notes for the C-major lyre, preferring 0 (or smaller shifts) on ties.
    /// </summary>
    public static int SelectBestTranspose(IReadOnlyList<NativeNote> notes, bool enabled = true)
    {
        if (!enabled || notes.Count == 0) return 0;

        var bestShift = 0;
        var bestScore = double.MaxValue;
        foreach (var shift in Enumerable.Range(-6, 12))
        {
            double blackWeight = 0;
            double totalWeight = 0;
            foreach (var note in notes)
            {
                if (note.End <= note.Start) continue;
                var weight = Math.Max(0.05, note.End - note.Start);
                totalWeight += weight;
                var pitchClass = ((note.Pitch + shift) % 12 + 12) % 12;
                if (!WhitePitchClasses.Contains(pitchClass)) blackWeight += weight;
            }

            if (totalWeight <= 0) return 0;
            var ratio = blackWeight / totalWeight + Math.Abs(shift) * 0.0005;
            if (ratio < bestScore - 1e-9)
            {
                bestScore = ratio;
                bestShift = shift;
            }
        }
        return bestShift;
    }

    private static int CountBlackKeys(IEnumerable<NativeNote> notes)
        => notes.Count(note => !WhitePitchClasses.Contains(((note.Pitch % 12) + 12) % 12));

    public static int ToLyreWhiteKey(int pitch)
    {
        var folded = Key21Layout.FoldPitch(pitch);
        if (WhitePitchClasses.Contains(folded % 12) && folded <= Key21Layout.HighPitch)
            return folded;

        var best = Key21Layout.LowPitch;
        var bestDistance = int.MaxValue;
        foreach (var candidate in MidiPlayabilityCalculator.LyrePitches)
        {
            var distance = Math.Abs(candidate - folded);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }
        return best;
    }

    private static List<NativeNote> KeepNoteLengths(List<NativeNote> ordered, double totalDuration)
    {
        ordered.Sort((a, b) => a.Start.CompareTo(b.Start));
        var nextSamePitch = new double[ordered.Count];
        var nextIndexByPitch = new Dictionary<int, int>();
        for (var i = ordered.Count - 1; i >= 0; i--)
        {
            nextSamePitch[i] = nextIndexByPitch.TryGetValue(ordered[i].Pitch, out var next)
                ? ordered[next].Start
                : double.MaxValue;
            nextIndexByPitch[ordered[i].Pitch] = i;
        }

        var result = new List<NativeNote>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var note = ordered[i];
            var end = Math.Min(note.End, nextSamePitch[i] - 0.003);
            end = Math.Max(note.Start + 0.035, end);
            result.Add(note with { End = end });
        }
        return result;
    }

    private static List<List<NativeNote>> GroupByOnset(List<NativeNote> notes, double windowSeconds)
    {
        var groups = new List<List<NativeNote>>();
        foreach (var note in notes)
        {
            if (groups.Count == 0 || note.Start - groups[^1][0].Start > windowSeconds)
                groups.Add(new List<NativeNote> { note });
            else
                groups[^1].Add(note);
        }
        return groups;
    }
}
