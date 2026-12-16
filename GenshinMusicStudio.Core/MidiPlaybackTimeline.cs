namespace GenshinMusicStudio.Core;

/// <summary>Helpers for scheduling MIDI events on a resumed playback clock.</summary>
public static class MidiPlaybackTimeline
{
    private const double TimeTolerance = 1e-9;
    private const double DefaultLookbackTolerance = 0.05;

    /// <summary>A pitch that is still held at a given playback position.</summary>
    public readonly record struct ActiveNote(int Pitch, int Velocity);

    /// <summary>
    /// Returns whether an event is due on a clock that resumes at
    /// <paramref name="startFrom"/>.
    /// </summary>
    /// <param name="eventTime">Absolute event time in the playlist.</param>
    /// <param name="startFrom">Absolute position where this playback run started.</param>
    /// <param name="elapsed">Elapsed time since this playback run started.</param>
    /// <returns>True when the event should be emitted now.</returns>
    public static bool IsEventDue(double eventTime, double startFrom, double elapsed)
    {
        return eventTime - startFrom <= elapsed + TimeTolerance;
    }

    /// <summary>Clamps a playback position to the track duration.</summary>
    /// <param name="position">Current playback position.</param>
    /// <param name="duration">Total track duration.</param>
    /// <returns>The position at or before the end of the track.</returns>
    public static double ClampToDuration(double position, double duration)
        => duration > 0 ? Math.Min(position, duration) : position;

    /// <summary>
    /// Finds notes that began before the scheduler's seek window and have not
    /// ended yet. A player can re-trigger these so seeking into a sustained
    /// note does not drop its remaining sound until the next note-on.
    /// </summary>
    /// <param name="events">Chronological playback events.</param>
    /// <param name="position">Target timeline position in seconds.</param>
    /// <param name="lookbackTolerance">
    /// Events within this window before <paramref name="position"/> are left
    /// for the scheduler to emit, so they are excluded here.
    /// </param>
    public static IReadOnlyList<ActiveNote> ActiveNotesAt(
        IReadOnlyList<MidiPlaybackEvent> events,
        double position,
        double lookbackTolerance = DefaultLookbackTolerance)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (position <= 0) return Array.Empty<ActiveNote>();
        var cutoff = position - Math.Max(0, lookbackTolerance);
        var active = new Dictionary<int, (int Count, int Velocity)>();
        foreach (var item in events)
        {
            if (item.Time >= cutoff) break;
            if (item.IsOn)
            {
                active.TryGetValue(item.Pitch, out var current);
                active[item.Pitch] = (current.Count + 1, item.Velocity);
            }
            else if (active.TryGetValue(item.Pitch, out var current))
            {
                if (current.Count <= 1) active.Remove(item.Pitch);
                else active[item.Pitch] = (current.Count - 1, current.Velocity);
            }
        }
        return active
            .OrderBy(pair => pair.Key)
            .Select(pair => new ActiveNote(pair.Key, pair.Value.Velocity))
            .ToList();
    }
}
