namespace GenshinMusicStudio.Core;

/// <summary>
/// Folds MIDI pitches onto the keys of the selected instrument when automatic
/// folding is enabled. The same mapping is used for local audio, the Windows
/// synth, the on-screen sheet and the keys sent to the game, so everything
/// stays on the same key.
/// </summary>
public static class PlaybackFold
{
    /// <summary>Folds one pitch; a null layout means the 21-key lyre.</summary>
    /// <param name="pitch">Original MIDI pitch.</param>
    /// <param name="layout">Current instrument layout, or null for the lyre.</param>
    /// <returns>A pitch inside the layout's playable range.</returns>
    public static int Apply(int pitch, InstrumentLayout? layout)
        => layout is null ? Key21Layout.FoldToKey(pitch) : layout.FoldToKey(pitch);

    /// <summary>Folds every event in a playback stream, preserving timing.</summary>
    /// <param name="events">Playback events in any order.</param>
    /// <param name="layout">Current instrument layout, or null for the lyre.</param>
    /// <returns>A new list whose pitches are all playable.</returns>
    public static List<MidiPlaybackEvent> ApplyAll(
        IReadOnlyList<MidiPlaybackEvent> events,
        InstrumentLayout? layout)
    {
        ArgumentNullException.ThrowIfNull(events);
        return events
            .Select(item => item with { Pitch = Apply(item.Pitch, layout) })
            .ToList();
    }
}
