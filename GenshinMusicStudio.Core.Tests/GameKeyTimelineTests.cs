using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class GameKeyTimelineTests
{
    [Fact]
    public void Normalize_RetriggersOverlappingNotesOnTheSameKey()
    {
        var events = new[]
        {
            On(0.0, 60),
            On(1.0, 60),
            Off(2.0, 60),
            Off(3.0, 60),
        };

        var result = GameKeyTimeline.Normalize(events);

        Assert.Equal(4, result.Count);
        Assert.Equal((0.0, true), (result[0].Time, result[0].IsOn));
        Assert.Equal((0.97, false), (result[1].Time, result[1].IsOn));
        Assert.Equal((1.0, true), (result[2].Time, result[2].IsOn));
        Assert.Equal((3.0, false), (result[3].Time, result[3].IsOn));
    }

    [Fact]
    public void Normalize_KeepsNonOverlappingNotesUnchanged()
    {
        var events = new[]
        {
            On(0.0, 60),
            Off(0.5, 60),
            On(1.0, 60),
            Off(1.5, 60),
        };

        var result = GameKeyTimeline.Normalize(events);

        Assert.Equal(events, result);
    }

    [Fact]
    public void Normalize_UsesPressTimeWhenThereIsNoRoomForTheFullGap()
    {
        var events = new[]
        {
            On(0.0, 60),
            On(0.010, 60),
            Off(0.2, 60),
        };

        var result = GameKeyTimeline.Normalize(events);

        Assert.Equal(3, result.Count);
        Assert.Equal(0.010, result[1].Time, 6);
        Assert.False(result[1].IsOn);
        Assert.Equal(0.030, result[2].Time, 6);
        Assert.True(result[2].IsOn);
    }

    [Fact]
    public void Normalize_MovesReleaseAheadOfPressAtTheSameTimestamp()
    {
        var events = new[]
        {
            On(0.0, 60),
            Off(1.0, 60),
            On(1.0, 60),
            Off(2.0, 60),
        };

        var result = GameKeyTimeline.Normalize(events);

        Assert.Equal(new[] { true, false, true, false }, result.Select(item => item.IsOn));
        Assert.Equal(0.97, result[1].Time, 6);
        Assert.Equal(1.0, result[2].Time, 6);
    }

    [Fact]
    public void Normalize_DoesNotMoveReleaseBeforeThePreviousPress()
    {
        var events = new[]
        {
            On(0.98, 60),
            Off(1.0, 60),
            On(1.0, 60),
            Off(2.0, 60),
        };

        var result = GameKeyTimeline.Normalize(events);

        Assert.Equal(1.0, result[1].Time, 6);
        Assert.False(result[1].IsOn);
        Assert.Equal(1.01, result[2].Time, 6);
        Assert.True(result[2].IsOn);
    }

    [Fact]
    public void Normalize_SpacesDifferentKeysThatWouldShareTheSameGameFrame()
    {
        var events = new[]
        {
            On(10.0, 60),
            On(10.0, 62),
            On(10.010, 64),
            Off(11.0, 60),
            Off(11.0, 62),
            Off(11.0, 64),
        };

        var result = GameKeyTimeline.Normalize(events);
        var downTimes = result.Where(item => item.IsOn).Select(item => item.Time).ToArray();

        Assert.Equal(10.0, downTimes[0], 6);
        Assert.Equal(10.03, downTimes[1], 6);
        Assert.Equal(10.06, downTimes[2], 6);
    }

    [Fact]
    public void Normalize_HandlesDifferentKeysIndependently()
    {
        var events = new[]
        {
            On(0.0, 60),
            On(0.1, 62),
            Off(0.2, 60),
            Off(0.3, 62),
        };

        var result = GameKeyTimeline.Normalize(events);

        Assert.Equal(events, result);
    }

    [Fact]
    public void Normalize_DropsEveryStaleReleaseInAnOverlapChain()
    {
        var events = new[]
        {
            On(0.0, 60),
            On(1.0, 60),
            On(2.0, 60),
            Off(3.0, 60),
            Off(4.0, 60),
            Off(5.0, 60),
        };

        var result = GameKeyTimeline.Normalize(events);

        Assert.Equal(6, result.Count);
        Assert.False(result[1].IsOn);
        Assert.True(result[2].IsOn);
        Assert.False(result[3].IsOn);
        Assert.True(result[4].IsOn);
        Assert.Equal(5.0, result[5].Time, 6);
        Assert.False(result[5].IsOn);
    }

    [Fact]
    public void Normalize_IgnoresAReleaseWithoutAnActivePress()
    {
        var result = GameKeyTimeline.Normalize(new[] { Off(0.0, 60) });

        Assert.Empty(result);
    }

    [Fact]
    public void Normalize_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => GameKeyTimeline.Normalize(null!));
    }

    [Fact]
    public void Normalize_WithFourteenKeyLayout_KeepsLowOctaveOnHomeRow()
    {
        // genshin-2x7: C3-B4 (48-71), low octave -> A row, high octave -> Q row.
        var layout = InstrumentLayout.FromShape("genshin-2x7", false);
        var events = new[]
        {
            On(0.0, 48),   // C3 -> A
            On(0.1, 60),   // C4 -> Q
            Off(0.2, 48),
            Off(0.3, 60),
        };

        var result = GameKeyTimeline.Normalize(events, layout);

        // Both notes must survive; no collapse into a single key.
        Assert.Equal(events, result);
    }

    [Theory]
    [InlineData(72)]   // C5 above the horn range
    [InlineData(36)]   // C2 below the horn range
    public void Normalize_WithFourteenKeyLayout_DropsOutOfRangePitch(int pitch)
    {
        var layout = InstrumentLayout.FromShape("genshin-2x7", false);

        var result = GameKeyTimeline.Normalize(new[] { On(0.0, pitch) }, layout);

        Assert.Empty(result);
    }

    [Theory]
    [InlineData(36)]
    [InlineData(84)]
    public void Normalize_DefaultLyre_DropsOutOfRangePitch(int pitch)
    {
        var result = GameKeyTimeline.Normalize(new[] { On(0.0, pitch) });

        Assert.Empty(result);
    }

    [Fact]
    public void Normalize_WithDrumLayout_UsesTheFourByTwoGrid()
    {
        var layout = InstrumentLayout.FromShape("genshin-2x4", true);
        var events = new[]
        {
            On(0.0, 60),   // low row, first column -> A
            On(0.1, 72),   // high row, first column -> Q
            Off(0.2, 60),
            Off(0.3, 72),
        };

        var result = GameKeyTimeline.Normalize(events, layout);

        Assert.Equal(events, result);
    }

    private static MidiPlaybackEvent On(double time, int pitch) =>
        new(time, true, pitch, 96);

    private static MidiPlaybackEvent Off(double time, int pitch) =>
        new(time, false, pitch, 0);
}
