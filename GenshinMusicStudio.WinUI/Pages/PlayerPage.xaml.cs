using GenshinMusicStudio_WinUI.Services;
using GenshinMusicStudio.Core;
using GenshinMusicStudio.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Path = System.IO.Path;
using Windows.Foundation;

namespace GenshinMusicStudio_WinUI.Pages;

public sealed partial class PlayerPage : Page
{
    private const double PixelsPerSecond = 140;
    private const double RespawnInterval = 0.5;

    private List<MidiPlayer.MidiNote> notes = new();
    private double duration;
    private double minPitch = 48;
    private double maxPitch = 83;
    private double renderBase;
    private double lastUiUpdate;
    private double lastHighlight;
    private double lastKeyAnimation;
    private bool gameWarningShown;
    private DispatcherQueueTimer? renderTimer;
    private DispatcherQueueTimer? keyTimer;
    private IMidiVisualization? visualization;
    private readonly WaterfallVisualization waterfallMode = new();
    private readonly KeyboardVisualization keyboardMode = new();
    private readonly PlaybackProgressState progressState = new();
    private readonly SeekTimeTooltipConverter seekToolTipConverter = new();
    private bool isSeeking;
    private bool seekValueChanged;
    private bool suppressProgressSync;
    private bool loadingSettings;
    private bool uiIdle;
    private int uiIdleFrames;

    /// <summary>
    /// Consecutive idle render frames before the page is restored to the
    /// "播放" state. A single frame is not reliable: the run thread started by
    /// a seek may not have published its clock yet, and resetting on that
    /// frame would stop the timers before the sheet finishes.
    /// </summary>
    private const int IdleFramesBeforeReset = 6;
    private DispatcherQueueTimer? syncTimer;
    private string? renderedSheetFile;
    private double renderedSheetOffset = -1;

    public PlayerPage()
    {
        InitializeComponent();
        PlayProgress.ThumbToolTipValueConverter = seekToolTipConverter;
        PlayProgress.AddHandler(
            UIElement.PointerPressedEvent,
            new PointerEventHandler(PlayProgress_PointerPressed),
            handledEventsToo: true);
        PlayProgress.AddHandler(
            UIElement.PointerReleasedEvent,
            new PointerEventHandler(PlayProgress_PointerReleased),
            handledEventsToo: true);
        PlayProgress.AddHandler(
            UIElement.PointerCaptureLostEvent,
            new PointerEventHandler(PlayProgress_PointerCaptureLost),
            handledEventsToo: true);
        PlayProgress.AddHandler(
            UIElement.PointerCanceledEvent,
            new PointerEventHandler(PlayProgress_PointerCanceled),
            handledEventsToo: true);
        renderTimer = DispatcherQueue.CreateTimer();
        renderTimer.Interval = TimeSpan.FromMilliseconds(16);
        renderTimer.Tick += (_, _) => OnFrame();
        keyTimer = DispatcherQueue.CreateTimer();
        keyTimer.Interval = TimeSpan.FromMilliseconds(33);
        keyTimer.Tick += (_, _) => OnKeyFrame();
        // Independent of PlayingChanged: keeps the buttons truthful even if a
        // stop notification is lost while the user drags the progress bar.
        syncTimer = DispatcherQueue.CreateTimer();
        syncTimer.Interval = TimeSpan.FromMilliseconds(100);
        syncTimer.Tick += (_, _) => SyncPlaybackState();
        RollViewport.SizeChanged += (_, args) =>
        {
            RollViewport.Clip = new RectangleGeometry
            {
                Rect = new Rect(0, 0, args.NewSize.Width, args.NewSize.Height),
            };
            visualization?.Resize();
        };
        Loaded += PlayerPage_Loaded;
        Unloaded += PlayerPage_Unloaded;
    }

