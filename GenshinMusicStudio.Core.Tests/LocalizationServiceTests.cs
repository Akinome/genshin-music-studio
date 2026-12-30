using System.Text.RegularExpressions;
using GenshinMusicStudio.Core.Localization;
using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class LocalizationServiceTests
{
    [Fact]
    public void AllTablesHaveIdenticalKeysAndPlaceholders()
    {
        var zh = LocalizationService.GetTable("zh-CN");
        var en = LocalizationService.GetTable("en-US");
        var ja = LocalizationService.GetTable("ja-JP");

        Assert.True(zh.Count > 350);
        Assert.Equal(zh.Keys.OrderBy(k => k), en.Keys.OrderBy(k => k));
        Assert.Equal(zh.Keys.OrderBy(k => k), ja.Keys.OrderBy(k => k));

        foreach (var key in zh.Keys)
        {
            Assert.False(string.IsNullOrWhiteSpace(zh[key]), $"zh empty: {key}");
            Assert.False(string.IsNullOrWhiteSpace(en[key]), $"en empty: {key}");
            Assert.False(string.IsNullOrWhiteSpace(ja[key]), $"ja empty: {key}");

            Assert.True(
                Placeholders(zh[key]).SequenceEqual(Placeholders(en[key])),
                $"en placeholders mismatch for {key}: {zh[key]} vs {en[key]}");
            Assert.True(
                Placeholders(zh[key]).SequenceEqual(Placeholders(ja[key])),
                $"ja placeholders mismatch for {key}: {zh[key]} vs {ja[key]}");
        }
    }

    [Fact]
    public void EnglishAndJapaneseHaveNoLeftoverChineseSpecificPhrases()
    {
        var en = LocalizationService.GetTable("en-US");
        var ja = LocalizationService.GetTable("ja-JP");

        foreach (var (key, value) in en)
        {
            // Bilibili keyword and "UP主 - 标题" naming convention intentionally keep Chinese terms.
            if (key is "dl.appendYuanQin" or "dl.searchHint" or "dl.searchPlaceholder" or "env.langZh" or "env.langJa") continue;
            Assert.False(Regex.IsMatch(value, "[\\u4e00-\\u9fff]"), $"Unexpected CJK in en key {key}: {value}");
        }

        foreach (var value in ja.Values)
        {
            Assert.DoesNotContain("扒譜", value);
        }
    }

    [Fact]
    public void SetLanguageSwitchesTablesAndNormalizesAliases()
    {
        try
        {
            Assert.True(LocalizationService.SetLanguage("en"));
            Assert.Equal("en-US", LocalizationService.CurrentLanguage);
            Assert.Equal("Ready", LocalizationService.T("status.ready"));
            Assert.Equal("Missing link", LocalizationService.T("dl.missingLink"));
            Assert.False(LocalizationService.SetLanguage("en-US"));

            LocalizationService.SetLanguage("ja-JP");
            Assert.Equal("準備完了", LocalizationService.T("status.ready"));
            Assert.Equal(LocalizationService.T("common.ok"), LocalizationService.T("common.ok"));
            Assert.Equal("???-not-a-key", LocalizationService.T("???-not-a-key"));
        }
        finally
        {
            LocalizationService.SetLanguage("zh-CN");
        }
        Assert.Equal("就绪", LocalizationService.T("status.ready"));
    }

    [Fact]
    public void FormatPlaySupportsAllLanguages()
    {
        Assert.Equal("1.5 万播放", BilibiliUtility.FormatPlay(15000, "zh-CN"));
        Assert.Equal("15.0K views", BilibiliUtility.FormatPlay(15000, "en-US"));
        Assert.Equal("1.2M views", BilibiliUtility.FormatPlay(1_200_000, "en-US"));
        Assert.Equal("1.5 万回再生", BilibiliUtility.FormatPlay(15000, "ja-JP"));
    }

    private static string[] Placeholders(string value)
        => Regex.Matches(value, @"\{\d+(?::[^}]+)?\}")
            .Select(m => m.Value)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();
}
