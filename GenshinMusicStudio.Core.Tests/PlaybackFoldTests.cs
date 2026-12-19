using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class PlaybackFoldTests
{
    [Fact]
    public void ApplyAll_LeavesInRangeNotesUntouched()
    {
        var layout = InstrumentLayout.FromShape("genshin-2x7", false);
        var events = new[]
        {
            new MidiPlaybackEvent(0.0, true, 48, 96),
            new MidiPlaybackEvent(0.5, false, 48, 0),
            new MidiPlaybackEvent(1.0, true, 71, 80),
        };

        var folded = PlaybackFold.ApplyAll(events, layout);

        Assert.Equal(events, folded);
    }

    [Fact]
    public void ApplyAll_FoldsOutOfRangeNotesAndKeepsTiming()
    {
        var layout = InstrumentLayout.FromShape("genshin-2x7", false);
        var events = new[]
        {
            new MidiPlaybackEvent(0.0, true, 36, 96),   // C2 -> C3 (A)
            new MidiPlaybackEvent(0.5, false, 36, 0),
            new MidiPlaybackEvent(1.0, true, 84, 96),   // C6 -> C4 (Q)
            new MidiPlaybackEvent(1.5, false, 84, 0),
        };

        var folded = PlaybackFold.ApplyAll(events, layout);

        Assert.Equal(new[] { 48, 48, 60, 60 }, folded.Select(item => item.Pitch));
        Assert.Equal(events.Select(item => item.Time), folded.Select(item => item.Time));
        Assert.Equal(events.Select(item => item.IsOn), folded.Select(item => item.IsOn));
    }

    [Fact]
    public void ApplyAll_WithoutLayout_UsesTheLyreRange()
    {
        var events = new[]
        {
            new MidiPlaybackEvent(0.0, true, 24, 96),
            new MidiPlaybackEvent(0.5, false, 24, 0),
            new MidiPlaybackEvent(1.0, true, 96, 96),
            new MidiPlaybackEvent(1.5, false, 96, 0),
        };

        var folded = PlaybackFold.ApplyAll(events, null);

        Assert.Equal(new[] { 48, 48, 72, 72 }, folded.Select(item => item.Pitch));
    }

    [Fact]
    public void ApplyAll_FoldedNotesProduceGameKeys()
    {
        var layout = InstrumentLayout.FromShape("genshin-2x7", false);
        var events = new[]
        {
            new MidiPlaybackEvent(0.0, true, 36, 96),   // out of range
            new MidiPlaybackEvent(0.5, false, 36, 0),
        };

        var timeline = GameKeyTimeline.Normalize(
            PlaybackFold.ApplyAll(events, layout),
            layout);

        // Before folding this pitch was dropped; now it plays the nearest key.
        Assert.Equal(2, timeline.Count);
        Assert.Equal(48, timeline[0].Pitch);
        Assert.Equal("A", layout.GameKeyForPitch(timeline[0].Pitch));
    }
}
