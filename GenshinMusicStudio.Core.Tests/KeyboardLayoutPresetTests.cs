using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class KeyboardLayoutPresetTests
{
    [Theory]
    [InlineData("full", 88, 21, 108)]
    [InlineData("lyre21", 21, 48, 83)]
    [InlineData("diatonic14-low", 14, 48, 71)]
    [InlineData("diatonic14-high", 14, 60, 83)]
    [InlineData("drum8", 8, 60, 77)]
    [InlineData("drum4", 4, 60, 65)]
    public void Find_ReturnsExpectedLayout(
        string id,
        int keyCount,
        int lowPitch,
        int highPitch)
    {
        var layout = KeyboardLayoutPresets.Find(id);

        Assert.Equal(keyCount, layout.KeyPitches.Count);
        Assert.Equal(lowPitch, layout.LowPitch);
        Assert.Equal(highPitch, layout.HighPitch);
        Assert.Equal(lowPitch, layout.KeyPitches[0]);
        Assert.Equal(highPitch, layout.KeyPitches[^1]);
    }

    [Fact]
    public void Find_FallsBackToFullMidi()
    {
        Assert.Same(KeyboardLayoutPresets.FullMidi, KeyboardLayoutPresets.Find("missing"));
    }

    [Theory]
    [InlineData(61, 60)]
    [InlineData(86, 74)]
    [InlineData(36, 48)]
    public void Lyre21FoldPitch_PrefersTheSamePitchClass(int pitch, int expected)
    {
        Assert.Equal(expected, KeyboardLayoutPresets.Lyre21.FoldPitch(pitch));
    }

    [Fact]
    public void ContainsPitch_UsesExactKeysWithoutHiddenFolding()
    {
        Assert.True(KeyboardLayoutPresets.Lyre21.ContainsPitch(48));
        Assert.False(KeyboardLayoutPresets.Lyre21.ContainsPitch(49));
        Assert.False(KeyboardLayoutPresets.Lyre21.ContainsPitch(84));
    }

    [Theory]
    [InlineData("diatonic14-low", 48, "A")]
    [InlineData("diatonic14-low", 50, "S")]
    [InlineData("diatonic14-low", 59, "J")]
    [InlineData("diatonic14-low", 60, "Q")]
    [InlineData("diatonic14-low", 62, "W")]
    [InlineData("diatonic14-low", 71, "U")]
    [InlineData("diatonic14-high", 60, "A")]
    [InlineData("diatonic14-high", 71, "J")]
    [InlineData("diatonic14-high", 72, "Q")]
    [InlineData("diatonic14-high", 83, "U")]
    public void GameKeyForPitch_FourteenKey_MatchesTheInGameTwoRows(
        string id,
        int pitch,
        string expected)
    {
        Assert.Equal(expected, KeyboardLayoutPresets.Find(id).GameKeyForPitch(pitch));
    }

    [Theory]
    [InlineData(48, "Z")]
    [InlineData(60, "A")]
    [InlineData(72, "Q")]
    [InlineData(83, "U")]
    public void GameKeyForPitch_Lyre21_KeepsTheThreeRows(int pitch, string expected)
    {
        Assert.Equal(expected, KeyboardLayoutPresets.Lyre21.GameKeyForPitch(pitch));
    }

    [Theory]
    [InlineData(60, "A")]
    [InlineData(62, "S")]
    [InlineData(64, "K")]
    [InlineData(65, "L")]
    [InlineData(72, "Q")]
    [InlineData(74, "W")]
    [InlineData(76, "I")]
    [InlineData(77, "O")]
    public void GameKeyForPitch_Drum8_UsesTheTwoPads(int pitch, string expected)
    {
        Assert.Equal(expected, KeyboardLayoutPresets.Drum8.GameKeyForPitch(pitch));
    }

    [Theory]
    [InlineData(60, "A")]
    [InlineData(62, "S")]
    [InlineData(64, "K")]
    [InlineData(65, "L")]
    public void GameKeyForPitch_Drum4_UsesTheSingleRow(int pitch, string expected)
    {
        Assert.Equal(expected, KeyboardLayoutPresets.Drum4.GameKeyForPitch(pitch));
    }

    [Fact]
    public void GameKeyForPitch_Drum4_IgnoresTheRightPad()
    {
        Assert.Equal(string.Empty, KeyboardLayoutPresets.Drum4.GameKeyForPitch(72));
        Assert.Equal(string.Empty, KeyboardLayoutPresets.Drum4.GameKeyForPitch(77));
    }

    [Theory]
    [InlineData(48, "Z")]
    [InlineData(60, "A")]
    [InlineData(72, "Q")]
    public void GameKeyForPitch_FullMidi_KeepsTheLyreLabelsAsReference(
        int pitch,
        string expected)
    {
        Assert.Equal(expected, KeyboardLayoutPresets.FullMidi.GameKeyForPitch(pitch));
    }

    [Fact]
    public void GameKeyForPitch_FullMidi_OutsideLyre_IsEmpty()
    {
        Assert.Equal(string.Empty, KeyboardLayoutPresets.FullMidi.GameKeyForPitch(21));
        Assert.Equal(string.Empty, KeyboardLayoutPresets.FullMidi.GameKeyForPitch(84));
        Assert.Equal(string.Empty, KeyboardLayoutPresets.FullMidi.GameKeyForPitch(108));
    }

    [Fact]
    public void GameKeyForIndex_FullMidi_DoesNotFoldPitchesOutsideTheLyre()
    {
        var full = KeyboardLayoutPresets.FullMidi;
        for (var index = 0; index < full.KeyPitches.Count; index++)
        {
            var pitch = full.KeyPitches[index];
            var expected = MidiPlayabilityCalculator.IsDirectLyrePitch(pitch)
                ? Key21Layout.PhysicalKeyForPitch(pitch)
                : string.Empty;
            Assert.Equal(expected, full.GameKeyForIndex(index));
        }
    }

    [Fact]
    public void GameKeyForPitch_OutsideTheLayout_IsEmpty()
    {
        Assert.Equal(string.Empty, KeyboardLayoutPresets.Diatonic14Low.GameKeyForPitch(72));
    }
}
