using GenshinMusicStudio.Core.Localization;
using GenshinMusicStudio_WinUI.Pages;
using GenshinMusicStudio_WinUI.Services;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;
using System.Runtime.InteropServices;

namespace GenshinMusicStudio_WinUI;

public sealed partial class MainWindow : Window
{
    private const int DwmwaBorderColor = 34;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private enum StatusKind { Ready, PlayingFile, PausedPlayback, TaskMessage, Stopping, Error, Done, PlayFailed }

    private bool logExpanded = false;
    private bool editorExpandedMode;
    private StatusKind statusKind = StatusKind.Ready;
    private string statusFile = string.Empty;
    private double statusPosition;
    private double statusDuration;
    private string statusText = string.Empty;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.Resize(new SizeInt32(1280, 800));
        CenterWindowOnLaunch();
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = false;
        }
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }
        ApplyTheme(Application.Current.RequestedTheme == ApplicationTheme.Dark);
        ApplyAccentWindowFrame();
        Activated += (_, _) => ApplyAccentWindowFrame();
        UpdateLogToggleStyle();
        AppTitleBar.Loaded += (_, _) => UpdateTitleBarDragRegion();
        App.Backend.EventReceived += Backend_EventReceived;
        App.Backend.RunningChanged += Backend_RunningChanged;
        App.Player.ProgressChanged += Player_ProgressChanged;
        App.Player.PlayingChanged += Player_PlayingChanged;
        App.Player.PlaybackError += Player_PlaybackError;
        App.Player.Volume = AppSettings.Load().Volume ?? 0.9;
        App.Player.VelocityBoost = AppSettings.Load().VelocityBoost ?? 1.5;
        Closed += (_, _) =>
        {
            SetEditorExpandedMode(false);
            App.Backend.Cancel();
            App.Player.Stop();
        };
        GenshinMusicStudio.Core.Localization.LocalizationService.LanguageChanged += _ =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                Title = L10n.T("app.title");
                try { AppWindow.Title = L10n.T("app.title"); } catch { }
                NavView.OpenPaneLength = LocalizationService.CurrentLanguage == "zh-CN" ? 168 : 216;
                RenderStatus();
                UpdateLogToggleStyle();
            });
        };
        Title = L10n.T("app.title");
        try { AppWindow.Title = L10n.T("app.title"); } catch { }
        NavView.OpenPaneLength = LocalizationService.CurrentLanguage == "zh-CN" ? 168 : 216;
        RenderStatus();
        NavFrame.Navigate(typeof(DownloadPage));
    }

    private void CenterWindowOnLaunch()
    {
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
        var x = area.WorkArea.X + Math.Max(0, (area.WorkArea.Width - 1280) / 2);
        var y = area.WorkArea.Y + Math.Max(0, (area.WorkArea.Height - 800) / 2);
        AppWindow.Move(new PointInt32(x, y));
    }

    private void Player_PlayingChanged(bool playing)
    {
        var paused = App.Player.IsPaused;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (playing)
            {
                if (statusKind == StatusKind.PausedPlayback)
                {
                    statusKind = StatusKind.PlayingFile;
                    RenderStatus();
                }
                return;
            }

            if (paused)
            {
                statusKind = StatusKind.PausedPlayback;
                statusPosition = App.Player.CurrentPosition;
                statusDuration = App.Player.CurrentDuration;
                RenderStatus();
                return;
            }

            statusKind = StatusKind.Ready;
            statusDuration = 0;
            statusPosition = 0;
            RunProgress.Value = 0;
            RenderStatus();
        });
    }

    private void Player_ProgressChanged(string file, double position, double duration)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (string.IsNullOrWhiteSpace(file)) return;
            statusFile = Path.GetFileName(file);
            statusPosition = position;
            statusDuration = duration;
            if (!App.Player.IsPaused)
            {
                statusKind = StatusKind.PlayingFile;
            }
            RenderStatus();
            RunProgress.Value = duration > 0 ? Math.Clamp(position / duration * 100, 0, 100) : 0;
        });
    }

    private void Player_PlaybackError(string message)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            statusKind = StatusKind.PlayFailed;
            RenderStatus();
            AppendLog(L10n.F("log.playFailed", message));
        });
    }

    private void RenderStatus()
    {
        StatusText.Text = statusKind switch
        {
            StatusKind.PlayingFile when statusDuration > 0 => L10n.F("status.playingFile", statusFile, FormatClock(statusPosition, statusDuration)),
            StatusKind.PlayingFile => L10n.F("status.playingFile", statusFile, FormatClock(0, 0)),
            StatusKind.PausedPlayback when statusDuration > 0 => L10n.F("status.pausedAt", FormatClock(statusPosition, statusDuration)),
            StatusKind.PausedPlayback => L10n.T("status.paused"),
            StatusKind.TaskMessage => statusText,
            StatusKind.Stopping => L10n.T("status.stopping"),
            StatusKind.Error => L10n.T("status.failed"),
            StatusKind.Done => L10n.T("status.done"),
            StatusKind.PlayFailed => L10n.T("status.playFailed"),
            _ => L10n.T("status.ready"),
        };
    }

    private static string FormatClock(double position, double duration)
        => $"{(int)(position / 60)}:{(int)position % 60:00} / {(int)(duration / 60)}:{(int)duration % 60:00}";

    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        ApplyTheme(ThemeToggleButton.IsChecked == true);
        UpdateTitleBarDragRegion();
    }

    private void AppTitleBar_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateTitleBarDragRegion();

    private void ApplyTheme(bool dark)
    {
        RootGrid.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        ThemeToggleButton.IsChecked = dark;
        var titleBar = AppWindow.TitleBar;
        titleBar.BackgroundColor = dark ? Color.FromArgb(255, 27, 27, 31) : Color.FromArgb(255, 245, 246, 248);
        titleBar.ForegroundColor = dark ? Colors.White : Color.FromArgb(255, 32, 32, 32);
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        titleBar.ButtonForegroundColor = dark ? Colors.White : Color.FromArgb(255, 32, 32, 32);
        titleBar.ButtonInactiveForegroundColor = dark ? Color.FromArgb(255, 160, 160, 160) : Color.FromArgb(255, 120, 120, 120);
        titleBar.ButtonHoverBackgroundColor = dark ? Color.FromArgb(45, 255, 255, 255) : Color.FromArgb(25, 0, 0, 0);
        titleBar.ButtonHoverForegroundColor = dark ? Colors.White : Colors.Black;
        ApplyAccentWindowFrame();
        UpdateLogToggleStyle();
    }

    /// <summary>
    /// Windows draws the window outline from its own DWM colour, which can differ
    /// from the accent used by apps. Pinning DWMWA_BORDER_COLOR to the accent
    /// keeps the frame consistent with the rest of the UI.
    /// </summary>
    private void ApplyAccentWindowFrame()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) return;
            var settings = new Windows.UI.ViewManagement.UISettings();
            var accent = settings.GetColorValue(Windows.UI.ViewManagement.UIColorType.Accent);
            var colorRef = accent.R | (accent.G << 8) | (accent.B << 16);
            DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref colorRef, sizeof(int));
        }
        catch
        {
            // Older Windows builds ignore the attribute; nothing else to do.
        }
    }

    private void UpdateTitleBarDragRegion()
    {
        try
        {
            var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            var regions = new List<RectInt32>();
            foreach (var element in new FrameworkElement[] { ThemeToggleButton })
            {
                if (element.ActualWidth <= 0 || element.ActualHeight <= 0) continue;
                var bounds = element.TransformToVisual(AppTitleBar).TransformBounds(
                    new Rect(0, 0, element.ActualWidth, element.ActualHeight));
                regions.Add(new RectInt32(
                    (int)Math.Floor(bounds.X),
                    (int)Math.Floor(bounds.Y),
                    (int)Math.Ceiling(bounds.Width),
                    (int)Math.Ceiling(bounds.Height)));
            }
            if (regions.Count > 0)
            {
                source.SetRegionRects(NonClientRegionKind.Passthrough, regions.ToArray());
            }
        }
        catch
        {
            // Custom title bar regions are best-effort; the app remains usable if unsupported.
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item)
        {
            return;
        }

        switch (item.Tag)
        {
            case "download":
                NavFrame.Navigate(typeof(DownloadPage));
                break;
            case "local":
                NavFrame.Navigate(typeof(LocalPage));
                break;
            case "player":
                NavFrame.Navigate(typeof(PlayerPage));
                break;
            case "editor":
                NavFrame.Navigate(typeof(EditorPage));
                break;
            case "perform":
                NavFrame.Navigate(typeof(PerformancePage));
                break;
            case "environment":
                NavFrame.Navigate(typeof(EnvironmentPage));
                break;
            case "library":
                NavFrame.Navigate(typeof(LibraryPage));
                break;
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        statusKind = StatusKind.Stopping;
        RenderStatus();
        AppendLog(L10n.T("log.stopRequested"));
        App.Backend.Cancel();
    }

    private void LogToggle_Click(object sender, RoutedEventArgs e)
    {
        logExpanded = !logExpanded;
        LogBox.Visibility = logExpanded ? Visibility.Visible : Visibility.Collapsed;
        if (!editorExpandedMode)
            BottomPanelRow.Height = new GridLength(logExpanded ? 300 : 118);
        UpdateLogToggleStyle();
    }

    public void SetEditorExpandedMode(bool expanded)
    {
        if (editorExpandedMode == expanded) return;
        editorExpandedMode = expanded;
        BottomPanelBorder.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        BottomPanelRow.Height = new GridLength(expanded ? 0 : logExpanded ? 300 : 118);
        NavView.IsPaneOpen = !expanded;
    }

    private void UpdateLogToggleStyle()
    {
        if (LogToggleButton is null) return;
        LogToggleButton.Content = logExpanded ? L10n.T("log.collapse") : L10n.T("log.title");
    }

    private void Backend_RunningChanged(bool running)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            StopButton.IsEnabled = running;
            if (running)
            {
                RunProgress.Value = 0;
            }
        });
    }

    private void Backend_EventReceived(StudioEvent evt)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (evt.Type == "error")
            {
                statusKind = StatusKind.Error;
                RenderStatus();
                AppendLog(L10n.F("log.failed", evt.Text ?? L10n.T("status.unknownError")));
                return;
            }

            if (evt.Type == "done")
            {
                RunProgress.Value = 100;
                statusKind = StatusKind.Done;
                RenderStatus();
                if (!string.IsNullOrWhiteSpace(evt.Output))
                {
                    AppendLog(L10n.F("log.done", evt.Output));
                }
                return;
            }

            if (!string.IsNullOrWhiteSpace(evt.Text))
            {
                statusKind = StatusKind.TaskMessage;
                statusText = evt.Text;
                RenderStatus();
                AppendLog(evt.Text);
            }
            if (evt.Value is not null)
            {
                RunProgress.Value = Math.Clamp(evt.Value.Value, 0, 100);
            }
        });
    }

    private void AppendLog(string text)
    {
        LogBox.Text += $"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}";
        if (LogBox.Text.Length > 200_000)
        {
            LogBox.Text = LogBox.Text[^120_000..];
        }
        LogBox.SelectionStart = LogBox.Text.Length;
        LogBox.SelectionLength = 0;
    }
}
