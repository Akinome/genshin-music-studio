using GenshinMusicStudio.Core.Localization;
using GenshinMusicStudio_WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Input;

namespace GenshinMusicStudio_WinUI.Pages;

public sealed partial class PerformancePage : Page
{
    private readonly KeyboardVisualization keyboard = new();
    private readonly HashSet<int> heldKeys = new();
    private DispatcherQueueTimer? focusTimer;

    public PerformancePage()
    {
        InitializeComponent();
        IsTabStop = true;
        KeyDown += PerformancePage_KeyDown;
        KeyUp += PerformancePage_KeyUp;
        focusTimer = DispatcherQueue.CreateTimer();
        focusTimer.Interval = TimeSpan.FromMilliseconds(150);
        focusTimer.IsRepeating = false;
        focusTimer.Tick += (_, _) => KeyboardViewport.Focus(FocusState.Programmatic);
        Loaded += PerformancePage_Loaded;
        Unloaded += PerformancePage_Unloaded;
        keyboard.KeyPressed += OnKeyPressed;
        keyboard.KeyReleased += OnKeyReleased;
    }

    private void OnLanguageChanged(string language)
    {
        if (!IsLoaded) return;
        InstrumentCatalog.RefreshLabels(AudioBox);
        UpdateHintText();
    }

    private void PerformancePage_Loaded(object sender, RoutedEventArgs e)
    {
        KeyDown -= PerformancePage_KeyDown;
        KeyDown += PerformancePage_KeyDown;
        KeyUp -= PerformancePage_KeyUp;
        KeyUp += PerformancePage_KeyUp;
        LocalizationService.LanguageChanged -= OnLanguageChanged;
        LocalizationService.LanguageChanged += OnLanguageChanged;
        AudioBox.SelectionChanged -= AudioBox_SelectionChanged;
        LoadAudioOptions();
        VolumeSlider.ValueChanged -= VolumeSlider_ValueChanged;
        VolumeSlider.Value = App.Player.Volume * 100;
        VolumeText.Text = (int)Math.Round(App.Player.Volume * 100) + "%";
        VolumeSlider.ValueChanged += VolumeSlider_ValueChanged;
        KeyboardViewport.SizeChanged += (_, args) =>
        {
            KeyboardViewport.Clip = new Microsoft.UI.Xaml.Media.RectangleGeometry
            {
                Rect = new Windows.Foundation.Rect(0, 0, args.NewSize.Width, args.NewSize.Height),
            };
        };
        keyboard.Initialize(KeyboardViewport, Array.Empty<MidiPlayer.MidiNote>(), 0);
        KeyboardViewport.IsTabStop = true;
        KeyboardViewport.Tapped += (_, _) => KeyboardViewport.Focus(FocusState.Programmatic);
        KeyboardViewport.Focus(FocusState.Programmatic);
        focusTimer?.Start();
    }

    private void PerformancePage_Unloaded(object sender, RoutedEventArgs e)
    {
        focusTimer?.Stop();
        KeyDown -= PerformancePage_KeyDown;
        KeyUp -= PerformancePage_KeyUp;
        LocalizationService.LanguageChanged -= OnLanguageChanged;
    }