    private void PlayerPage_Loaded(object sender, RoutedEventArgs e)
    {
        App.Player.PlayingChanged += Player_PlayingChanged;
        App.Player.ProgressChanged += Player_ProgressChanged;
        App.InputGuard.StatusChanged += InputGuard_StatusChanged;
        LocalizationService.LanguageChanged -= OnLanguageChanged;
        LocalizationService.LanguageChanged += OnLanguageChanged;
        LoadAudioOptions();
        VolumeSlider.ValueChanged -= VolumeSlider_ValueChanged;
        VolumeSlider.Value = App.Player.Volume * 100;
        VolumeText.Text = (int)Math.Round(App.Player.Volume * 100) + "%";
        VolumeSlider.ValueChanged += VolumeSlider_ValueChanged;
        BoostSlider.ValueChanged -= BoostSlider_ValueChanged;
        BoostSlider.Minimum = 100;
        BoostSlider.Value = App.Player.VelocityBoost * 100;
        BoostText.Text = (int)Math.Round(App.Player.VelocityBoost * 100) + "%";
        BoostSlider.ValueChanged += BoostSlider_ValueChanged;
        var settings = AppSettings.Load();
        loadingSettings = true;
        App.GameKeys.BackgroundMode = settings.PlayInGameBackground ?? false;
        BackgroundModeCheck.IsChecked = App.GameKeys.BackgroundMode;
        InGameButton.IsChecked = settings.PlayInGame ?? false;
        AutoFoldCheck.IsChecked = settings.AutoFold ?? false;
        GuardCheck.IsChecked = settings.PlayInGameGuard ?? false;
        loadingSettings = false;
        ApplyGameOutput();
        UpdateGameWindowStatus();
        var pageContext = PlaybackSheetResolver.ResolvePageContext(
            App.Player.PlayingFolder,
            App.Player.CurrentFile,
            App.Player.CurrentFileStart,
            App.Player.CurrentDuration);
        if (pageContext is not null && File.Exists(pageContext.FilePath))
        {
            FilePathBox.Text = pageContext.FilePath;
            RenderRoll(
                pageContext.FilePath,
                pageContext.TimeOffset,
                pageContext.TimelineDuration,
                preservePlayback: true);
        }
        else if (FilePathBox.Text.Length > 0)
        {
            RenderRoll(FilePathBox.Text);
        }
        SetMode(waterfallMode);
        if (!App.Player.IsPlaying && notes.Count == 0)
        {
            RefreshPlayabilityDetailText();
        }
        if (App.Player.IsPlaying)
        {
            StartTimers();
        }
        UpdateControls();
        syncTimer?.Start();
    }

