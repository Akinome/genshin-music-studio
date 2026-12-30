using GenshinMusicStudio.Core.Localization;
using GenshinMusicStudio_WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace GenshinMusicStudio_WinUI.Pages;

public sealed partial class DownloadPage : Page
{
    private List<BilibiliVideo> searchResults = new();
    private string lastSearchKeyword = string.Empty;
    private string? currentSearchStatusKey;
    private object?[] currentSearchStatusArgs = Array.Empty<object?>();

    public DownloadPage()
    {
        InitializeComponent();
        WorkBox.Text = Path.Combine(StudioTaskRunner.WorkspaceRoot, "工作区");
        OutputBox.Text = Path.Combine(StudioTaskRunner.WorkspaceRoot, "AI扒谱输出");
        Loaded += DownloadPage_Loaded;
        Unloaded += DownloadPage_Unloaded;
    }

    private void OnLanguageChanged(string language)
    {
        if (IsLoaded) RefreshLocalizedTexts();
    }

    private void RefreshLocalizedTexts()
    {
        UpdateToolWarning();
        // Refresh video meta (view counts) so language-specific units update.
        SearchResultsView.ItemsSource = null;
        if (searchResults.Count > 0)
        {
            foreach (var v in searchResults) v.NotifyMetaChanged();
            SearchResultsView.ItemsSource = searchResults;
        }
        SearchStatusText.Text = currentSearchStatusKey is not null
            ? L10n.F(currentSearchStatusKey, currentSearchStatusArgs)
            : L10n.T("dl.searchHint");
    }

    private void SetSearchStatus(string key, params object?[] args)
    {
        currentSearchStatusKey = key;
        currentSearchStatusArgs = args;
        SearchStatusText.Text = L10n.F(key, args);
    }

    private void DownloadPage_Loaded(object sender, RoutedEventArgs e)
    {
        var settings = AppSettings.Load();
        AppendYuanQinBox.IsChecked = settings.SearchDefaultYuanQin ?? true;
        AutoTransposeBox.IsChecked = settings.AutoTranspose ?? true;
        App.Backend.RunningChanged += SetRunning;
        LocalizationService.LanguageChanged -= OnLanguageChanged;
        LocalizationService.LanguageChanged += OnLanguageChanged;
        RefreshLocalizedTexts();
    }

    private void DownloadPage_Unloaded(object sender, RoutedEventArgs e)
    {
        App.Backend.RunningChanged -= SetRunning;
        LocalizationService.LanguageChanged -= OnLanguageChanged;
    }

