namespace GenshinMusicStudio.Core;

/// <summary>
/// Keeps the duration used by the player page consistent across the
/// player's progress event and the page's animation-frame refresh.
/// </summary>
public sealed class PlaybackProgressState
{
    /// <summary>The most recently reported playlist duration.</summary>
    public double PlaylistDuration { get; private set; }

    /// <summary>Records the authoritative duration reported by the player.</summary>
    public void UpdateFromPlayer(double total)
    {
        if (total > 0)
        {
            PlaylistDuration = total;
        }
    }

    /// <summary>
    /// Resolves the duration shown by the page's frame refresh.
    /// </summary>
    public double ResolveFrameDuration(double playerDuration, double sheetDuration)
    {
        if (playerDuration > 0)
        {
            return playerDuration;
        }

        if (PlaylistDuration > 0)
        {
            return PlaylistDuration;
        }

        return sheetDuration;
    }

    /// <summary>Calculates the progress-bar percentage for a position.</summary>
    public double CalculatePercent(double position, double total)
        => total > 0 ? Math.Clamp(position / total * 100, 0, 100) : 0;

    /// <summary>
    /// Converts a seek-slider percentage into an absolute playback position.
    /// </summary>
    /// <param name="percent">Slider value in the 0–100 range.</param>
    /// <param name="total">Total track duration in seconds.</param>
    /// <returns>The seek target clamped to the track.</returns>
    public static double PercentToPosition(double percent, double total)
    {
        if (total <= 0) return 0;
        var clamped = Math.Clamp(percent, 0, 100);
        return MidiPlaybackTimeline.ClampToDuration(total * clamped / 100.0, total);
    }

    /// <summary>
    /// Whether the seek slider can be dragged for the current playback state.
    /// </summary>
    /// <param name="hasTrack">Whether a track with a known duration is loaded.</param>
    /// <param name="isPlaying">Whether playback is currently running.</param>
    /// <param name="isPaused">Whether playback is paused.</param>
    /// <returns>True when the slider should accept drags.</returns>
    public static bool CanSeek(bool hasTrack, bool isPlaying, bool isPaused)
        => hasTrack && (isPlaying || isPaused);
}
