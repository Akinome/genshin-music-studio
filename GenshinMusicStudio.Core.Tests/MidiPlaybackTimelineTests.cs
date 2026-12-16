using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class MidiPlaybackTimelineTests
{
    [Fact]
    public void IsEventDue_ResumedClockDoesNotEmitFutureEventsImmediately()
    {
        Assert.False(MidiPlaybackTimeline.IsEventDue(
            eventTime: 40.0,
            startFrom: 36.0,
            elapsed: 0.05));
    }

    [Fact]
    public void IsEventDue_EmitsEventWhenItsRelativeTimeArrives()
    {
        Assert.True(MidiPlaybackTimeline.IsEventDue(
            eventTime: 36.1,
            startFrom: 36.0,
            elapsed: 0.1));
    }

    [Fact]
    public void ClampToDuration_StopsPositionAtTrackEnd()
    {
        Assert.Equal(114.0, MidiPlaybackTimeline.ClampToDuration(120.0, 114.0));
        Assert.Equal(95.0, MidiPlaybackTimeline.ClampToDuration(95.0, 114.0));
    }

    [Fact]
    public void ActiveNotesAt_ReturnsNotesStillHeldAtSeekPosition()
    {
        var events = new[]
        {
            new MidiPlaybackEvent(1.0, true, 60, 90),
            new MidiPlaybackEvent(2.0, true, 64, 80),
            new MidiPlaybackEvent(3.0, false, 60, 0),
        };

        var active = MidiPlaybackTimeline.ActiveNotesAt(events, position: 4.0);

        var note = Assert.Single(active);
        Assert.Equal(64, note.Pitch);
        Assert.Equal(80, note.Velocity);
    }

    [Fact]
    public void ActiveNotesAt_CountsOverlappingNotesOnTheSamePitch()
    {
        var events = new[]
        {
            new MidiPlaybackEvent(1.0, true, 60, 90),
            new MidiPlaybackEvent(2.0, true, 60, 70),
            new MidiPlaybackEvent(3.0, false, 60, 0),
            new MidiPlaybackEvent(5.0, false, 60, 0),
        };

        Assert.Single(MidiPlaybackTimeline.ActiveNotesAt(events, position: 4.0));
        Assert.Empty(MidiPlaybackTimeline.ActiveNotesAt(events, position: 6.0));
    }

    [Fact]
    public void ActiveNotesAt_LeavesLookbackWindowForTheScheduler()
    {
        var events = new[]
        {
            new MidiPlaybackEvent(9.98, true, 60, 90),
        };

        Assert.Empty(MidiPlaybackTimeline.ActiveNotesAt(events, position: 10.0));
    }

    [Fact]
    public void ActiveNotesAt_BeforeStartReturnsEmpty()
    {
        var events = new[]
        {
            new MidiPlaybackEvent(0.0, true, 60, 90),
        };

        Assert.Empty(MidiPlaybackTimeline.ActiveNotesAt(events, position: 0.0));
        Assert.Empty(MidiPlaybackTimeline.ActiveNotesAt(events, position: -1.0));
    }
}