    private void SetRunning(bool running)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            DownloadAudioButton.IsEnabled = !running;
            DownloadVideoButton.IsEnabled = !running;
            TranscribeOnlyButton.IsEnabled = !running;
            FullPipelineButton.IsEnabled = !running;
            VisualPipelineButton.IsEnabled = !running;
            InstallMissingToolsButton.IsEnabled = !running;
            if (!running) UpdateToolWarning();
        });
    }

    private void UpdateToolWarning()
    {
        var missing = ToolInstaller.FindMissingDownloadTools();
        ToolWarningBar.Message = missing.Count == 0
            ? ""
            : L10n.F("dl.toolMissingDetail", string.Join(", ", missing));
        ToolWarningBar.IsOpen = missing.Count > 0;
    }

    private async void InstallMissingTools_Click(object sender, RoutedEventArgs e)
        => await EnsureDownloadToolsAsync();

    private async Task<bool> EnsureDownloadToolsAsync()
    {
        var missing = ToolInstaller.FindMissingDownloadTools();
        if (missing.Count == 0)
        {
            ToolWarningBar.IsOpen = false;
            return true;
        }

        var confirm = new ContentDialog
        {
            Title = L10n.T("dl.toolMissingTitle"),
            Content = L10n.F("dl.confirmInstallContent", string.Join(", ", missing)),
            PrimaryButtonText = L10n.T("dl.installNow"),
            CloseButtonText = L10n.T("common.cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return false;

        try
        {
            await App.Backend.RunAsync(new StudioTaskRequest { Action = "install_missing_tools" });
        }
        catch (OperationCanceledException)
        {
            UpdateToolWarning();
            return false;
        }
        catch (Exception ex)
        {
            UpdateToolWarning();
            await ShowMessageAsync(L10n.T("dl.installFailed"), ex.Message);
            return false;
        }

        UpdateToolWarning();
        var remaining = ToolInstaller.FindMissingDownloadTools();
        if (remaining.Count > 0)
        {
            await ShowMessageAsync(L10n.T("dl.toolsStillMissingTitle"), L10n.F("dl.toolsStillMissingContent", string.Join(", ", remaining)));
            return false;
        }
        return true;
    }

    private async void BrowseWork_Click(object sender, RoutedEventArgs e)
    {
        var path = await PickerHelper.PickFolderAsync();
        if (path is not null) WorkBox.Text = path;
    }

    private async void BrowseOutput_Click(object sender, RoutedEventArgs e)
    {
        var path = await PickerHelper.PickFolderAsync();
        if (path is not null) OutputBox.Text = path;
    }

    private async void BrowseCookies_Click(object sender, RoutedEventArgs e)
    {
        var path = await PickerHelper.PickFileAsync(".txt");
        if (path is not null) CookiesBox.Text = path;
    }

    private void OpenWork_Click(object sender, RoutedEventArgs e) => OpenFolder(WorkBox.Text);
    private void OpenOutput_Click(object sender, RoutedEventArgs e) => OpenFolder(OutputBox.Text);

    private async void DownloadAudio_Click(object sender, RoutedEventArgs e) => await RunAsync("download_audio");
    private async void DownloadVideo_Click(object sender, RoutedEventArgs e) => await RunAsync("download_video");
    private async void TranscribeOnly_Click(object sender, RoutedEventArgs e) => await RunAsync("transcribe_url");
    private async void FullPipeline_Click(object sender, RoutedEventArgs e) => await RunAsync("full_pipeline");
    private async void VisualPipeline_Click(object sender, RoutedEventArgs e) => await RunAsync("visual_pipeline");

    private async void Search_Click(object sender, RoutedEventArgs e) => await RunSearchAsync();

    private void AppendYuanQin_Changed(object sender, RoutedEventArgs e)
    {
        var settings = AppSettings.Load();
        settings.SearchDefaultYuanQin = AppendYuanQinBox.IsChecked == true;
        AppSettings.Save(settings);
    }

    private async void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        await RunSearchAsync();
    }

    private async Task RunSearchAsync()
    {
        var raw = SearchBox.Text.Trim();
        if (raw.Length == 0) return;

        // 直接输入 BV 号或链接时不必搜索，填进下方即可。
        var direct = BilibiliSearch.TryNormalizeUrl(raw);
        if (direct is not null)
        {
            UrlBox.Text = direct;
            SetSearchStatus("dl.directLink");
            return;
        }

        var keyword = BilibiliSearch.BuildKeyword(raw, AppendYuanQinBox.IsChecked == true);
        SearchButton.IsEnabled = false;
        SetSearchStatus("dl.searching", keyword);
        try
        {
            searchResults = await BilibiliSearch.SearchAsync(keyword, 1, CookiesBox.Text.Trim());
            var hasResults = searchResults.Count > 0;
            SearchResultsView.ItemsSource = searchResults;
            SearchResultsView.Visibility = hasResults ? Visibility.Visible : Visibility.Collapsed;
            SearchActions.Visibility = hasResults ? Visibility.Visible : Visibility.Collapsed;
            if (hasResults) SearchResultsView.SelectedIndex = 0;
            if (hasResults) SetSearchStatus("dl.searchFound", keyword, searchResults.Count);
            else SetSearchStatus("dl.searchEmpty", keyword);
            _ = LoadCoversAsync(searchResults);
        }
        catch (Exception ex)
        {
            SearchResultsView.Visibility = Visibility.Collapsed;
            SearchActions.Visibility = Visibility.Collapsed;
            SearchStatusText.Text = L10n.F("dl.searchFailed", ex.Message);
        }
        finally
        {
            SearchButton.IsEnabled = true;
        }
    }

    private static async Task LoadCoversAsync(List<BilibiliVideo> videos)
    {
        using var gate = new SemaphoreSlim(4);
        var tasks = videos.Where(v => !string.IsNullOrWhiteSpace(v.Pic)).Select(async video =>
        {
            await gate.WaitAsync();
            try
            {
                video.Cover = await BilibiliSearch.LoadCoverAsync(video.Pic);
            }
            catch
            {
                // 单张封面失败不影响搜索结果本身。
            }
            finally
            {
                gate.Release();
            }
        });
        await Task.WhenAll(tasks);
    }

    private BilibiliVideo? SelectedSearchResult => SearchResultsView.SelectedItem as BilibiliVideo;

    private void UseSearchResult_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSearchResult is not { } video) return;
        UrlBox.Text = video.Url;
        SetSearchStatus("dl.linkFilled", video.Title);
    }

    private void SearchResultsView_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => UseSearchResult_Click(sender, e);

    private async void TranscribeSearchResult_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSearchResult is not { } video) return;
        UrlBox.Text = video.Url;
        await RunAsync("full_pipeline", video.SuggestedName);
    }

    private async void VisualTranscribeSearchResult_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSearchResult is not { } video) return;
        UrlBox.Text = video.Url;
        await RunAsync("visual_pipeline", video.SuggestedName);
    }

    private async Task RunAsync(string action, string? fileNameHint = null)
    {
        var savedSettings = AppSettings.Load();
        savedSettings.AutoTranspose = AutoTransposeBox.IsChecked == true;
        AppSettings.Save(savedSettings);

        var urls = UrlBox.Text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        if (urls.Count == 0)
        {
            await ShowMessageAsync(L10n.T("dl.missingLink"), L10n.T("dl.enterAtLeastOneLink"));
            return;
        }

        if (!await EnsureDownloadToolsAsync()) return;

        var request = new StudioTaskRequest
        {
            Action = action,
            Urls = urls,
            WorkDir = WorkBox.Text.Trim(),
            OutDir = OutputBox.Text.Trim(),
            CookiesFile = CookiesBox.Text.Trim(),
            Browser = (BrowserBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "none",
            AllowPlaylist = PlaylistBox.IsChecked == true,
            MelodyOnly = MelodyBox.IsChecked == true,
            PreserveDuration = PreserveBox.IsChecked == true,
            AutoTranspose = AutoTransposeBox.IsChecked == true,
            MinGapMs = double.IsNaN(MinGapBox.Value) ? 60 : (int)MinGapBox.Value,
            FileNameHint = fileNameHint,
        };

        try
        {
            await App.Backend.RunAsync(request);
        }
        catch (OperationCanceledException)
        {
            // Stop is already reflected in the shared status bar.
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(L10n.T("common.taskFailed"), ex.Message);
        }
    }

    private static void OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        Directory.CreateDirectory(path);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = L10n.T("common.ok"),
            XamlRoot = XamlRoot,
        };
        await dialog.ShowAsync();
    }
}
