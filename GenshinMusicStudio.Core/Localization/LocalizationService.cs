using System.Globalization;

#pragma warning disable CS1591

namespace GenshinMusicStudio.Core.Localization;

/// <summary>
/// UI language catalog supporting Simplified Chinese (default), English and Japanese.
/// Strings are looked up by stable keys; unknown keys fall back to Chinese, then the key itself.
/// </summary>
public static class LocalizationService
{
    public const string DefaultLanguage = "zh-CN";

    public static readonly string[] SupportedLanguages = { "zh-CN", "en-US", "ja-JP" };

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Tables =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["zh-CN"] = StringsZhCN.Values,
            ["en-US"] = StringsEnUS.Values,
            ["ja-JP"] = StringsJaJP.Values,
        };

    private static string currentLanguage = DefaultLanguage;

    public static string CurrentLanguage => currentLanguage;

    public static bool IsChinese => string.Equals(currentLanguage, "zh-CN", StringComparison.OrdinalIgnoreCase);

    public static event Action<string>? LanguageChanged;

    /// <summary>Normalizes a saved or user-supplied language tag to a supported language.</summary>
    public static string NormalizeLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return DefaultLanguage;
        var tag = language.Trim();
        foreach (var supported in SupportedLanguages)
        {
            if (string.Equals(supported, tag, StringComparison.OrdinalIgnoreCase)) return supported;
        }
        if (tag.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return "en-US";
        if (tag.StartsWith("ja", StringComparison.OrdinalIgnoreCase)) return "ja-JP";
        if (tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "zh-CN";
        return DefaultLanguage;
    }

    public static CultureInfo Culture => currentLanguage switch
    {
        "en-US" => CultureInfo.GetCultureInfo("en-US"),
        "ja-JP" => CultureInfo.GetCultureInfo("ja-JP"),
        _ => CultureInfo.GetCultureInfo("zh-CN"),
    };

    /// <summary>Changes the active UI language; raises <see cref="LanguageChanged"/> when it changes.</summary>
    public static bool SetLanguage(string? language)
    {
        var normalized = NormalizeLanguage(language);
        if (string.Equals(currentLanguage, normalized, StringComparison.Ordinal)) return false;
        currentLanguage = normalized;
        LanguageChanged?.Invoke(normalized);
        return true;
    }

    public static string T(string key)
    {
        if (string.IsNullOrEmpty(key)) return string.Empty;
        if (Tables.TryGetValue(currentLanguage, out var table) && table.TryGetValue(key, out var value))
        {
            return value;
        }
        if (StringsZhCN.Values.TryGetValue(key, out var zh)) return zh;
        return key;
    }

    public static string F(string key, params object?[] args)
        => string.Format(Culture, T(key), args);

    public static IReadOnlyDictionary<string, string> GetTable(string language)
    {
        var normalized = NormalizeLanguage(language);
        return Tables[normalized];
    }
}
