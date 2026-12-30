using System.Globalization;
using System.Text.RegularExpressions;

namespace GenshinMusicStudio.Core;

/// <summary>
/// Excel-style duration input parser. Accepts plain seconds ("90", "1.5"),
/// clock-style strings ("1:30", "01:02.5", "1:00:30") and unit expressions
/// ("1分30秒", "1m30s", "2分钟", "90s", "1.5min", "1h2m3s", "500ms"),
/// converting everything to seconds.
/// </summary>
public static class DurationTextParser
{
    private static readonly Regex TokenRegex = new(
        @"([0-9]+(?:[.,][0-9]+)?)\s*(毫秒|小时|分钟|ms|mins?|minutes?|min|hrs?|hours?|sec(?:onds?)?|s|m|h|时|分|秒)?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ClockRegex = new(
        @"^\s*([0-9]+)\s*:\s*([0-9]{1,2}(?:[.,][0-9]+)?)\s*(?:(?:秒|s))?\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex HmsClockRegex = new(
        @"^\s*([0-9]+)\s*:\s*([0-9]{1,2})\s*:\s*([0-9]{1,2}(?:[.,][0-9]+)?)\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool TryParseSeconds(string? text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var trimmed = text.Trim();

        // 1. hh:mm:ss
        var hms = HmsClockRegex.Match(trimmed);
        if (hms.Success
            && TryNumber(hms.Groups[1].Value, out var h)
            && TryNumber(hms.Groups[2].Value, out var m)
            && m < 60
            && TryNumber(hms.Groups[3].Value, out var s)
            && s < 60)
        {
            seconds = h * 3600 + m * 60 + s;
            return true;
        }

        // 2. mm:ss
        var ms = ClockRegex.Match(trimmed);
        if (ms.Success
            && TryNumber(ms.Groups[1].Value, out var minutes)
            && TryNumber(ms.Groups[2].Value, out var secs)
            && secs < 60)
        {
            seconds = minutes * 60 + secs;
            return true;
        }

        // 3. Unit tokens (must cover the whole non-space string, otherwise reject garbage)
        var compact = Regex.Replace(trimmed, @"\s+", string.Empty);
        if (compact.Length == 0) return false;

        var matches = TokenRegex.Matches(compact);
        if (matches.Count == 0) return false;

        var consumed = 0;
        double total = 0;
        foreach (Match match in matches)
        {
            if (match.Index != consumed) return false;
            consumed += match.Length;

            if (!TryNumber(match.Groups[1].Value, out var value)) return false;
            var unit = match.Groups[2].Value.ToLowerInvariant();
            var multiplier = unit switch
            {
                "小时" or "时" or "h" or "hr" or "hrs" or "hour" or "hours" => 3600.0,
                "分钟" or "分" or "m" or "min" or "mins" or "minute" or "minutes" => 60.0,
                "毫秒" or "ms" => 0.001,
                "秒" or "s" or "sec" or "secs" or "second" or "seconds" => 1.0,
                "" => 1.0,
                _ => -1.0,
            };
            if (multiplier < 0) return false;
            total += value * multiplier;
        }

        if (consumed != compact.Length || total > 1_000_000) return false;
        seconds = total;
        return true;
    }

    /// <summary>
    /// Returns true when <paramref name="text"/> consists only of digits/whitespace with at most one
    /// decimal separator and parses as a duration. Used to live-apply while typing without triggering
    /// on unit expressions such as "1m30s" before Enter.
    /// </summary>
    public static bool IsPlainNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim();
        foreach (var c in trimmed)
        {
            if (!char.IsDigit(c) && !char.IsWhiteSpace(c) && c != '.' && c != ',') return false;
        }
        return TryParseSeconds(trimmed, out _);
    }

    private static bool TryNumber(string text, out double value)
    {
        var normalized = text.Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && !double.IsNaN(value)
            && !double.IsInfinity(value);
    }
}
