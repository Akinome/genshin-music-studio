using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class PlaybackProgressStateTests
{
    [Fact]
    public void FrameRefresh_AfterDirectoryProgressKeepsPlaylistDuration()
    {
        var state = new PlaybackProgressState();
        state.UpdateFromPlayer(total: 120);

        var duration = state.ResolveFrameDuration(
            playerDuration: 0,
            sheetDuration: 0);

        Assert.Equal(120, duration);
        Assert.Equal(25, state.CalculatePercent(position: 30, duration));
    }

    [Fact]
    public void FrameRefresh_UsesPlayerPlaylistDurationForDirectoryPlayback()
    {
        var state = new PlaybackProgressState();

        var duration = state.ResolveFrameDuration(
            playerDuration: 120,
            sheetDuration: 45);

        Assert.Equal(120, duration);
    }

    [Fact]
    public void PlayerEventAndFrameRefresh_UseTheSameProgressPercentage()
    {
        var state = new PlaybackProgressState();
        state.UpdateFromPlayer(total: 120);
        var eventDuration = state.ResolveFrameDuration(
            playerDuration: 120,
            sheetDuration: 0);
        var frameDuration = state.ResolveFrameDuration(
            playerDuration: 0,
            sheetDuration: 0);

        Assert.Equal(eventDuration, frameDuration);
        Assert.Equal(
            state.CalculatePercent(position: 30, eventDuration),
            state.CalculatePercent(position: 30, frameDuration));
    }

    [Fact]
    public void PercentToPosition_MapsSliderPercentToTimelineSeconds()
    {
        Assert.Equal(0, PlaybackProgressState.PercentToPosition(0, 120));
        Assert.Equal(30, PlaybackProgressState.PercentToPosition(25, 120));
        Assert.Equal(120, PlaybackProgressState.PercentToPosition(100, 120));
    }

    [Fact]
    public void PercentToPosition_ClampsOutOfRangeAndZeroDuration()
    {
        Assert.Equal(0, PlaybackProgressState.PercentToPosition(-10, 120));
        Assert.Equal(120, PlaybackProgressState.PercentToPosition(150, 120));
        Assert.Equal(0, PlaybackProgressState.PercentToPosition(50, 0));
    }

    [Fact]
    public void CanSeek_RequiresLoadedTrackAndActiveOrPausedPlayback()
    {
        Assert.False(PlaybackProgressState.CanSeek(
            hasTrack: false,
            isPlaying: true,
            isPaused: false));
        Assert.False(PlaybackProgressState.CanSeek(
            hasTrack: true,
            isPlaying: false,
            isPaused: false));
        Assert.True(PlaybackProgressState.CanSeek(
            hasTrack: true,
            isPlaying: true,
            isPaused: false));
        Assert.True(PlaybackProgressState.CanSeek(
            hasTrack: true,
            isPlaying: false,
            isPaused: true));
    }
}