    private void LoadAudioOptions()
    {
        var previousTag = (AudioBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        AudioBox.SelectionChanged -= AudioBox_SelectionChanged;
        InstrumentCatalog.Populate(AudioBox);
        var selectedFolder = previousTag ?? AudioInstrumentDefaults.Resolve(
            AppSettings.Load().AudioInstrument,
            InstrumentCatalog.InstrumentsRoot);
        InstrumentCatalog.SelectFolder(AudioBox, selectedFolder);
        AudioBox.SelectionChanged += AudioBox_SelectionChanged;
        UpdateHintText();
    }

    private void UpdateHintText()
    {
        var layout = ActiveLayout();
        HintText.Text = layout.IsDrumKit
            ? layout.DrumPadCount == 1
                ? L10n.T("perf.hintDrum4")
                : L10n.T("perf.hintDrum8")
            : L10n.T("perf.hint21");
    }

    private async void AudioBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AudioBox.SelectedItem is not ComboBoxItem item) return;
        var folder = item.Tag?.ToString() ?? string.Empty;
        SaveAudioInstrument(folder);
        if (SelectionMatchesPlayback(folder)) return;
        var continuation = PlaybackContinuation.Capture(
            App.Player.IsPlaying,
            App.Player.IsPaused);
        if (continuation.ShouldPause)
        {
            App.Player.Pause();
        }
        var sequence = App.Instruments.NextLoadSequence();
        if (folder.Length == 0)
        {
            App.Player.SetInstrument(null, sequence);
            if (IsLoaded)
            {
                keyboard.Initialize(KeyboardViewport, Array.Empty<MidiPlayer.MidiNote>(), 0);
            }
            ResumeAfterInstrumentChange(continuation);
            UpdateHintText();
            return;
        }
        try
        {
            var applied = await Task.Run(() => App.Instruments.LoadInstrument(folder, sequence));
            if (!applied) return;
            App.Player.SetInstrument(App.Instruments, sequence);
            App.Instruments.SetDeviceVolume(App.Player.Volume);
            if (IsLoaded)
            {
                keyboard.Initialize(KeyboardViewport, Array.Empty<MidiPlayer.MidiNote>(), 0);
            }
            ResumeAfterInstrumentChange(continuation);
        }
        catch (Exception ex)
        {
            App.Player.SetInstrument(null, sequence);
            _ = ShowMessageAsync(L10n.T("common.instrumentLoadFailed"), ex.Message);
        }
        UpdateHintText();
    }

    private static void SaveAudioInstrument(string folder)
    {
        var settings = AppSettings.Load();
        settings.AudioInstrument = folder;
        AppSettings.Save(settings);
    }

    private static void ResumeAfterInstrumentChange(PlaybackContinuation continuation)
    {
        if (!continuation.ShouldResume || !App.Player.IsPaused) return;
        App.Player.Resume();
    }

    private static bool SelectionMatchesPlayback(string folder)
    {
        if (!App.Player.HasSelection) return false;
        if (folder.Length == 0) return App.Player.Instrument is null;
        return App.Player.Instrument is not null
            && string.Equals(
                Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)),
                App.Instruments.CurrentInstrument,
                StringComparison.OrdinalIgnoreCase);
    }

    private void VolumeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        var volume = e.NewValue / 100.0;
        App.Player.Volume = volume;
        App.Instruments.SetDeviceVolume(volume);
        VolumeText.Text = (int)Math.Round(volume * 100) + "%";
    }

    private void OnKeyPressed(int keyIndex)
    {
        if (heldKeys.Add(keyIndex))
        {
            var pitch = PitchForKeyIndex(keyIndex);
            LogDiag("key press: keyIndex=" + keyIndex + " pitch=" + pitch);
            App.Player.ManualNoteOn(pitch);
        }
    }

    private void OnKeyReleased(int keyIndex)
    {
        if (heldKeys.Remove(keyIndex))
        {
            App.Player.ManualNoteOff(PitchForKeyIndex(keyIndex));
        }
    }

    private int PitchForKeyIndex(int keyIndex)
    {
        var layout = ActiveLayout();
        return layout.KeyCount > 0
            ? layout.PitchForKeyIndex(keyIndex)
            : new InstrumentLayout().PitchForKeyIndex(keyIndex);
    }

    private void LogDiag(string text)
    {
        try
        {
            var logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GenshinMusicStudio");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(Path.Combine(logDir, "crash.log"),
                $"[{DateTime.Now:HH:mm:ss}] DIAG {text}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    private void PerformancePage_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (FocusManager.GetFocusedElement() is TextBox) return;
        var keyIndex = PhysicalKeyToIndex(e.Key);
        if (keyIndex < 0) return;
        if (e.KeyStatus.WasKeyDown || !heldKeys.Add(keyIndex)) return;
        keyboard.PressKeyVisual(keyIndex);
        App.Player.ManualNoteOn(PitchForKeyIndex(keyIndex));
        e.Handled = true;
    }

    private void PerformancePage_KeyUp(object sender, KeyRoutedEventArgs e)
    {
        var keyIndex = PhysicalKeyToIndex(e.Key);
        if (keyIndex < 0 || !heldKeys.Remove(keyIndex)) return;
        keyboard.ReleaseKeyVisual(keyIndex);
        App.Player.ManualNoteOff(PitchForKeyIndex(keyIndex));
        e.Handled = true;
    }

    private static readonly string[] KeyboardRows = { "QWERTYU", "ASDFGHJ", "ZXCVBNM" };
    private static readonly Dictionary<char, int> DrumKeyIndexes = new()
    {
        ['A'] = 0,
        ['S'] = 1,
        ['K'] = 2,
        ['L'] = 3,
        ['Q'] = 4,
        ['W'] = 5,
        ['I'] = 6,
        ['O'] = 7,
    };

    private int PhysicalKeyToIndex(Windows.System.VirtualKey key)
    {
        var letter = key.ToString();
        if (letter.Length != 1) return -1;
        var layout = ActiveLayout();
        if (layout.IsDrumKit)
        {
            if (layout.DrumPadCount == 1)
            {
                return char.ToUpperInvariant(letter[0]) switch
                {
                    'A' => 0,
                    'S' => 1,
                    'K' => 2,
                    'L' => 3,
                    _ => -1,
                };
            }
            return DrumKeyIndexes.TryGetValue(char.ToUpperInvariant(letter[0]), out var drumIndex)
                ? drumIndex
                : -1;
        }
        for (var row = 0; row < KeyboardRows.Length; row++)
        {
            var column = KeyboardRows[row].IndexOf(letter, StringComparison.OrdinalIgnoreCase);
            if (column >= 0) return row * 7 + column;
        }
        return -1;
    }

    private static InstrumentLayout ActiveLayout()
        => App.Player.Instrument?.Layout ?? new InstrumentLayout();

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
