using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class DurationTextParserTests
{
    [Theory]
    [InlineData("90", 90.0)]
    [InlineData("29.96", 29.96)]
    [InlineData("29,96", 29.96)]
    [InlineData("90秒", 90.0)]
    [InlineData("90s", 90.0)]
    [InlineData("90 s", 90.0)]
    [InlineData("1.5秒", 1.5)]
    [InlineData("1分30秒", 90.0)]
    [InlineData("1m30s", 90.0)]
    [InlineData("1m 30s", 90.0)]
    [InlineData("2分钟", 120.0)]
    [InlineData("2min", 120.0)]
    [InlineData("1.5m", 90.0)]
    [InlineData("1小时2分3秒", 3723.0)]
    [InlineData("1h2m3s", 3723.0)]
    [InlineData("1:30", 90.0)]
    [InlineData("01:02.5", 62.5)]
    [InlineData("1:00:30", 3630.0)]
    [InlineData("500ms", 0.5)]
    [InlineData("500毫秒", 0.5)]
    public void TryParseSeconds_ParsesSupportedFormats(string input, double expected)
    {
        Assert.True(DurationTextParser.TryParseSeconds(input, out var seconds), $"Failed to parse: {input}");
        Assert.Equal(expected, seconds, 6);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("1:75")]
    [InlineData("1abc")]
    [InlineData("12秒xyz")]
    [InlineData("1/2")]
    [InlineData("-5")]
    public void TryParseSeconds_RejectsInvalidInput(string input)
    {
        Assert.False(DurationTextParser.TryParseSeconds(input, out _));
    }

    [Theory]
    [InlineData("200", true)]
    [InlineData("1.5", true)]
    [InlineData("1,5", true)]
    [InlineData(" 42 ", true)]
    [InlineData("1.2.3", false)]
    [InlineData("1:30", false)]
    [InlineData("90s", false)]
    [InlineData("1m30s", false)]
    [InlineData("", false)]
    [InlineData("abc", false)]
    public void IsPlainNumber_OnlyAcceptsPlainNumericText(string input, bool expected)
    {
        Assert.Equal(expected, DurationTextParser.IsPlainNumber(input));
    }
}