    private void PlayerPage_Unloaded(object sender, RoutedEventArgs e)
    {
        syncTimer?.Stop();
        StopTimers();
        isSeeking = false;
        seekValueChanged = false;
        App.GameKeys.ReleaseAll();
        App.InputGuard.Stop();
        App.InputGuard.StatusChanged -= InputGuard_StatusChanged;
        App.Player.PlayingChanged -= Player_PlayingChanged;
        App.Player.ProgressChanged -= Player_ProgressChanged;
        LocalizationService.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(string language)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded) return;
            LoadAudioOptions();
            RefreshKeyboardModeLabel();
            UpdateControls();
            UpdateGuardStatus();
            App.InputGuard.RefreshLanguage();
            UpdateGameWindowStatus();
            RefreshPlayabilityDetailText();
        });
    }

    private void RefreshPlayabilityDetailText()
    {
        if (notes.Count == 0)
        {
            PlayabilityDetailText.Text = L10n.T("play.selectMidiToCalc");
            return;
        }
        var playability = MidiPlayer.CalculatePlayability(notes);
        PlayabilityDetailText.Text = playability.TotalNotes == 0
            ? L10n.T("play.noPlayableNotes")
            : L10n.F("play.playabilityDetail", playability.LyrePitchNotes, playability.TotalNotes);
    }

    private void InputGuard_StatusChanged(string status)
    {
        DispatcherQueue.TryEnqueue(() => GuardText.Text = status);
    }

    /// <summary>Pushes the current in-game playback selection to the player.</summary>
    private void ApplyGameOutput()
    {
        App.GameKeys.BackgroundMode = BackgroundModeCheck.IsChecked == true;
        App.Player.PlayInGame = InGameButton.IsChecked == true;
        App.Player.AutoFold = AutoFoldCheck.IsChecked == true;
        App.Player.GameOutput = App.GameKeys;
        App.InputGuard.Enabled = GuardCheck.IsChecked == true;
        UpdateGameDependentOptions();
        gameWarningShown = false;
        App.GameKeys.ClearFailure();
        // 守卫只在原神内弹奏时有意义；已经暂停或停止时启动它也不会有副作用。
        if (App.Player.PlayInGame && App.InputGuard.Enabled && App.Player.IsPlaying)
        {
            App.InputGuard.Start();
        }
        else
        {
            App.InputGuard.Stop();
        }

        UpdateGuardStatus();
    }

    private void GuardCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (loadingSettings) return;
        ApplyGameOutput();
        SaveGameSettings();
    }

    /// <summary>刷新守卫相关的界面状态与说明文字。</summary>
    private void UpdateGuardStatus()
    {
        if (InGameButton.IsChecked != true)
        {
            GuardText.Text = string.Empty;
            return;
        }

        if (!App.InputGuard.HasSignature)
        {
            GuardText.Text = L10n.T("play.guardAutoSample");
            return;
        }

        GuardText.Text = App.InputGuard.Enabled
            ? L10n.F("play.guardEnabled", App.InputGuard.SampleCount)
            : L10n.T("play.guardOff");
    }

    private void InGameButton_Click(object sender, RoutedEventArgs e)
    {
        ApplyGameOutput();
        UpdateGameWindowStatus();
        SaveGameSettings();
    }

    /// <summary>
    /// 后台模式和演奏守卫只在原神内弹奏时有意义，未启用时置灰，
    /// 保留勾选状态，下次启用原神内弹奏时自动恢复。
    /// </summary>
    private void UpdateGameDependentOptions()
    {
        var inGame = InGameButton.IsChecked == true;
        BackgroundModeCheck.IsEnabled = inGame;
        GuardCheck.IsEnabled = inGame;
        if (!inGame) GameWindowText.Text = string.Empty;
    }

    private void BackgroundMode_Changed(object sender, RoutedEventArgs e)
    {
        if (loadingSettings) return;
        ApplyGameOutput();
        UpdateGameWindowStatus();
        SaveGameSettings();
    }

    private void AutoFoldCheck_Changed(object sender, RoutedEventArgs e)
    {
        ApplyGameOutput();
        SaveGameSettings();
        // Restoring the saved setting while the page loads must not touch
        // the visualization before the sheet is rendered.
        if (loadingSettings) return;
        // Reflect the folded keys on the sheet and rebuild the running
        // schedule so both local sound and game keys switch immediately.
        ReinitializeVisualization();
        App.Player.RestartForAutoFoldChange();
    }

    /// <summary>
    /// Folds the displayed notes onto the current instrument's keys when
    /// automatic folding is enabled, matching what is actually played.
    /// </summary>
    private void ReinitializeVisualization()
    {
        RefreshKeyboardModeLabel();
        if (visualization is null || notes.Count == 0) return;
        InitializeVisualization(visualization);
        visualization.Update(App.Player.CurrentPosition);
    }

    private IReadOnlyList<MidiPlayer.MidiNote> DisplayNotes()
    {
        if (AutoFoldCheck.IsChecked != true) return notes;
        // Match MidiPlayer exactly: a null instrument (Windows synth) folds
        // into the 21-key lyre range.
        return notes
            .Select(note => note with
            {
                Pitch = PlaybackFold.Apply(note.Pitch, App.Player.Instrument?.Layout),
            })
            .ToList();
    }

    private void InitializeVisualization(IMidiVisualization mode)
    {
        var displayedNotes = DisplayNotes();
        var layout = App.Player.Instrument?.Layout;
        var playable = displayedNotes
            .Select(note => layout is null
                ? MidiPlayabilityCalculator.IsDirectLyrePitch(note.Pitch)
                : layout.IsExactPlayablePitch(note.Pitch))
            .ToList();
        Func<int, bool> pitchPlayable = layout is null
            ? MidiPlayabilityCalculator.IsDirectLyrePitch
            : layout.IsExactPlayablePitch;
        mode.Initialize(RollViewport, displayedNotes, duration, playable, pitchPlayable);
        RefreshKeyboardModeLabel();
    }

    private void RefreshKeyboardModeLabel()
    {
        KeyboardModeButton.Content =
            KeyboardVisualization.DisplayNameFor(App.Player.Instrument?.Layout);
    }

    private void DetectGame_Click(object sender, RoutedEventArgs e) => UpdateGameWindowStatus();

    private void SaveGameSettings()
    {
        var settings = AppSettings.Load();
        settings.PlayInGame = InGameButton.IsChecked == true;
        settings.PlayInGameBackground = BackgroundModeCheck.IsChecked == true;
        settings.PlayInGameGuard = GuardCheck.IsChecked == true;
        settings.AutoFold = AutoFoldCheck.IsChecked == true;
        AppSettings.Save(settings);
    }

    private void UpdateGameWindowStatus()
    {
        var elevated = GameKeySender.IsProcessElevated();
        ElevateButton.Visibility = elevated ? Visibility.Collapsed : Visibility.Visible;
        if (App.GameKeys.RefreshWindow())
        {
            GameWindowText.Text = elevated
                ? L10n.F("play.connected", App.GameKeys.GameWindowTitle)
                : L10n.T("play.connectedNeedAdmin");
            return;
        }
        GameWindowText.Text = InGameButton.IsChecked == true ? L10n.T("play.gameNotDetected") : string.Empty;
    }

    /// <summary>Relaunches elevated so input can reach the elevated game window.</summary>
    private void Elevate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas",
            });
            Application.Current.Exit();
        }
        catch (Exception ex)
        {
            _ = ShowMessageAsync(L10n.T("play.cannotElevate"), ex.Message);
        }
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        string? path;
        try
        {
            path = await PickerHelper.PickFileAsync(".mid", ".midi");
        }
        catch (Exception ex)
        {
            _ = ShowMessageAsync(L10n.T("common.cannotOpenPicker"), ex.Message);
            return;
        }
        if (path is null) return;
        FilePathBox.Text = path;
        RenderRoll(path);
    }

    private void OpenFileLocation_Click(object sender, RoutedEventArgs e)
    {
        var path = FilePathBox.Text.Trim();
        if (path.Length == 0)
        {
            _ = ShowMessageAsync(L10n.T("play.noFileSelectedTitle"), L10n.T("play.noFileSelectedContent"));
            return;
        }
        var folder = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            _ = ShowMessageAsync(L10n.T("common.folderMissing"), L10n.T("common.folderPathMissing"));
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{path}\"",
            UseShellExecute = true,
        });
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (App.Player.IsPlaying)
        {
            App.Player.Pause();
            return;
        }
        if (App.Player.IsPaused)
        {
            App.Player.Resume();
            return;
        }
        var path = FilePathBox.Text.Trim();
        if (path.Length == 0 || !File.Exists(path))
        {
            _ = ShowMessageAsync(L10n.T("common.missingFile"), L10n.T("common.selectValidMidi"));
            return;
        }
        if (notes.Count == 0)
        {
            RenderRoll(path);
        }
        if (App.Player.PlayInGame)
        {
            var startResult = GamePlaybackPrerequisites.Check(
                App.GameKeys,
                App.Player.PlayInGame,
                App.GameKeys.BackgroundMode);
            if (startResult == GamePlaybackStartResult.RequiresAdministrator)
            {
                _ = ShowMessageAsync(
                    L10n.T("common.adminRequired"),
                    L10n.T("play.adminPlayerContent"));
                return;
            }
            if (startResult == GamePlaybackStartResult.GameWindowNotFound)
            {
                _ = ShowMessageAsync(L10n.T("common.gameWindowNotFound"), L10n.T("play.noGameFrontPlayerContent"));
                return;
            }
        }
        App.Player.Play(new[] { path });
        if (visualization is null) SetMode(waterfallMode);
        else visualization.Reset();
        StartTimers();
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => App.Player.Stop();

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
    }

    private async void AudioBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AudioBox.SelectedItem is not ComboBoxItem item) return;
        var folder = item.Tag?.ToString() ?? string.Empty;
        // Persist the choice before loading. Switching pages cancels the
        // visual lifetime of this page, so saving after the await would lose
        // the selection, and the Windows-synth / already-applied branches
        // return before reaching the end of this method.
        SaveAudioInstrument(folder);
        if (SelectionMatchesPlayback(folder)) return;
        var continuation = PlaybackContinuation.Capture(
            App.Player.IsPlaying,
            App.Player.IsPaused);
        if (continuation.ShouldPause)
        {
            // Keep the native pause state and playback event index intact.
            // Replaying from a time offset resets the event stream and makes
            // the waterfall timeline jump after an instrument change.
            App.Player.Pause();
        }
        var sequence = App.Instruments.NextLoadSequence();
        if (folder.Length == 0)
        {
            App.Player.SetInstrument(null, sequence);
            ReinitializeVisualization();
            ResumeAfterInstrumentChange(continuation);
            return;
        }
        PlayButton.IsEnabled = false;
        try
        {
            var applied = await Task.Run(() => App.Instruments.LoadInstrument(folder, sequence));
            if (!applied) return;
            App.Player.SetInstrument(App.Instruments, sequence);
            App.Instruments.SetDeviceVolume(App.Player.Volume);
            if (!IsLoaded) return;
            if (App.Instruments.Layout.IsDrumKit)
            {
                SetMode(keyboardMode);
            }
            ReinitializeVisualization();
            ResumeAfterInstrumentChange(continuation);
        }
        catch (Exception ex)
        {
            App.Player.SetInstrument(null, sequence);
            _ = ShowMessageAsync(L10n.T("common.instrumentLoadFailed"), ex.Message);
        }
        finally
        {
            if (IsLoaded)
            {
                PlayButton.IsEnabled = true;
            }
        }
    }

    private static void SaveAudioInstrument(string folder)
    {
        var settings = AppSettings.Load();
        settings.AudioInstrument = folder;
        AppSettings.Save(settings);
    }

    private bool SelectionMatchesPlayback(string folder)
    {
        if (!App.Player.HasSelection) return false;
        if (folder.Length == 0) return App.Player.Instrument is null;
        return App.Player.Instrument is not null
            && string.Equals(
                Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)),
                App.Instruments.CurrentInstrument,
                StringComparison.OrdinalIgnoreCase);
    }

    private void ResumeAfterInstrumentChange(PlaybackContinuation continuation)
    {
        if (!continuation.ShouldResume || !App.Player.IsPaused) return;
        App.Player.Resume();
    }

    private void VolumeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        var volume = e.NewValue / 100.0;
        App.Player.Volume = volume;
        App.Instruments.SetDeviceVolume(volume);
        VolumeText.Text = (int)Math.Round(volume * 100) + "%";
        var settings = AppSettings.Load();
        settings.Volume = volume;
        AppSettings.Save(settings);
    }

    private void BoostSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        var boost = e.NewValue / 100.0;
        App.Player.VelocityBoost = boost;
        BoostText.Text = (int)Math.Round(boost * 100) + "%";
        var settings = AppSettings.Load();
        settings.VelocityBoost = boost;
        AppSettings.Save(settings);
    }

    private void Player_PlayingChanged(bool playing)
    {
        LogPlaybackState(playing ? "EVENT playing" : "EVENT stopped");
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateControls();
            if (playing)
            {
                uiIdle = false;
                uiIdleFrames = 0;
                StartTimers();
                // 守卫跟着演奏跑：暂停、停止或切到本地播放时立即停下的检测。
                if (App.Player.PlayInGame && App.InputGuard.Enabled)
                {
                    App.InputGuard.Start();
                }
            }
            else if (App.Player.IsPaused)
            {
                StopTimers();
                App.InputGuard.Stop();
            }
            else if (!App.Player.IsPlaying)
            {
                StopTimers();
                App.InputGuard.Stop();
                visualization?.Reset();
            }
        });
    }

    private void Player_ProgressChanged(string file, double position, double total)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            progressState.UpdateFromPlayer(total);
            var directoryContext = PlaybackSheetResolver.ResolveDirectoryContext(
                App.Player.PlayingFolder,
                App.Player.CurrentFile,
                App.Player.CurrentFileStart,
                total);
            if (directoryContext is not null
                && File.Exists(directoryContext.FilePath)
                && (!string.Equals(
                        renderedSheetFile,
                        directoryContext.FilePath,
                        StringComparison.OrdinalIgnoreCase)
                    || Math.Abs(renderedSheetOffset - directoryContext.TimeOffset) > 0.001))
            {
                FilePathBox.Text = directoryContext.FilePath;
                RenderRoll(
                    directoryContext.FilePath,
                    directoryContext.TimeOffset,
                    directoryContext.TimelineDuration,
                    preservePlayback: true);
            }
            UpdatePlaybackProgress(position, total);
        });
    }

    private void OnFrame()
    {
        var position = App.Player.CurrentPosition;
        if (!App.Player.IsPlaying)
        {
            // The stop notification can be swallowed while the user is
            // dragging the progress bar. Require several consecutive idle
            // frames: right after a seek the new run thread may not have
            // published its clock yet, and reacting to that single frame
            // would stop the timers before the sheet actually finished.
            if (App.Player.IsPaused)
            {
                uiIdleFrames = 0;
                return;
            }
            uiIdleFrames++;
            if (uiIdleFrames < IdleFramesBeforeReset || uiIdle)
            {
                return;
            }
            uiIdle = true;
            DispatcherQueue.TryEnqueue(() =>
            {
                StopTimers();
                UpdateControls();
            });
            return;
        }
        uiIdle = false;
        uiIdleFrames = 0;
        visualization?.Update(position);
        if (position - lastUiUpdate >= 0.25)
        {
            lastUiUpdate = position;
            DispatcherQueue.TryEnqueue(() =>
            {
                var total = progressState.ResolveFrameDuration(
                    App.Player.CurrentDuration,
                    duration);
                UpdatePlaybackProgress(position, total);
            });
        }
    }

    private void UpdatePlaybackProgress(double position, double total)
    {
        var displayDuration = total > 0
            ? total
            : progressState.ResolveFrameDuration(App.Player.CurrentDuration, duration);
        seekToolTipConverter.Duration = displayDuration;
        if (isSeeking) return;
        TimeText.Text = FormatTime(position) + " / " + FormatTime(displayDuration);
        SetProgressSilently(progressState.CalculatePercent(position, displayDuration));
    }

    private double CurrentTimelineDuration()
        => progressState.ResolveFrameDuration(App.Player.CurrentDuration, duration);

    private void SetProgressSilently(double percent)
    {
        suppressProgressSync = true;
        try
        {
            PlayProgress.Value = percent;
        }
        finally
        {
            suppressProgressSync = false;
        }
    }

    private void PlayProgress_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!PlayProgress.IsEnabled) return;
        isSeeking = true;
        seekValueChanged = false;
    }

    private void PlayProgress_PointerReleased(object sender, PointerRoutedEventArgs e)
        => FinishSeeking(commit: true);

    private void PlayProgress_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
        => FinishSeeking(commit: true);

    private void PlayProgress_PointerCanceled(object sender, PointerRoutedEventArgs e)
        => FinishSeeking(commit: false);

    private void FinishSeeking(bool commit)
    {
        if (!isSeeking) return;
        isSeeking = false;
        if (!commit || !seekValueChanged)
        {
            UpdatePlaybackProgress(App.Player.CurrentPosition, CurrentTimelineDuration());
            return;
        }
        CommitSeek(PlayProgress.Value);
    }

    private void PlayProgress_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (suppressProgressSync) return;
        var total = CurrentTimelineDuration();
        if (total <= 0) return;
        seekToolTipConverter.Duration = total;
        if (isSeeking)
        {
            seekValueChanged = true;
            var preview = PlaybackProgressState.PercentToPosition(e.NewValue, total);
            TimeText.Text = FormatTime(preview) + " / " + FormatTime(total);
            return;
        }
        CommitSeek(e.NewValue);
    }

    private void CommitSeek(double percent)
    {
        var total = CurrentTimelineDuration();
        if (!PlaybackProgressState.CanSeek(
                total > 0,
                App.Player.IsPlaying,
                App.Player.IsPaused))
        {
            UpdatePlaybackProgress(App.Player.CurrentPosition, total);
            return;
        }
        var target = PlaybackProgressState.PercentToPosition(percent, total);
        App.Player.Seek(target);
        lastUiUpdate = -1;
        lastKeyAnimation = -1;
        visualization?.Update(App.Player.CurrentPosition);
        UpdatePlaybackProgress(App.Player.CurrentPosition, CurrentTimelineDuration());
    }

    private void OnKeyFrame()
    {
        if (!App.Player.IsPlaying) return;
        if (!gameWarningShown && App.Player.PlayInGame && App.GameKeys.LastFailure is { } failure)
        {
            gameWarningShown = true;
            App.GameKeys.ClearFailure();
            _ = ShowMessageAsync(L10n.T("play.cannotPlayGameTitle"), failure);
        }
        var position = App.Player.CurrentPosition;
        if (position - lastKeyAnimation < 0.033) return;
        lastKeyAnimation = position;
        visualization?.UpdateKeyAnimation(position);
    }

    private void StartTimers()
    {
        // Playback may restart from 0, so the throttle markers must not keep the
        // previous sheet's timeline or every update would be skipped.
        lastKeyAnimation = -1;
        lastUiUpdate = -1;
        renderTimer?.Start();
        keyTimer?.Start();
    }

    private void StopTimers()
    {
        renderTimer?.Stop();
        keyTimer?.Stop();
    }

    /// <summary>
    /// Self-healing state sync. Compares the player's real state with what the
    /// controls show and corrects a mismatch, so a swallowed stop notification
    /// can never leave the page on "暂停/停止" after the sheet has finished.
    /// </summary>
    private void SyncPlaybackState()
    {
        var playing = App.Player.IsPlaying;
        var paused = App.Player.IsPaused;
        // A run whose thread is stuck in the synth driver never reports its
        // stop, but the clock has still reached the end. Treat "position at
        // the end while nominally playing" as finished so the controls reset.
        var total = CurrentTimelineDuration();
        var atEnd = total > 0
            && App.Player.CurrentPosition >= total - 0.05
            && !paused;
        if (atEnd && playing)
        {
            LogPlaybackState("SYNC reached end while thread still active, resetting");
            App.Player.Stop();
            playing = false;
        }
        var expected = playing ? L10n.T("common.pause") : paused ? L10n.T("common.resume") : L10n.T("common.play");
        if (PlayText.Text == expected && StopButton.IsEnabled == (playing || paused))
        {
            return;
        }
        LogPlaybackState(
            $"SYNC controls said '{PlayText.Text}' enabled={StopButton.IsEnabled}, " +
            $"player playing={playing} paused={paused}");
        UpdateControls();
        if (!playing && !paused)
        {
            StopTimers();
            visualization?.Reset();
        }
    }

    private void LogPlaybackState(string label)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GenshinMusicStudio");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:HH:mm:ss.fff}] STATE {label}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    private void UpdateControls()
    {
        var playing = App.Player.IsPlaying;
        var paused = App.Player.IsPaused;
        PlayIcon.Glyph = playing ? "\uE769" : "\uE768";
        PlayText.Text = playing ? L10n.T("common.pause") : paused ? L10n.T("common.resume") : L10n.T("common.play");
        StopButton.IsEnabled = playing || paused;
        var total = CurrentTimelineDuration();
        var canSeek = PlaybackProgressState.CanSeek(total > 0, playing, paused);
        if (!canSeek && isSeeking)
        {
            isSeeking = false;
            seekValueChanged = false;
            UpdatePlaybackProgress(App.Player.CurrentPosition, total);
        }
        PlayProgress.IsEnabled = canSeek;
    }

    private void RenderRoll(
        string path,
        double timeOffset = 0,
        double timelineDuration = 0,
        bool preservePlayback = false)
    {
        // Loading a different sheet must not leave the previous one playing:
        // the old thread would keep reporting progress against the new timeline.
        if (!preservePlayback
            && !string.Equals(App.Player.CurrentFile, path, StringComparison.OrdinalIgnoreCase))
        {
            App.Player.Stop();
            SetProgressSilently(0);
        }
        try
        {
            var (parsedNotes, fileDuration) = MidiFileParser.ParseNotes(path);
            var timelineNotes = PlaybackSheetResolver.OffsetNotes(parsedNotes, timeOffset);
            notes = timelineNotes
                .Select(note => new MidiPlayer.MidiNote(
                    note.Start,
                    note.End,
                    note.Pitch,
                    note.Velocity))
                .ToList();
            duration = timelineDuration > 0 ? timelineDuration : fileDuration;
            renderedSheetFile = path;
            renderedSheetOffset = Math.Max(0, timeOffset);
        }
        catch (Exception ex)
        {
            _ = ShowMessageAsync(L10n.T("common.cannotReadMidi"), ex.Message);
            return;
        }
        if (notes.Count == 0)
        {
            PlayabilityText.Text = "0.0%";
            PlayabilityDetailText.Text = L10n.T("play.noPlayableNotes");
            _ = ShowMessageAsync(L10n.T("common.noNotes"), L10n.T("common.noNotesInMidi"));
            return;
        }
        // 选中文件后立即显示，不依赖播放或谱面渲染是否成功。
        var playability = MidiPlayer.CalculatePlayability(notes);
        PlayabilityText.Text = playability.RatioText;
        PlayabilityDetailText.Text = playability.TotalNotes == 0
            ? L10n.T("play.noPlayableNotes")
            : L10n.F("play.playabilityDetail", playability.LyrePitchNotes, playability.TotalNotes);
        if (visualization is null) SetMode(waterfallMode);
        else InitializeVisualization(visualization);
        LogState("RenderRoll: " + Path.GetFileName(path));
        if (preservePlayback && (App.Player.IsPlaying || App.Player.IsPaused))
        {
            visualization?.Update(App.Player.CurrentPosition);
            UpdatePlaybackProgress(App.Player.CurrentPosition, duration);
        }
        else
        {
            TimeText.Text = "0:00 / " + FormatTime(duration);
        }
    }

    private void SetMode(IMidiVisualization mode)
    {
        visualization = mode;
        WaterfallModeButton.IsChecked = mode == waterfallMode;
        KeyboardModeButton.IsChecked = mode == keyboardMode;
        InitializeVisualization(mode);
        if (notes.Count > 0)
        {
            LogState("SetMode: " + mode.Name);
        }
    }

    private void LogState(string label)
    {
        try
        {
            var logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GenshinMusicStudio");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(Path.Combine(logDir, "crash.log"),
                $"[{DateTime.Now:HH:mm:ss}] STATE {label}: notes={notes.Count} duration={duration:F2}s viewport={RollViewport.ActualWidth:F0}x{RollViewport.ActualHeight:F0} children={RollViewport.Children.Count}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    private void WaterfallMode_Click(object sender, RoutedEventArgs e) => SetMode(waterfallMode);

    private void KeyboardMode_Click(object sender, RoutedEventArgs e) => SetMode(keyboardMode);

    private static string FormatTime(double seconds)
    {
        return string.Format("{0:0}:{1:00}", (int)(seconds / 60), (int)seconds % 60);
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
