using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class GameKeyPitchVerificationTests
{
    private static readonly string[] Rows = { "QWERTYU", "ASDFGHJ", "ZXCVBNM" };

    [Fact]
    public void LyreLayout_GameKeyForPitch_MatchesKey21LayoutForInRangeKeys()
    {
        var lyre = new InstrumentLayout();
        for (var pitch = 48; pitch <= 83; pitch++)
        {
            Assert.Equal(Key21Layout.PhysicalKeyForPitch(pitch), lyre.GameKeyForPitch(pitch));
        }
    }

    [Theory]
    [InlineData(36)]
    [InlineData(47)]
    [InlineData(84)]
    [InlineData(96)]
    public void LyreLayout_GameKeyForPitch_SkipsOutOfRange(int pitch)
    {
        var lyre = new InstrumentLayout();
        Assert.Equal(string.Empty, lyre.GameKeyForPitch(pitch));
        Assert.False(lyre.IsPlayablePitch(pitch));
    }

    [Theory]
    [InlineData(48, "A")]
    [InlineData(50, "S")]
    [InlineData(60, "Q")]
    [InlineData(62, "W")]
    [InlineData(71, "U")]
    public void HornLayout_GameKeyForPitch_MapsFourteenKeys(int pitch, string expected)
    {
        var horn = InstrumentLayout.FromShape("genshin-2x7", false);
        Assert.Equal(expected, horn.GameKeyForPitch(pitch));
        Assert.True(horn.IsPlayablePitch(pitch));
    }

    [Theory]
    [InlineData(36)]
    [InlineData(72)]
    [InlineData(84)]
    public void HornLayout_GameKeyForPitch_SkipsOutOfRange(int pitch)
    {
        var horn = InstrumentLayout.FromShape("genshin-2x7", false);
        Assert.Equal(string.Empty, horn.GameKeyForPitch(pitch));
        Assert.False(horn.IsPlayablePitch(pitch));
    }

    [Theory]
    [InlineData(49, "S")]
    [InlineData(61, "W")]
    public void HornLayout_GameKeyForPitch_MapsChromaticToNearestKey(int pitch, string expected)
    {
        var horn = InstrumentLayout.FromShape("genshin-2x7", false);
        Assert.Equal(expected, horn.GameKeyForPitch(pitch));
    }

    [Theory]
    [InlineData(60, "A")]
    [InlineData(72, "Q")]
    [InlineData(83, "U")]
    public void HighHornLayout_GameKeyForPitch_MapsFourteenKeys(int pitch, string expected)
    {
        var high = InstrumentLayout.FromShape("genshin-2x7-high", true);
        Assert.Equal(expected, high.GameKeyForPitch(pitch));
        Assert.True(high.IsPlayablePitch(pitch));
    }

    [Theory]
    [InlineData(48)]
    [InlineData(84)]
    public void HighHornLayout_GameKeyForPitch_SkipsOutOfRange(int pitch)
    {
        var high = InstrumentLayout.FromShape("genshin-2x7-high", true);
        Assert.Equal(string.Empty, high.GameKeyForPitch(pitch));
        Assert.False(high.IsPlayablePitch(pitch));
    }

    [Fact]
    public void HighHornLayout_GameKeyForPitch_MapsChromaticToNearestKey()
    {
        var high = InstrumentLayout.FromShape("genshin-2x7-high", true);
        Assert.Equal("S", high.GameKeyForPitch(61));   // C#4 -> D4 (low octave) -> S
    }

    [Theory]
    [InlineData(72, "Q")]
    [InlineData(74, "W")]
    [InlineData(76, "I")]
    [InlineData(77, "O")]
    [InlineData(60, "A")]
    [InlineData(62, "S")]
    [InlineData(64, "K")]
    [InlineData(65, "L")]
    public void DrumLayout_GameKeyForPitch_UsesTheFourByTwoGrid(int pitch, string expected)
    {
        var drum = InstrumentLayout.FromShape("genshin-2x4", true);
        Assert.Equal(expected, drum.GameKeyForPitch(pitch));
    }

    [Theory]
    [InlineData(61)]
    [InlineData(48)]
    public void DrumLayout_GameKeyForPitch_SkipsNonDrumPitch(int pitch)
    {
        var drum = InstrumentLayout.FromShape("genshin-2x4", true);
        Assert.Equal(string.Empty, drum.GameKeyForPitch(pitch));
        Assert.False(drum.IsPlayablePitch(pitch));
    }

    [Theory]
    [InlineData("genshin-3x7", false)]
    [InlineData("genshin-2x7", false)]
    [InlineData("genshin-2x7-high", true)]
    [InlineData("genshin-2x4", true)]
    public void EveryShape_GameKeyMatchesLocalKeyIndex(string shape, bool byMidi)
    {
        var layout = InstrumentLayout.FromShape(shape, byMidi);
        for (var pitch = 0; pitch <= 127; pitch++)
        {
            var key = layout.GameKeyForPitch(pitch);
            if (key.Length == 0)
            {
                Assert.False(layout.IsPlayablePitch(pitch), shape + " pitch " + pitch);
                continue;
            }

            if (layout.IsDrumKit) continue;

            var expectedIndex = layout.KeyIndexForPitch(pitch);
            var actualIndex = -1;
            for (var row = 0; row < Rows.Length; row++)
            {
                var col = Rows[row].IndexOf(key, StringComparison.Ordinal);
                if (col >= 0) { actualIndex = row * 7 + col; break; }
            }
            Assert.Equal(expectedIndex, actualIndex);
        }
    }
}
