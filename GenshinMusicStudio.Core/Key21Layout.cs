namespace GenshinMusicStudio.Core;

/// <summary>
/// Maps MIDI pitches to the 21-key lyre layout used by the application.
/// The layout spans three diatonic octaves from C3 through B5.
/// </summary>
public static class Key21Layout
{
    /// <summary>Number of playable keys in the standard 21-key lyre.</summary>
    public const int KeyCount = 21;

    /// <summary>Lowest playable MIDI pitch (C3).</summary>
    public const int LowPitch = 48;

    /// <summary>Highest playable MIDI pitch (B5).</summary>
    public const int HighPitch = 83;

    /// <summary>Display names for the seven scale degrees.</summary>
    public static readonly string[] DegreeNames = { "do", "re", "mi", "fa", "sol", "la", "si" };

    private static readonly int[] ChromaticToDiatonic = { 0, 2, 2, 4, 4, 5, 7, 7, 9, 9, 11, 11 };
    private static readonly int[] SemitoneToDegree = { 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6 };
    private static readonly int[] DegreeSemitone = { 0, 2, 4, 5, 7, 9, 11 };
    private static readonly string[] PhysicalKeyRows = { "ZXCVBNM", "ASDFGHJ", "QWERTYU" };

    /// <summary>Returns the semitone offset for a scale degree, or zero for an invalid degree.</summary>
    /// <param name="degree">Zero-based scale degree.</param>
    /// <returns>The semitone offset in the C major scale.</returns>
    public static int DegreeToSemitone(int degree)
    {
        return degree >= 0 && degree < DegreeSemitone.Length ? DegreeSemitone[degree] : 0;
    }

    /// <summary>Folds an arbitrary MIDI pitch into the playable 21-key range by octaves.</summary>
    /// <param name="pitch">MIDI pitch to fold.</param>
    /// <returns>A pitch between <see cref="LowPitch"/> and <see cref="HighPitch"/>.</returns>
    public static int FoldPitch(int pitch)
    {
        while (pitch < LowPitch) pitch += 12;
        while (pitch > HighPitch) pitch -= 12;
        return pitch;
    }

    /// <summary>
    /// Returns true when the pitch is already inside the C3-B5 lyre range,
    /// without octave folding. Chromatic notes inside the range are mapped to
    /// their nearest diatonic key (C# -> C), matching
    /// <see cref="PhysicalKeyForPitch"/>. The game plays the pitch for the key
    /// it receives, so out-of-range notes must be skipped rather than folded.
    /// </summary>
    /// <param name="pitch">Original MIDI pitch.</param>
    /// <returns>True for an in-range lyre pitch.</returns>
    public static bool IsPlayablePitch(int pitch)
        => pitch >= LowPitch && pitch <= HighPitch;

    /// <summary>
    /// Folds an arbitrary pitch onto the nearest playable lyre key. In-range
    /// notes keep their pitch; out-of-range notes move by whole octaves so the
    /// pitch class is preserved, then snap to the closest diatonic key when
    /// the pitch class has no key at the range edge (e.g. C#3 -> D3).
    /// </summary>
    /// <param name="pitch">Original MIDI pitch.</param>
    /// <returns>A pitch inside C3-B5.</returns>
    public static int FoldToKey(int pitch)
    {
        if (IsPlayablePitch(pitch)) return pitch;

        var folded = FoldPitch(pitch);
        if (IsPlayablePitch(folded)) return folded;

        var best = LowPitch;
        var bestDistance = int.MaxValue;
        for (var octave = 0; octave < 3; octave++)
        {
            for (var degree = 0; degree < DegreeSemitone.Length; degree++)
            {
                var candidate = LowPitch + octave * 12 + DegreeSemitone[degree];
                if (candidate > HighPitch) break;
                var distance = Math.Abs(candidate - folded);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }
        }
        return best;
    }

    /// <summary>Maps a MIDI pitch to a zero-based key index.</summary>
    /// <param name="pitch">MIDI pitch to map.</param>
    /// <returns>A key index between zero and twenty.</returns>
    public static int KeyIndexForPitch(int pitch)
    {
        pitch = FoldPitch(pitch);
        var mapped = ChromaticToDiatonic[pitch % 12];
        var degree = SemitoneToDegree[mapped];
        var octave = Math.Clamp((pitch - LowPitch) / 12, 0, 2);
        return octave * 7 + degree;
    }

    /// <summary>
    /// Physical QWERTY key label for a pitch, matching the on-screen keyboard:
    /// the top row plays the highest octave and the bottom row the lowest.
    /// </summary>
    /// <param name="pitch">MIDI pitch to map.</param>
    /// <returns>A one-character key label suitable for the game key sender.</returns>
    public static string PhysicalKeyForPitch(int pitch)
    {
        pitch = FoldPitch(pitch);
        var mapped = ChromaticToDiatonic[pitch % 12];
        var degree = SemitoneToDegree[mapped];
        var octave = Math.Clamp((pitch - LowPitch) / 12, 0, 2);
        return PhysicalKeyRows[octave][degree].ToString();
    }

    /// <summary>Converts a key index to its visual row and column coordinates.</summary>
    /// <param name="keyIndex">Zero-based key index.</param>
    /// <returns>The row and column used by the keyboard visualizer.</returns>
    public static (int Row, int Column) KeyPosition(int keyIndex)
    {
        var octave = keyIndex / 7;
        var degree = keyIndex % 7;
        return (2 - octave, degree);
    }
}
