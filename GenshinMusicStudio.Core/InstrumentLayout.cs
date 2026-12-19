namespace GenshinMusicStudio.Core;

/// <summary>
/// Describes the playable range and visual shape of a Genshin instrument.
/// Instrument metadata chooses one of the known shapes at load time.
/// </summary>
public sealed class InstrumentLayout
{
    private static readonly int[] ChromaticToDiatonic = { 0, 2, 2, 4, 4, 5, 7, 7, 9, 9, 11, 11 };
    private static readonly int[] SemitoneToDegree = { 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6 };
    private static readonly int[] DegreeToSemitone = { 0, 2, 4, 5, 7, 9, 11 };
    private static readonly int[] DrumPitches = { 60, 62, 64, 65, 72, 74, 76, 77 };
    private static readonly string[] PhysicalKeyRows = { "ZXCVBNM", "ASDFGHJ", "QWERTYU" };
    // The in-game drum kit is two 2x2 pads: the left pad uses Q/W (high) and
    // A/S (low), the right pad uses I/O (high) and K/L (low). DrumPitches is
    // ordered low-then-high for nearest-pitch matching, so DrumKeys mirrors
    // that order: low row A, S, K, L and high row Q, W, I, O.
    private static readonly string[] DrumKeys = { "A", "S", "K", "L", "Q", "W", "I", "O" };
    // The 4-key drum (Arataki's Great and Glorious Drum / Festive Drum) is a
    // single row: A S K L.
    private static readonly string[] DrumKeys4 = { "A", "S", "K", "L" };
    // The 4-key drum mirrors its two sounds: A/L play ka, S/K play don.
    private static readonly int[] DrumSampleIndexes4 = { 0, 1, 1, 0 };
    private static readonly int[] DrumSampleIndexes8 = { 0, 1, 2, 3, 4, 5, 6, 7 };

    /// <summary>Number of diatonic octaves in a melodic instrument layout.</summary>
    public int Octaves { get; init; } = 3;

    /// <summary>Lowest octave offset relative to C3.</summary>
    public int LowOctave { get; init; }

    /// <summary>True when instrument samples are named by MIDI pitch instead of key index.</summary>
    public bool ByMidiName { get; init; }

    /// <summary>True for the four-by-two drum-kit layout.</summary>
    public bool IsDrumKit { get; init; }

    /// <summary>Number of drum pads: 2 for the 8-key kit, 1 for the 4-key kit.</summary>
    public int DrumPadCount { get; init; } = 2;

    /// <summary>
    /// Drum sample file number for each key index. The 8-key kit uses files
    /// 0..7 in order; the 4-key kit reuses two samples: A/L = file 0 (ka),
    /// S/K = file 1 (don).
    /// </summary>
    public IReadOnlyList<int> DrumSampleIndexes => DrumPadCount == 1
        ? DrumSampleIndexes4
        : DrumSampleIndexes8;

    /// <summary>Number of visual columns in the instrument layout.</summary>
    public int Columns => IsDrumKit ? (DrumPadCount > 1 ? 4 : DrumPadCount * 4) : 7;

    /// <summary>Number of playable keys in the instrument layout.</summary>
    public int KeyCount => IsDrumKit ? DrumPadCount * 4 : Octaves * 7;

    /// <summary>Lowest playable MIDI pitch.</summary>
    public int LowPitch => LowOctave * 12 + 48;

    /// <summary>Highest playable MIDI pitch.</summary>
    public int HighPitch => LowPitch + Octaves * 12 - 1;

    /// <summary>Zero-based highest playable octave relative to C3.</summary>
    public int TopOctave => LowOctave + Octaves - 1;

    /// <summary>Folds an arbitrary MIDI pitch into this instrument's range by octaves.</summary>
    /// <param name="pitch">MIDI pitch to fold.</param>
    /// <returns>A pitch inside the instrument's playable range.</returns>
    public int FoldPitch(int pitch)
    {
        while (pitch < LowPitch) pitch += 12;
        while (pitch > HighPitch) pitch -= 12;
        return pitch;
    }

