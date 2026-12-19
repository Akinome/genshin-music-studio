using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class InstrumentLayoutTests
{
    [Fact]
    public void DefaultLayout_ExposesThreeOctaves()
    {
        var layout = new InstrumentLayout();

        Assert.Equal(3, layout.Octaves);
        Assert.Equal(7, layout.Columns);
        Assert.Equal(21, layout.KeyCount);
        Assert.Equal(48, layout.LowPitch);
        Assert.Equal(83, layout.HighPitch);
        Assert.Equal(2, layout.TopOctave);
        Assert.False(layout.IsDrumKit);
        Assert.False(layout.ByMidiName);
    }

    [Theory]
    [InlineData("genshin-2x7", false, 2, 0, 14, 48, 71)]
    [InlineData("genshin-2x7-high", true, 2, 1, 14, 60, 83)]
    [InlineData("unknown", false, 3, 0, 21, 48, 83)]
    public void FromShape_CreatesExpectedMelodicLayout(
        string shape,
        bool byMidiName,
        int octaves,
        int lowOctave,
        int keyCount,
        int lowPitch,
        int highPitch)
    {
        var layout = InstrumentLayout.FromShape(shape, byMidiName);

        Assert.Equal(octaves, layout.Octaves);
        Assert.Equal(lowOctave, layout.LowOctave);
        Assert.Equal(byMidiName, layout.ByMidiName);
        Assert.Equal(keyCount, layout.KeyCount);
        Assert.Equal(lowPitch, layout.LowPitch);
        Assert.Equal(highPitch, layout.HighPitch);
        Assert.Equal(7, layout.Columns);
    }

    [Fact]
    public void FromShape_CreatesDrumLayout()
    {
        var layout = InstrumentLayout.FromShape("genshin-2x4", true);

        Assert.True(layout.IsDrumKit);
        Assert.Equal(4, layout.Columns);
        Assert.Equal(8, layout.KeyCount);
    }

    [Fact]
    public void FromShape_CreatesFourKeyDrumLayout()
    {
        var layout = InstrumentLayout.FromShape("genshin-1x4", true);

        Assert.True(layout.IsDrumKit);
        Assert.Equal(1, layout.DrumPadCount);
        Assert.Equal(4, layout.KeyCount);
        Assert.Equal(4, layout.Columns);
    }

    [Fact]
    public void DrumSampleIndexes_FourKeyKit_ReusesKaAndDonSamples()
    {
        var layout = InstrumentLayout.FromShape("genshin-1x4", true);

        // A and L both play ka; S and K both play don.
        Assert.Equal(new[] { 0, 1, 1, 0 }, layout.DrumSampleIndexes);
    }

    [Fact]
    public void FourKeyDrum_NumberedSamples_MapSameKeysAsMidiNamedSamples()
    {
        // Instrument folders with 0.mp3/1.mp3 (both festival and banquet drum)
        // are detected as numbered samples instead of MIDI-pitch names.
        var layout = InstrumentLayout.FromShape("genshin-1x4", false);

        Assert.True(layout.IsDrumKit);
        Assert.Equal(1, layout.DrumPadCount);
        Assert.Equal(4, layout.KeyCount);
        Assert.Equal(new[] { 0, 1, 1, 0 }, layout.DrumSampleIndexes);
        Assert.Equal("A", layout.GameKeyForPitch(60));
        Assert.Equal("S", layout.GameKeyForPitch(62));
        Assert.Equal("K", layout.GameKeyForPitch(64));
        Assert.Equal("L", layout.GameKeyForPitch(65));
    }

    [Fact]
    public void DrumSampleIndexes_EightKeyKit_UsesOneSamplePerKey()
    {
        var layout = InstrumentLayout.FromShape("genshin-2x4", true);

        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, layout.DrumSampleIndexes);
    }

    [Fact]
    public void PitchForKeyIndex_FourKeyDrum_ReturnsTheSingleRowPitches()
    {
        var layout = InstrumentLayout.FromShape("genshin-1x4", true);

        var pitches = Enumerable.Range(0, layout.KeyCount)
            .Select(layout.PitchForKeyIndex)
            .ToArray();

        Assert.Equal(new[] { 60, 62, 64, 65 }, pitches);
        Assert.All(pitches, pitch => Assert.True(layout.IsPlayablePitch(pitch)));
    }

    [Fact]
    public void PitchForKeyIndex_EightKeyDrum_ReturnsLowThenHighRows()
    {
        var layout = InstrumentLayout.FromShape("genshin-2x4", true);

        var pitches = Enumerable.Range(0, layout.KeyCount)
            .Select(layout.PitchForKeyIndex)
            .ToArray();

        Assert.Equal(new[] { 60, 62, 64, 65, 72, 74, 76, 77 }, pitches);
        Assert.All(pitches, pitch => Assert.True(layout.IsPlayablePitch(pitch)));
    }

    [Theory]
    [InlineData(60, "A")]
    [InlineData(62, "S")]
    [InlineData(64, "K")]
    [InlineData(65, "L")]
    public void FourKeyDrum_GameKeyForPitch_UsesTheSingleRow(int pitch, string expected)
    {
        var layout = InstrumentLayout.FromShape("genshin-1x4", true);

        Assert.Equal(expected, layout.GameKeyForPitch(pitch));
    }

    [Theory]
    [InlineData(72)]
    [InlineData(77)]
    public void FourKeyDrum_SkipsTheRightPad(int pitch)
    {
        var layout = InstrumentLayout.FromShape("genshin-1x4", true);

        Assert.False(layout.IsPlayablePitch(pitch));
        Assert.Equal(string.Empty, layout.GameKeyForPitch(pitch));
    }

    [Theory]
    [InlineData(36, 48)]
    [InlineData(95, 83)]
    public void FoldPitch_StaysInsideConfiguredRange(int pitch, int expected)
    {
        var layout = new InstrumentLayout();

        Assert.Equal(expected, layout.FoldPitch(pitch));
    }

    [Theory]
    [InlineData(48, 14)]
    [InlineData(60, 7)]
    [InlineData(72, 0)]
    public void KeyIndexForPitch_MapsFromTopToBottom(int pitch, int expected)
    {
        var layout = new InstrumentLayout();

        Assert.Equal(expected, layout.KeyIndexForPitch(pitch));
    }

    [Theory]
    [InlineData(0, 72)]
    [InlineData(7, 60)]
    [InlineData(14, 48)]
    public void PitchForKeyIndex_RoundTripsTheDiatonicLayout(int keyIndex, int expected)
    {
        var layout = new InstrumentLayout();

        Assert.Equal(expected, layout.PitchForKeyIndex(keyIndex));
    }

    [Theory]
    [InlineData(60, 0)]
    [InlineData(61, 0)]
    [InlineData(66, 3)]
    [InlineData(90, 3)]
    public void KeyIndexForPitch_ChoosesNearestDrum(int pitch, int expected)
    {
        var layout = InstrumentLayout.FromShape("genshin-2x4", false);

        Assert.Equal(expected, layout.KeyIndexForPitch(pitch));
    }

    [Theory]
    [InlineData(48, "Z")]
    [InlineData(60, "A")]
    [InlineData(72, "Q")]
    public void GameKeyForPitch_ThreeOctaveLyre_MatchesKey21Layout(int pitch, string expected)
    {
        var layout = new InstrumentLayout();

        Assert.Equal(expected, layout.GameKeyForPitch(pitch));
    }

    [Theory]
    [InlineData(48, "A")]   // C3 -> home row
    [InlineData(60, "Q")]   // C4 -> top row
    [InlineData(71, "U")]   // B4 -> top row
    public void GameKeyForPitch_TwoOctaveLayout_StaysInsideItsTwoRows(int pitch, string expected)
    {
        var layout = InstrumentLayout.FromShape("genshin-2x7", false);

        Assert.Equal(expected, layout.GameKeyForPitch(pitch));
    }

    [Theory]
    [InlineData(36)]   // C2 below the horn range
    [InlineData(72)]   // C5 above the horn range
    [InlineData(84)]   // C6 above the horn range
    public void GameKeyForPitch_TwoOctaveLayout_SkipsOutOfRange(int pitch)
    {
        var layout = InstrumentLayout.FromShape("genshin-2x7", false);

        Assert.Equal(string.Empty, layout.GameKeyForPitch(pitch));
        Assert.False(layout.IsPlayablePitch(pitch));
    }

    [Theory]
    [InlineData(49, "S")]   // C#3 maps to D3 -> S
    [InlineData(61, "W")]   // C#4 maps to D4 -> W
    public void GameKeyForPitch_TwoOctaveLayout_MapsChromaticToNearestKey(int pitch, string expected)
    {
        var layout = InstrumentLayout.FromShape("genshin-2x7", false);

        Assert.Equal(expected, layout.GameKeyForPitch(pitch));
        Assert.True(layout.IsPlayablePitch(pitch));
    }

    [Fact]
    public void IsPlayablePitch_AcceptsInRangePitchesOnly()
    {
        var lyre = new InstrumentLayout();
        Assert.True(lyre.IsPlayablePitch(48));
        Assert.True(lyre.IsPlayablePitch(83));
        Assert.True(lyre.IsPlayablePitch(49));   // chromatic inside the range
        Assert.False(lyre.IsPlayablePitch(47));
        Assert.False(lyre.IsPlayablePitch(84));
    }

    [Fact]
    public void IsExactPlayablePitch_ThreeOctaveLyre_MatchesDirectLyrePlayability()
    {
        var layout = new InstrumentLayout();

        for (var pitch = 0; pitch <= 127; pitch++)
        {
            Assert.Equal(
                MidiPlayabilityCalculator.IsDirectLyrePitch(pitch),
                layout.IsExactPlayablePitch(pitch));
        }
    }

    [Theory]
    [InlineData(48, true)]
    [InlineData(49, false)]
    [InlineData(71, true)]
    [InlineData(72, false)]
    public void IsExactPlayablePitch_FourteenKeyLowRange_RejectsChromaticAndOutOfRange(
        int pitch,
        bool expected)
    {
        var layout = InstrumentLayout.FromShape("genshin-2x7", false);

        Assert.Equal(expected, layout.IsExactPlayablePitch(pitch));
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(61, false)]
    [InlineData(83, true)]
    [InlineData(59, false)]
    public void IsExactPlayablePitch_FourteenKeyHighRange_RejectsChromaticAndOutOfRange(
        int pitch,
        bool expected)
    {
        var layout = InstrumentLayout.FromShape("genshin-2x7-high", false);

        Assert.Equal(expected, layout.IsExactPlayablePitch(pitch));
    }

    [Theory]
    [InlineData("genshin-2x4", 60, true)]
    [InlineData("genshin-2x4", 61, false)]
    [InlineData("genshin-2x4", 77, true)]
    [InlineData("genshin-2x4", 78, false)]
    [InlineData("genshin-1x4", 65, true)]
    [InlineData("genshin-1x4", 72, false)]
    public void IsExactPlayablePitch_DrumLayout_AcceptsOnlyItsPads(
        string shape,
        int pitch,
        bool expected)
    {
        var layout = InstrumentLayout.FromShape(shape, true);

        Assert.Equal(expected, layout.IsExactPlayablePitch(pitch));
    }

    [Theory]
    [InlineData(60, "A")]
    [InlineData(72, "Q")]
    public void GameKeyForPitch_DrumKit_UsesTheGrid(int pitch, string expected)
    {
        var layout = InstrumentLayout.FromShape("genshin-2x4", true);

        Assert.Equal(expected, layout.GameKeyForPitch(pitch));
    }

    [Theory]
    [InlineData(36, 48)]   // C2 -> C3
    [InlineData(84, 60)]   // C6 -> C4
    [InlineData(49, 49)]   // C#3 stays, the key press maps to D3
    [InlineData(60, 60)]   // in range -> unchanged
    public void FoldToKey_TwoOctaveHorn_ReturnsPlayablePitch(int pitch, int expected)
    {
        var layout = InstrumentLayout.FromShape("genshin-2x7", false);

        var folded = layout.FoldToKey(pitch);

        Assert.Equal(expected, folded);
        Assert.True(layout.IsPlayablePitch(folded));
    }

    [Theory]
    [InlineData(36, 48)]   // C2 -> C3
    [InlineData(96, 72)]   // C7 -> C5
    [InlineData(60, 60)]   // in range -> unchanged
    [InlineData(83, 83)]   // B5 stays
    public void FoldToKey_ThreeOctaveLyre_MatchesKey21Layout(int pitch, int expected)
    {
        var layout = new InstrumentLayout();

        Assert.Equal(expected, layout.FoldToKey(pitch));
        Assert.Equal(Key21Layout.FoldToKey(pitch), layout.FoldToKey(pitch));
    }

    [Fact]
    public void FoldToKey_DrumKit_ReturnsADrumPitch()
    {
        var layout = InstrumentLayout.FromShape("genshin-2x4", true);

        var folded = layout.FoldToKey(66);

        Assert.True(layout.IsPlayablePitch(folded));
        Assert.Equal(65, folded);
        Assert.Equal(64, layout.FoldToKey(64));
        Assert.Equal(60, layout.FoldToKey(24));
    }

    [Theory]
    [InlineData(36, 48)]
    [InlineData(96, 72)]
    [InlineData(60, 60)]
    [InlineData(47, 59)]   // B2 -> B3 keeps the pitch class
    public void Key21Layout_FoldToKey_StaysInsideRange(int pitch, int expected)
    {
        Assert.Equal(expected, Key21Layout.FoldToKey(pitch));
        Assert.True(Key21Layout.IsPlayablePitch(Key21Layout.FoldToKey(pitch)));
    }

}
