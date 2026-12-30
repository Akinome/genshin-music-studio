using GenshinMusicStudio.Core;
using Microsoft.UI.Xaml.Controls;

namespace GenshinMusicStudio_WinUI.Services;

public static class InstrumentCatalog
{
    public static readonly Dictionary<string, string> InstrumentNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Lyre"] = "风物之诗琴",
        ["DunDun"] = "荒泷·盛世豪鼓",
        ["BanquetDrum"] = "绮筵之鼓",
        ["Zither"] = "镜花之琴",
        ["Old-Zither"] = "镜花之琴(旧版)",
        ["DjemDjemDrum"] = "聚聚鼓",
        ["Vintage-Lyre"] = "老旧的诗琴",
        ["NightwindHorn"] = "晚风圆号",
        ["Vodyanitsa"] = "沃雅妮莎",
        ["HarmonicKey"] = "谐律键琴",
        ["Ukulele"] = "悠可琴",
        ["LingeringEuphonia"] = "余音",
        ["LeapingSpiritPiano"] = "跃律琴",
    };

    public static string InstrumentsRoot => Path.Combine(AppContext.BaseDirectory, "Assets", "Instruments");

    public static void Populate(ComboBox box)
    {
        box.Items.Clear();
        box.Items.Add(new ComboBoxItem { Content = L10n.T("inst.synth"), Tag = string.Empty });
        if (Directory.Exists(InstrumentsRoot))
        {
            foreach (var folder in Directory.EnumerateDirectories(InstrumentsRoot)
                .OrderBy(path => L10n.InstrumentName(path), StringComparer.CurrentCulture))
            {
                box.Items.Add(new ComboBoxItem
                {
                    Content = L10n.InstrumentName(folder),
                    Tag = folder,
                });
            }
        }
    }

    /// <summary>Refreshes localized display text on existing items without changing selection or Tag values.</summary>
    public static void RefreshLabels(ComboBox box)
    {
        foreach (var item in box.Items.OfType<ComboBoxItem>())
        {
            var tag = item.Tag?.ToString() ?? string.Empty;
            item.Content = tag.Length == 0 ? L10n.T("inst.synth") : L10n.InstrumentName(tag);
        }
    }

    public static void SelectFolder(ComboBox box, string folder)
    {
        foreach (var item in box.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), folder, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedItem = item;
                return;
            }
        }
        box.SelectedIndex = 0;
    }

    public static string SavedFolder()
        => AudioInstrumentDefaults.Resolve(AppSettings.Load().AudioInstrument, InstrumentsRoot);

    private static string DisplayNameFor(string name)
        => InstrumentNames.TryGetValue(name, out _) ? L10n.T("inst." + name) : name;
}
