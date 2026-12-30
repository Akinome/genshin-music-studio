using GenshinMusicStudio.Core.Localization;
using GenshinMusicStudio_WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GenshinMusicStudio_WinUI.Pages;

public sealed partial class LocalPage : Page
{
    private bool outputManuallySelected;

    public LocalPage()
    {
        InitializeComponent();
        OutputBox.Text = Path.Combine(StudioTaskRunner.WorkspaceRoot, "本地处理输出");
        Loaded += LocalPage_Loaded;
        Unloaded += LocalPage_Unloaded;
    }

    private void OnLanguageChanged(string language)
    {
        if (IsLoaded) UpdateFfmpegWarning();
    }

    private void LocalPage_Loaded(object sender, RoutedEventArgs e)
    {
        AutoTransposeBox.IsChecked = AppSettings.Load().AutoTranspose ?? true;
        App.Backend.RunningChanged += SetRunning;
        LocalizationService.LanguageChanged -= OnLanguageChanged;
        LocalizationService.LanguageChanged += OnLanguageChanged;
        UpdateFfmpegWarning();
    }

    private void LocalPage_Unloaded(object sender, RoutedEventArgs e)
    {
        App.Backend.RunningChanged -= SetRunning;
        LocalizationService.LanguageChanged -= OnLanguageChanged;
    }

    private void SetRunning(bool running)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            FullButton.IsEnabled = !running;
            TranscribeButton.IsEnabled = !running;
            MidiButton.IsEnabled = !running;
            VisualButton.IsEnabled = !running;
            FfmpegWarningBar.ActionButton.IsEnabled = !running;
            if (!running) UpdateFfmpegWarning();
        });
    }

    private void UpdateFfmpegWarning()
    {
        FfmpegWarningBar.Message = NativeAudioTools.FindTool("ffmpeg") is null
            ? L10n.T("local.ffmpegInstallMsg")
            : "";
        FfmpegWarningBar.IsOpen = NativeAudioTools.FindTool("ffmpeg") is null;
    }

    private async void InstallFfmpeg_Click(object sender, RoutedEventArgs e)
        => await InstallFfmpegAsync();

    private async Task InstallFfmpegAsync()
    {
        if (App.Backend.IsRunning) return;
        try
        {
            await App.Backend.RunAsync(new StudioTaskRequest { Action = "install_ffmpeg" });
            UpdateFfmpegWarning();
        }
        catch (OperationCanceledException)
        {
            UpdateFfmpegWarning();
        }
        catch (Exception ex)
        {
            UpdateFfmpegWarning();
            await ShowMessageAsync(L10n.T("local.ffmpegInstallFailed"), ex.Message);
        }
    }

    private async void BrowseInput_Click(object sender, RoutedEventArgs e)
    {
        var path = await PickerHelper.PickFileAsync(".mid", ".midi", ".mp3", ".wav", ".m4a", ".flac", ".ogg", ".mp4", ".mkv", ".webm");
        if (path is not null)
        {
            InputBox.Text = path;
            if (!outputManuallySelected)
            {
                var inputDirectory = Path.GetDirectoryName(path) ?? StudioTaskRunner.WorkspaceRoot;
                OutputBox.Text = Path.Combine(inputDirectory, "原神转换输出");
            }
        }
    }

    private async void BrowseOutput_Click(object sender, RoutedEventArgs e)
    {
        var path = await PickerHelper.PickFolderAsync();
        if (path is not null)
        {
            OutputBox.Text = path;
            outputManuallySelected = true;
        }
    }

    private async void Full_Click(object sender, RoutedEventArgs e) => await RunAsync("local_full");
    private async void Transcribe_Click(object sender, RoutedEventArgs e) => await RunAsync("transcribe");
    private async void Midi_Click(object sender, RoutedEventArgs e) => await RunAsync("convert_midi");

    private async void Visual_Click(object sender, RoutedEventArgs e)
    {
        var path = InputBox.Text.Trim();
        var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".mp4" or ".mkv" or ".webm" or ".mov" or ".avi" or ".flv"))
        {
            await ShowMessageAsync(L10n.T("local.needVideoTitle"), L10n.T("local.needVideoContent"));
            return;
        }
        await RunAsync("visual_local");
    }

    private async Task RunAsync(string action)
    {
        var savedSettings = AppSettings.Load();
        savedSettings.AutoTranspose = AutoTransposeBox.IsChecked == true;
        AppSettings.Save(savedSettings);

        if (string.IsNullOrWhiteSpace(InputBox.Text) || !File.Exists(InputBox.Text))
        {
            await ShowMessageAsync(L10n.T("common.missingFile"), L10n.T("local.selectValidInput"));
            return;
        }

        var isMidi = InputBox.Text.EndsWith(".mid", StringComparison.OrdinalIgnoreCase) ||
                     InputBox.Text.EndsWith(".midi", StringComparison.OrdinalIgnoreCase);
        if (!isMidi && NativeAudioTools.FindTool("ffmpeg") is null)
        {
            var confirm = new ContentDialog
            {
                Title = L10n.T("local.ffmpegMissingTitle"),
                Content = L10n.T("local.confirmFfmpegInstall"),
                PrimaryButtonText = L10n.T("dl.installNow"),
                CloseButtonText = L10n.T("common.cancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = XamlRoot,
            };
            if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;

            await InstallFfmpegAsync();
            UpdateFfmpegWarning();
            if (NativeAudioTools.FindTool("ffmpeg") is null)
            {
                await ShowMessageAsync(L10n.T("local.ffmpegMissingTitle"), L10n.T("local.ffmpegNeededContent"));
                return;
            }
        }

        var request = new StudioTaskRequest
        {
            Action = action,
            Path = InputBox.Text.Trim(),
            OutDir = OutputBox.Text.Trim(),
            MelodyOnly = MelodyBox.IsChecked == true,
            PreserveDuration = PreserveBox.IsChecked == true,
            AutoTranspose = AutoTransposeBox.IsChecked == true,
            MinGapMs = double.IsNaN(MinGapBox.Value) ? 60 : (int)MinGapBox.Value,
        };
        try
        {
            await App.Backend.RunAsync(request);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(L10n.T("common.taskFailed"), ex.Message);
        }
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
