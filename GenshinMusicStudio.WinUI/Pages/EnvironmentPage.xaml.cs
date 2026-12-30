using GenshinMusicStudio.Core.Localization;
using GenshinMusicStudio_WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GenshinMusicStudio_WinUI.Pages;

public sealed partial class EnvironmentPage : Page
{
    private static readonly string[] ToolKeys = { "yt-dlp", "ffmpeg" };
    private Dictionary<string, string?>? lastStatusValues;
    private bool suppressLanguage;

    public EnvironmentPage()
    {
        InitializeComponent();
        SelectCurrentLanguage();
        Loaded += EnvironmentPage_Loaded;
        Unloaded += EnvironmentPage_Unloaded;
    }

    private void SelectCurrentLanguage()
    {
        var current = LocalizationService.CurrentLanguage;
        suppressLanguage = true;
        try
        {
            foreach (var item in LanguageBox.Items.OfType<ComboBoxItem>())
            {
                if (string.Equals(item.Tag?.ToString(), current, StringComparison.OrdinalIgnoreCase))
                {
                    LanguageBox.SelectedItem = item;
                    return;
                }
            }
            LanguageBox.SelectedIndex = 0;
        }
        finally
        {
            suppressLanguage = false;
        }
    }

    private void OnLanguageChanged(string language)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded) return;
            SelectCurrentLanguage();
            if (lastStatusValues is not null) RenderDependencies(lastStatusValues);
        });
    }

    private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressLanguage) return;
        if (LanguageBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        var normalized = LocalizationService.NormalizeLanguage(tag);
        LocalizationService.SetLanguage(normalized);

        var settings = AppSettings.Load();
        settings.Language = normalized;
        AppSettings.Save(settings);
    }

    private async void EnvironmentPage_Loaded(object sender, RoutedEventArgs e)
    {
        SelectCurrentLanguage();
        LocalizationService.LanguageChanged -= OnLanguageChanged;
        LocalizationService.LanguageChanged += OnLanguageChanged;
        App.Backend.RunningChanged -= SetRunning;
        App.Backend.RunningChanged += SetRunning;
        await RefreshDependenciesAsync();
    }

    private void EnvironmentPage_Unloaded(object sender, RoutedEventArgs e)
    {
        App.Backend.RunningChanged -= SetRunning;
        LocalizationService.LanguageChanged -= OnLanguageChanged;
    }

    private void SetRunning(bool running)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            RefreshButton.IsEnabled = !running;
            InstallYtDlpButton.IsEnabled = !running;
            InstallFfmpegButton.IsEnabled = !running;
        });
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshDependenciesAsync();

    private async void InstallYtDlp_Click(object sender, RoutedEventArgs e) => await InstallToolAsync("install_yt_dlp");

    private async void InstallFfmpeg_Click(object sender, RoutedEventArgs e) => await InstallToolAsync("install_ffmpeg");

    private async Task InstallToolAsync(string action)
    {
        if (App.Backend.IsRunning) return;
        try
        {
            var result = await App.Backend.RunAsync(new StudioTaskRequest { Action = action });
            RenderDependencies(result);
        }
        catch (OperationCanceledException)
        {
            await RefreshDependenciesAsync();
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(L10n.T("env.installFailed"), ex.Message);
        }
    }

    private async Task RefreshDependenciesAsync()
    {
        if (App.Backend.IsRunning) return;
        try
        {
            var result = await App.Backend.RunAsync(new StudioTaskRequest { Action = "status" });
            RenderDependencies(result);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(L10n.T("env.checkFailed"), ex.Message);
        }
    }

    private void RenderDependencies(Dictionary<string, string?>? values)
    {
        lastStatusValues = values;
        DependencyPanel.Children.Clear();
        ModelPanel.Children.Clear();
        if (values is null) return;
        foreach (var pair in values.Where(p => ToolKeys.Contains(p.Key)))
        {
            DependencyPanel.Children.Add(CreateStatusRow(pair.Key, pair.Value));
        }
        foreach (var pair in values.Where(p => !ToolKeys.Contains(p.Key)))
        {
            ModelPanel.Children.Add(CreateStatusRow(pair.Key, pair.Value));
        }
    }

    private static Grid CreateStatusRow(string key, string? value)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock { Text = key, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var installed = !string.IsNullOrWhiteSpace(value);
        var state = new TextBlock
        {
            Text = installed ? L10n.T("common.installed") : L10n.T("common.notInstalled"),
            Foreground = (Brush)Application.Current.Resources[installed ? "SystemFillColorSuccessBrush" : "SystemFillColorCriticalBrush"],
        };
        Grid.SetColumn(state, 1);
        row.Children.Add(state);
        var displayValue = value ?? L10n.T("common.notFound");
        if (key == "ONNX Runtime" && installed) displayValue = L10n.T("env.onnxRuntimeBundled");
        var path = new TextBlock { Text = displayValue, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] };
        Grid.SetColumn(path, 2);
        row.Children.Add(path);
        return row;
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        await new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = L10n.T("common.ok"),
            XamlRoot = XamlRoot,
        }.ShowAsync();
    }
}
