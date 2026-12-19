namespace GenshinMusicStudio.Core;

/// <summary>
/// A selectable pitch range and key set used by the piano-roll editor.
/// </summary>
public sealed record KeyboardLayoutPreset(
    string Id,
    string DisplayName,
    int LowPitch,
    int HighPitch,
    IReadOnlyList<int> KeyPitches)
{
    private const string FullMidiId = "full";
    private const string Lyre21Id = "lyre21";
    private const string Drum8Id = "drum8";
    private const string Drum4Id = "drum4";
    private const string LowFourteenId = "diatonic14-low";
    private const string HighFourteenId = "diatonic14-high";
    private static readonly string[] KeyBedRows = { "ZXCVBNM", "ASDFGHJ", "QWERTYU" };
    // Drum pads as seen in the game: Q/W above A/S on the left pad and I/O
    // above K/L on the right pad. The key order follows the low-then-high
    // pitch order of DrumPitches: A S K L (low) then Q W I O (high).
    private static readonly string[] Drum8Keys = { "A", "S", "K", "L", "Q", "W", "I", "O" };
    // The 4-key drum (Arataki's Great and Glorious Drum / Festive Drum) shows
    // a single row: A S K L.
    private static readonly string[] Drum4Keys = { "A", "S", "K", "L" };

    /// <summary>Returns true when the exact MIDI pitch is a key in this layout.</summary>
    public bool ContainsPitch(int pitch) => KeyPitches.Contains(pitch);

    /// <summary>
    /// Returns the physical QWERTY key printed on the game's key bed for this
    /// layout, or an empty string when the pitch is not one of its keys.
    /// The full-MIDI arrangement range has no key bed of its own, so it keeps
    /// the 21-key lyre labels as a reference for pitches inside that range.
    /// </summary>
    public string GameKeyForPitch(int pitch)
    {
        // Full MIDI is an arrangement range rather than a game key bed, so it
        // keeps the 21-key lyre labels as a reference for in-range pitches.
        if (Id == FullMidiId)
        {
            return MidiPlayabilityCalculator.IsDirectLyrePitch(pitch)
                ? Key21Layout.PhysicalKeyForPitch(pitch)
                : string.Empty;
        }
        if (!ContainsPitch(pitch)) return string.Empty;
        for (var index = 0; index < KeyPitches.Count; index++)
        {
            if (KeyPitches[index] == pitch) return GameKeyForIndex(index);
        }
        return string.Empty;
    }

    /// <summary>
    /// Maps a key index (position in <see cref="KeyPitches"/>) to the key the
    /// game shows on screen.
    /// </summary>
    public string GameKeyForIndex(int index)
    {
        if (index < 0 || index >= KeyPitches.Count) return string.Empty;
        if (Id == FullMidiId)
        {
            var fullPitch = KeyPitches[index];
            return MidiPlayabilityCalculator.IsDirectLyrePitch(fullPitch)
                ? Key21Layout.PhysicalKeyForPitch(fullPitch)
                : string.Empty;
        }
        if (Id == Drum8Id) return Drum8Keys[index];
        if (Id == Drum4Id) return Drum4Keys[index];
        // The 21-key lyre shares one mapping with the game key sender, so the
        // editor labels must come from it rather than from row arithmetic.
        if (Id == Lyre21Id) return Key21Layout.PhysicalKeyForPitch(KeyPitches[index]);
        // Fourteen-key instruments are two plain rows, as in the game: the
        // higher octave sits on Q W E R T Y U (treble clef) and the lower
        // octave on A S D F G H J (bass clef). The octave is taken relative to
        // the layout's own lowest pitch, so the high-range preset keeps the
        // same shape.
        if (Id == LowFourteenId || Id == HighFourteenId)
        {
            var octave = (KeyPitches[index] - KeyPitches[0]) / 12;
            return KeyBedRows[1 + Math.Clamp(octave, 0, 1)][index % 7].ToString();
        }
        return string.Empty;
    }

    /// <summary>Moves an arbitrary pitch onto the nearest key in this layout.</summary>
    public int FoldPitch(int pitch)
    {
        if (KeyPitches.Count == 0) return Math.Clamp(pitch, 0, 127);

        var samePitchClass = KeyPitches
            .Where(candidate => candidate % 12 == pitch % 12)
            .OrderBy(candidate => Math.Abs(candidate - pitch))
            .ThenBy(candidate => candidate)
            .FirstOrDefault(-1);
        if (samePitchClass >= 0) return samePitchClass;

        return KeyPitches
            .OrderBy(candidate => Math.Abs(candidate - pitch))
            .ThenBy(candidate => candidate)
            .First();
    }
}

/// <summary>Known editor ranges matching the game's instrument layouts.</summary>
public static class KeyboardLayoutPresets
{
    /// <summary>Full MIDI piano range used while arranging.</summary>
    public static readonly KeyboardLayoutPreset FullMidi = new(
        "full",
        "标准全键（88键）",
        21,
        108,
        Enumerable.Range(21, 88).ToArray());

    /// <summary>Three-octave, 21-key lyre layout.</summary>
    public static readonly KeyboardLayoutPreset Lyre21 = new(
        "lyre21",
        "21键 · 风物之诗琴",
        Key21Layout.LowPitch,
        Key21Layout.HighPitch,
        MidiPlayabilityCalculator.LyrePitches);

    /// <summary>Two-octave low-range layout, such as the Nightwind Horn.</summary>
    public static readonly KeyboardLayoutPreset Diatonic14Low = new(
        "diatonic14-low",
        "14键 · C3–B4",
        48,
        71,
        DiatonicPitches(48, 2));

    /// <summary>Two-octave high-range layout, such as Vodyanitsa.</summary>
    public static readonly KeyboardLayoutPreset Diatonic14High = new(
        "diatonic14-high",
        "14键 · C4–B5",
        60,
        83,
        DiatonicPitches(60, 2));

    /// <summary>Two-row, four-column drum layout.</summary>
    public static readonly KeyboardLayoutPreset Drum8 = new(
        "drum8",
        "8键鼓（4列）",
        60,
        77,
        new[] { 60, 62, 64, 65, 72, 74, 76, 77 });

    /// <summary>Four-key drum layout (Qiyan Drum): one row, A S K L.</summary>
    public static readonly KeyboardLayoutPreset Drum4 = new(
        "drum4",
        "4键鼓 · 绮筵之鼓",
        60,
        65,
        new[] { 60, 62, 64, 65 });

    /// <summary>All presets in display order.</summary>
    public static IReadOnlyList<KeyboardLayoutPreset> All { get; } = new[]
    {
        FullMidi,
        Lyre21,
        Diatonic14Low,
        Diatonic14High,
        Drum8,
        Drum4,
    };

    /// <summary>Finds a preset by its stable identifier.</summary>
    public static KeyboardLayoutPreset Find(string? id)
        => All.FirstOrDefault(preset =>
               string.Equals(preset.Id, id, StringComparison.OrdinalIgnoreCase))
           ?? FullMidi;

    private static int[] DiatonicPitches(int lowPitch, int octaves)
    {
        var pitches = new List<int>(octaves * 7);
        for (var octave = 0; octave < octaves; octave++)
        {
            var root = lowPitch + octave * 12;
            for (var degree = 0; degree < 7; degree++)
            {
                pitches.Add(root + Key21Layout.DegreeToSemitone(degree));
            }
        }
        return pitches.ToArray();
    }
}