    /// <summary>
    /// Folds an arbitrary pitch onto this instrument's nearest playable key.
    /// In-range notes keep their pitch (chromatic notes are mapped to the
    /// nearest diatonic key when the key is pressed). Out-of-range notes move
    /// by whole octaves first so the pitch class is preserved, then fall back
    /// to the nearest diatonic pitch inside the range.
    /// </summary>
    /// <param name="pitch">Original MIDI pitch.</param>
    /// <returns>A pitch inside the instrument's range.</returns>
    public int FoldToKey(int pitch)
    {
        if (IsDrumKit) return DrumPitches[KeyIndexForPitch(pitch)];
        if (IsPlayablePitch(pitch)) return pitch;

        var folded = FoldPitch(pitch);
        if (IsPlayablePitch(folded)) return folded;

        // FoldPitch only preserves pitch classes that exist inside the range.
        // A note such as C#3 on a 14-key C3-B4 instrument would land below the
        // low key, so snap it to the closest key instead of dropping it.
        var best = LowPitch;
        var bestDistance = int.MaxValue;
        for (var degree = 0; degree < 7; degree++)
        {
            var candidate = LowPitch + DegreeToSemitone[degree];
            if (candidate > HighPitch) break;
            var distance = Math.Abs(candidate - folded);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
            var highCandidate = LowPitch + 12 + DegreeToSemitone[degree];
            if (Octaves > 1 && highCandidate <= HighPitch)
            {
                distance = Math.Abs(highCandidate - folded);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = highCandidate;
                }
            }
        }
        return best;
    }

    /// <summary>
    /// Returns true when the pitch falls inside this instrument's range,
    /// without any octave folding. Chromatic notes are mapped to their nearest
    /// diatonic key by <see cref="GameKeyForPitch"/>. The game only plays keys
    /// the player presses, so a pitch outside the range is skipped rather than
    /// folded onto a nearby key.
    /// </summary>
    /// <param name="pitch">Original MIDI pitch.</param>
    /// <returns>True for an in-range pitch.</returns>
    public bool IsPlayablePitch(int pitch)
    {
        if (IsDrumKit)
        {
            var index = Array.IndexOf(DrumPitches, pitch);
            return index >= 0 && index < DrumPadCount * 4;
        }
        return pitch >= LowPitch && pitch <= HighPitch;
    }

    /// <summary>
    /// Returns true when the pitch is an exact key of this instrument without
    /// octave folding or snapping a chromatic note to a nearby diatonic key.
    /// </summary>
    /// <param name="pitch">MIDI pitch to check.</param>
    /// <returns>True when the pitch directly hits one of this instrument's keys.</returns>
    public bool IsExactPlayablePitch(int pitch)
    {
        if (IsDrumKit)
        {
            var index = Array.IndexOf(DrumPitches, pitch);
            return index >= 0 && index < DrumPadCount * 4;
        }
        if (!IsPlayablePitch(pitch)) return false;

        var pitchClass = ((pitch % 12) + 12) % 12;
        return ChromaticToDiatonic[pitchClass] == pitchClass;
    }

    /// <summary>Maps a MIDI pitch to a key index for this instrument.</summary>
    /// <param name="pitch">MIDI pitch to map.</param>
    /// <returns>The key index used by the instrument's sample table.</returns>
    public int KeyIndexForPitch(int pitch)
    {
        if (IsDrumKit)
        {
            return NearestDrumIndex(pitch, DrumPadCount);
        }

        pitch = FoldPitch(pitch);
        var mapped = ChromaticToDiatonic[pitch % 12];
        var degree = SemitoneToDegree[mapped];
        var octave = (pitch - 48) / 12;
        return (TopOctave - octave) * 7 + degree;
    }

    /// <summary>Maps a key index back to its preferred MIDI pitch.</summary>
    /// <param name="keyIndex">Zero-based key index.</param>
    /// <returns>The MIDI pitch represented by the key.</returns>
    public int PitchForKeyIndex(int keyIndex)
    {
        if (IsDrumKit)
        {
            return keyIndex >= 0 && keyIndex < DrumPadCount * 4
                ? DrumPitches[keyIndex]
                : 0;
        }
        var octave = TopOctave - keyIndex / 7;
        var semitone = DegreeToSemitone[keyIndex % 7];
        return octave * 12 + 48 + semitone;
    }

    /// <summary>
    /// Maps a MIDI pitch to the physical QWERTY key that the game expects for
    /// this instrument. The 21-key lyre keeps its three-row layout; two-octave
    /// instruments (e.g. the Nightwind Horn) use two rows, low on the home row
    /// and high on the top row; the drum kit uses two 2×2 pads (QW/AS and
    /// IO/KL) or, for the 4-key kit, a single A S K L row.
    /// Returns an empty string when the pitch has no key.
    /// </summary>
    /// <param name="pitch">MIDI pitch to map.</param>
    /// <returns>A one-character key label, or an empty string when the pitch is out of range.</returns>
    public string GameKeyForPitch(int pitch)
    {
        if (!IsPlayablePitch(pitch)) return string.Empty;
        if (IsDrumKit)
        {
            var index = KeyIndexForPitch(pitch);
            return DrumPadCount == 1 ? DrumKeys4[index] : DrumKeys[index];
        }

        // No octave folding: the game plays the pitch for the key it receives.
        var semitone = pitch - LowPitch;
        var degree = SemitoneToDegree[ChromaticToDiatonic[semitone % 12]];
        var octave = semitone / 12;

        if (Octaves == 3)
        {
            return PhysicalKeyRows[octave][degree].ToString();
        }

        // Two-octave instruments show two rows, exactly as in the game: the
        // higher octave on Q W E R T Y U (treble clef) and the lower octave on
        // A S D F G H J (bass clef).
        return PhysicalKeyRows[1 + octave][degree].ToString();
    }

    /// <summary>Creates a layout from the shape value stored in an instrument metadata file.</summary>
    /// <param name="shape">Shape identifier such as <c>genshin-3x7</c>.</param>
    /// <param name="byMidiName">True when samples are named by MIDI pitch.</param>
    /// <returns>The matching instrument layout.</returns>
    public static InstrumentLayout FromShape(string shape, bool byMidiName)
    {
        return shape switch
        {
            "genshin-2x7" => new InstrumentLayout { Octaves = 2, LowOctave = 0, ByMidiName = byMidiName },
            "genshin-2x7-high" => new InstrumentLayout { Octaves = 2, LowOctave = 1, ByMidiName = byMidiName },
            "genshin-2x4" => new InstrumentLayout { IsDrumKit = true, ByMidiName = byMidiName },
            "genshin-1x4" => new InstrumentLayout { IsDrumKit = true, DrumPadCount = 1, ByMidiName = byMidiName },
            _ => new InstrumentLayout { Octaves = 3, LowOctave = 0, ByMidiName = byMidiName },
        };
    }

    private static int NearestDrumIndex(int pitch, int padCount)
    {
        while (pitch < DrumPitches[0]) pitch += 12;
        var highest = DrumPitches[padCount * 4 - 1];
        while (pitch > highest) pitch -= 12;

        var best = 0;
        var bestDistance = int.MaxValue;
        for (var i = 0; i < padCount * 4; i++)
        {
            var distance = Math.Abs(DrumPitches[i] - pitch);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return best;
    }
}
