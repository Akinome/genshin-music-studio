using GenshinMusicStudio.Core;
using GenshinMusicStudio.Core.Localization;

namespace GenshinMusicStudio_WinUI.Services;

/// <summary>Convenience helpers for localized UI strings and domain names.</summary>
public static class L10n
{
    public static string T(string key) => LocalizationService.T(key);

    public static string F(string key, params object?[] args) => LocalizationService.F(key, args);

    public static string CurrentLanguage => LocalizationService.CurrentLanguage;

    public static string LayoutName(string? id) => T("layout." + (string.IsNullOrEmpty(id) ? "full" : id));

    public static string LayoutName(KeyboardLayoutPreset preset) => LayoutName(preset.Id);

    /// <summary>Localizes an instrument folder path, folder name or catalog key (Windows Synth uses empty folder).</summary>
    public static string InstrumentName(string? folderOrKey)
    {
        if (string.IsNullOrWhiteSpace(folderOrKey)) return T("inst.synth");
        var name = System.IO.Path.GetFileName(folderOrKey.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(name)) name = folderOrKey;
        return InstrumentCatalog.InstrumentNames.ContainsKey(name) ? T("inst." + name) : name;
    }
}
