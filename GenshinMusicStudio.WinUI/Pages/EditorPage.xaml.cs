using System.Diagnostics;
using GenshinMusicStudio.Core.Localization;
using GenshinMusicStudio_WinUI.Services;
using GenshinMusicStudio.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Path = System.IO.Path;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace GenshinMusicStudio_WinUI.Pages;

public sealed partial class EditorPage : Page
{
    private readonly PianoRollEditor roll = new();
    private MidiEditorDocument? document;
    private string? loadedPath;
    private bool dirty;
    private bool suppressZoom;
    private bool suppressLength;
    private bool suppressTotalDuration;
    private bool suppressLayout;
    private bool suppressEditorProgress;
    private bool suppressInstrument;
    private bool isExpandedView;
    private CancellationTokenSource? instrumentLoadCts;
    private bool instrumentChangeInProgress;
    private bool instrumentResumeAfterChange;
    private bool editorPlaybackOwned;
    private bool editorPlaybackStarting;
    private bool editorResumeAfterScrub;
    private bool editorOriginalPlayInGame;
    private bool editorOverrodePlayInGame;
    private bool isEditorSeeking;
    private double editorPlaybackStartPosition;
    private string? editorPreviewPath;
    private DispatcherQueueTimer? editorSyncTimer;
    private bool editorRenderFrameAttached;
    private long lastEditorProgressUiTimestamp;
    private readonly SeekTimeTooltipConverter editorSeekToolTipConverter = new();

    private KeyboardLayoutPreset CurrentKeyLayout
        => KeyLayoutBox.SelectedItem is ComboBoxItem { Tag: string id }
            ? KeyboardLayoutPresets.Find(id)
            : KeyboardLayoutPresets.FullMidi;

    public EditorPage()
    {
        InitializeComponent();
        ZoomSlider.Minimum = 30;
        ZoomSlider.Maximum = 400;
        ZoomSlider.Value = 100;
        LoadInstrumentOptions();
        PopulateKeyLayouts(null);
        LocalizationService.LanguageChanged += OnLanguageChanged;
        EditorPlaybackSlider.ThumbToolTipValueConverter = editorSeekToolTipConverter;
        EditorPlaybackSlider.AddHandler(
            UIElement.PointerPressedEvent,
            new PointerEventHandler(EditorPlaybackSlider_PointerPressed),
            handledEventsToo: true);
        EditorPlaybackSlider.AddHandler(
            UIElement.PointerReleasedEvent,
            new PointerEventHandler(EditorPlaybackSlider_PointerReleased),
            handledEventsToo: true);
        EditorPlaybackSlider.AddHandler(
            UIElement.PointerCaptureLostEvent,
            new PointerEventHandler(EditorPlaybackSlider_PointerCaptureLost),
            handledEventsToo: true);
        EditorPlaybackSlider.AddHandler(
            UIElement.PointerCanceledEvent,
            new PointerEventHandler(EditorPlaybackSlider_PointerCanceled),
            handledEventsToo: true);
        roll.SelectionChanged += Roll_SelectionChanged;
        roll.DocumentChanged += Roll_DocumentChanged;
        roll.ZoomChanged += Roll_ZoomChanged;
        roll.PlayheadScrubStarted += Roll_PlayheadScrubStarted;
        roll.PlayheadScrubbed += Roll_PlayheadScrubbed;
        roll.PlayheadScrubCompleted += Roll_PlayheadScrubCompleted;
        // Independent of PlayingChanged: restores the editor UI even if the
        // stop notification is lost or the run thread never exits.
        editorSyncTimer = DispatcherQueue.CreateTimer();
        editorSyncTimer.Interval = TimeSpan.FromMilliseconds(100);
        editorSyncTimer.Tick += (_, _) => SyncEditorPlaybackState();
        Loaded += EditorPage_Loaded;
        Unloaded += EditorPage_Unloaded;
        KeyDown += EditorPage_KeyDown;
    }

    private void EditorPage_Loaded(object sender, RoutedEventArgs e)
    {
        LocalizationService.LanguageChanged -= OnLanguageChanged;
        LocalizationService.LanguageChanged += OnLanguageChanged;
        PopulateKeyLayouts((KeyLayoutBox.SelectedItem as ComboBoxItem)?.Tag?.ToString());
        LoadInstrumentOptions();
        SetAddNoteMode(AddNoteButton.IsChecked == true);
        SetExpandedView(false);
        App.Player.PlayingChanged -= Player_PlayingChanged;
        App.Player.PlayingChanged += Player_PlayingChanged;
        App.Player.ProgressChanged -= Player_ProgressChanged;
        App.Player.ProgressChanged += Player_ProgressChanged;
        roll.SetKeyLayout(CurrentKeyLayout);
        if (document is not null && RollViewport.Children.Count == 0)
        {
            roll.Initialize(RollViewport, document);
            roll.FocusCanvas();
        }
        UpdateUi();
        editorSyncTimer?.Start();
    }

    private void EditorPage_Unloaded(object sender, RoutedEventArgs e)
    {
        SetExpandedView(false);
        // Restore pane/bottom bar before cancelling pending loads.
        instrumentLoadCts?.Cancel();
        instrumentLoadCts = null;
        instrumentChangeInProgress = false;
        instrumentResumeAfterChange = false;
        InstrumentBox.IsEnabled = true;
        editorSyncTimer?.Stop();
        App.Player.PlayingChanged -= Player_PlayingChanged;
        App.Player.ProgressChanged -= Player_ProgressChanged;
        StopEditorRenderLoop();
        LocalizationService.LanguageChanged -= OnLanguageChanged;
        if (editorPlaybackOwned) StopEditorPlayback(resetPosition: false);
    }

    private void OnLanguageChanged(string language)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded) return;
            var selectedLayoutId = (KeyLayoutBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            PopulateKeyLayouts(selectedLayoutId);
            LoadInstrumentOptions();
            SetExpandedView(isExpandedView);
            SetAddNoteMode(AddNoteButton.IsChecked == true);
            UpdateLengthBox();
            UpdateUi();
        });
    }

    private void EditorPlay_Click(object sender, RoutedEventArgs e)
    {
        if (document is null) return;
        if (editorPlaybackOwned && App.Player.IsPlaying)
        {
            App.Player.Pause();
            return;
        }
        if (editorPlaybackOwned && App.Player.IsPaused)
        {
            App.Player.Resume();
            return;
        }
        StartEditorPlayback();
    }

    private void EditorStop_Click(object sender, RoutedEventArgs e)
        => StopEditorPlayback(resetPosition: true);

    private void StartEditorPlayback()
    {
        if (document is null) return;
        if (editorPlaybackOwned) StopEditorPlayback(resetPosition: false);

        var position = Math.Clamp(roll.PlaybackPosition, 0, document.Duration);
        if (document.Duration - position < 0.01)
        {
            // The playhead is already at the end. Do not silently restart the
            // whole sheet; keep it at the finished position.
            StopEditorPlayback(resetPosition: false);
            roll.SetPlaybackPosition(document.Duration);
            UpdateEditorPlaybackProgress(document.Duration, document.Duration);
            UpdateEditorPlaybackUi();
            return;
        }
        editorPlaybackStarting = true;
        try
        {
            var previewDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GenshinMusicStudio");
            Directory.CreateDirectory(previewDirectory);
            editorPreviewPath = Path.Combine(previewDirectory, "editor-preview.mid");
            document.Save(editorPreviewPath);

            editorOriginalPlayInGame = App.Player.PlayInGame;
            editorOverrodePlayInGame = App.Player.PlayInGame;
            // The editor preview is for checking edits locally. It must not
            // unexpectedly type into Genshin just because in-game output is
            // enabled on the player page.
            App.Player.PlayInGame = false;
            roll.SetPlaybackPosition(position);
            // Play starts by stopping the current selection, so ownership is
            // applied only after that internal stop has raised its event.
            App.Player.Play(new[] { editorPreviewPath }, startAt: position);
            editorPlaybackOwned = true;
            StartEditorRenderLoop();
            UpdateEditorPlaybackUi();
        }
        catch (Exception ex)
        {
            editorPlaybackOwned = false;
            RestoreEditorPlaybackMode();
            CleanupEditorPreviewFile();
            _ = ShowMessageAsync(L10n.T("ed.previewFailed"), ex.Message);
        }
        finally
        {
            editorPlaybackStarting = false;
        }
    }

    private void StopEditorPlayback(bool resetPosition)
    {
        var position = resetPosition ? 0 : roll.PlaybackPosition;
        var wasOwned = editorPlaybackOwned;
        editorPlaybackOwned = false;
        editorPlaybackStarting = false;
        editorResumeAfterScrub = false;
        isEditorSeeking = false;
        StopEditorRenderLoop();

        if (wasOwned) App.Player.Stop();
        RestoreEditorPlaybackMode();
        CleanupEditorPreviewFile();
        if (document is not null)
        {
            roll.SetPlaybackPosition(position);
            if (resetPosition) roll.RevealPlayhead();
        }
        UpdateEditorPlaybackUi();
    }

    private void RestoreEditorPlaybackMode()
    {
        if (!editorOverrodePlayInGame) return;
        App.Player.PlayInGame = editorOriginalPlayInGame;
        editorOverrodePlayInGame = false;
    }

    private void CleanupEditorPreviewFile()
    {
        var path = editorPreviewPath;
        editorPreviewPath = null;
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // A stale preview can be overwritten on the next playback.
        }
    }

    private void EditorRenderFrame_Rendering(object? sender, object args)
    {
        if (!editorPlaybackOwned || !App.Player.IsPlaying || isEditorSeeking || document is null) return;
        var position = Math.Clamp(App.Player.CurrentPosition, 0, document.Duration);
        roll.SetPlaybackPosition(position);
        roll.FollowPlayback();
        UpdateEditorPlaybackProgressThrottled(position, document.Duration);
    }

    private void StartEditorRenderLoop()
    {
        if (editorRenderFrameAttached) return;
        editorRenderFrameAttached = true;
        lastEditorProgressUiTimestamp = 0;
        CompositionTarget.Rendering += EditorRenderFrame_Rendering;
    }

    private void StopEditorRenderLoop()
    {
        if (!editorRenderFrameAttached) return;
        editorRenderFrameAttached = false;
        CompositionTarget.Rendering -= EditorRenderFrame_Rendering;
    }

    private void Player_PlayingChanged(bool playing)
    {
        // MidiPlayer.Play() first stops the previous selection, which raises a
        // transient false event. Ignore events raised during this handoff or
        // the editor mistakes the new preview for a finished playback.
        if (editorPlaybackStarting) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!editorPlaybackOwned)
            {
                UpdateEditorPlaybackUi();
                return;
            }

            if (playing)
            {
                StartEditorRenderLoop();
            }
            else if (App.Player.IsPaused)
            {
                StopEditorRenderLoop();
                if (!isEditorSeeking && !instrumentChangeInProgress)
                {
                    var position = Math.Clamp(
                        App.Player.CurrentPosition,
                        0,
                        document?.Duration ?? 0);
                    roll.SetPlaybackPosition(position);
                    UpdateEditorPlaybackProgress(position, document?.Duration ?? 0);
                }
            }
            else if (!App.Player.IsPlaying && !instrumentChangeInProgress)
            {
                // Only treat a stop notification as completion when the player
                // has not already resumed (e.g. rapid pause -> resume during an
                // instrument change dispatches the pause's false after Resume).
                FinishEditorPlayback();
            }
            UpdateEditorPlaybackUi();
        });
    }

    /// <summary>
    /// Restores the editor after a natural finish: playhead at the end,
    /// ownership released and the temporary preview file removed. Shared by
    /// the PlayingChanged handler and the self-healing sync timer.
    /// </summary>
    private void FinishEditorPlayback()
    {
        StopEditorRenderLoop();
        var end = document?.Duration ?? 0;
        roll.SetPlaybackPosition(end);
        UpdateEditorPlaybackProgress(end, end);
        editorPlaybackOwned = false;
        editorPlaybackStarting = false;
        RestoreEditorPlaybackMode();
        CleanupEditorPreviewFile();
    }

    /// <summary>
    /// Compares the real player state with the editor's playback UI and
    /// corrects a mismatch. Covers the case where the stop notification is
    /// lost while scrubbing or the playback thread never exits.
    /// </summary>
    private void SyncEditorPlaybackState()
    {
        if (!editorPlaybackOwned || editorPlaybackStarting || isEditorSeeking)
        {
            return;
        }
        var playing = App.Player.IsPlaying;
        var paused = App.Player.IsPaused;
        var duration = document?.Duration ?? 0;
        var position = App.Player.CurrentPosition;
        // Only treat "at the end" as finished when the playhead is not still
        // at the point playback began, so a just-started preview is not reset.
        var atEnd = duration > 0
            && position >= duration - 0.05
            && position > editorPlaybackStartPosition + 0.01;
        if (!paused && (!playing || atEnd))
        {
            // The sheet reached the end (or the run vanished) without a stop
            // notification. Treat it as a natural finish.
            FinishEditorPlayback();
            UpdateEditorPlaybackUi();
            return;
        }
        var expected = playing ? L10n.T("common.pause") : L10n.T("common.resume");
        if (EditorPlayText.Text != expected || !EditorStopButton.IsEnabled)
        {
            UpdateEditorPlaybackUi();
        }
    }

    private void Player_ProgressChanged(string file, double position, double total)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!editorPlaybackOwned || document is null || isEditorSeeking) return;
            if (!string.IsNullOrEmpty(file)
                && !string.Equals(file, editorPreviewPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            var duration = document.Duration;
            var current = Math.Clamp(position, 0, duration);
            // During active playback the per-frame loop is the single source
            // of visual updates. Out-of-order 200ms progress callbacks used to
            // issue a second ChangeView with a slightly older position, which
            // made the smoothly scrolling sheet wobble backwards.
            if (App.Player.IsPlaying) return;
            roll.SetPlaybackPosition(current);
            UpdateEditorPlaybackProgress(current, duration);
        });
    }

    private void Roll_PlayheadScrubStarted()
    {
        BeginEditorSeek(roll.PlaybackPosition);
    }

    private void Roll_PlayheadScrubbed(double position)
    {
        if (document is null) return;
        // Scrubbing only updates the position. The roll's edge auto-scroll
        // owns HorizontalOffset; RevealPlayhead is intentionally not called.
        var current = Math.Clamp(position, 0, document.Duration);
        roll.SetPlaybackPosition(current);
        UpdateEditorPlaybackProgressThrottled(current, document.Duration);
    }

    private void Roll_PlayheadScrubCompleted(double position, bool commit)
    {
        CompleteEditorSeek(position, commit, revealPlayhead: false);
    }

    private void EditorPlaybackSlider_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!EditorPlaybackSlider.IsEnabled || document is null) return;
        BeginEditorSeek(roll.PlaybackPosition);
    }

    private void EditorPlaybackSlider_PointerReleased(object sender, PointerRoutedEventArgs e)
        => FinishSliderSeek(commit: true);

    private void EditorPlaybackSlider_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
        => FinishSliderSeek(commit: true);

    private void EditorPlaybackSlider_PointerCanceled(object sender, PointerRoutedEventArgs e)
        => FinishSliderSeek(commit: false);

    private void EditorPlaybackSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (suppressEditorProgress || document is null || document.Duration <= 0) return;
        var position = e.NewValue / 100.0 * document.Duration;
        if (isEditorSeeking)
        {
            PreviewEditorSeek(position);
            return;
        }
        CommitEditorSeek(position);
    }

    private void FinishSliderSeek(bool commit)
    {
        if (!isEditorSeeking || document is null) return;
        var position = EditorPlaybackSlider.Value / 100.0 * document.Duration;
        CompleteEditorSeek(position, commit, revealPlayhead: true);
    }

    private void BeginEditorSeek(double startPosition)
    {
        if (document is null || isEditorSeeking) return;
        isEditorSeeking = true;
        editorPlaybackStartPosition = startPosition;
        editorResumeAfterScrub = editorPlaybackOwned && App.Player.IsPlaying;
        if (editorResumeAfterScrub) App.Player.Pause();
        StopEditorRenderLoop();
    }

    private void PreviewEditorSeek(double position)
    {
        if (document is null) return;
        var current = Math.Clamp(position, 0, document.Duration);
        roll.SetPlaybackPosition(current);
        roll.RevealPlayhead();
        UpdateEditorPlaybackProgress(current, document.Duration);
    }

    private void CompleteEditorSeek(double position, bool commit, bool revealPlayhead)
    {
        if (!isEditorSeeking || document is null) return;
        var resume = editorResumeAfterScrub;
        editorResumeAfterScrub = false;
        isEditorSeeking = false;
        var target = commit
            ? Math.Clamp(position, 0, document.Duration)
            : editorPlaybackStartPosition;
        CommitEditorSeek(target, revealPlayhead);
        if (resume && editorPlaybackOwned && App.Player.IsPaused)
        {
            App.Player.Resume();
        }
        UpdateEditorPlaybackUi();
    }

    private void CommitEditorSeek(double position, bool revealPlayhead = true)
    {
        if (document is null) return;
        var target = Math.Clamp(position, 0, document.Duration);
        roll.SetPlaybackPosition(target);
        if (revealPlayhead) roll.RevealPlayhead();
        if (editorPlaybackOwned && (App.Player.IsPlaying || App.Player.IsPaused))
        {
            App.Player.Seek(target);
        }
        UpdateEditorPlaybackProgress(target, document.Duration);
    }

    private void UpdateEditorPlaybackProgress(double position, double duration)
    {
        lastEditorProgressUiTimestamp = Stopwatch.GetTimestamp();
        if (duration <= 0)
        {
            EditorPlaybackTime.Text = "0:00 / 0:00";
            SetEditorProgressSilently(0);
            return;
        }
        editorSeekToolTipConverter.Duration = duration;
        var current = Math.Clamp(position, 0, duration);
        EditorPlaybackTime.Text = FormatTime(current) + " / " + FormatTime(duration);
        SetEditorProgressSilently(current / duration * 100.0);
    }

    private void UpdateEditorPlaybackProgressThrottled(double position, double duration)
    {
        var now = Stopwatch.GetTimestamp();
        if (lastEditorProgressUiTimestamp != 0
            && now - lastEditorProgressUiTimestamp < Stopwatch.Frequency / 20)
        {
            return;
        }
        UpdateEditorPlaybackProgress(position, duration);
    }

    private void SetEditorProgressSilently(double percent)
    {
        suppressEditorProgress = true;
        try
        {
            EditorPlaybackSlider.Value = Math.Clamp(percent, 0, 100);
        }
        finally
        {
            suppressEditorProgress = false;
        }
    }

    private void UpdateEditorPlaybackUi()
    {
        var hasDocument = document is not null && document.Duration > 0;
        var playing = editorPlaybackOwned && App.Player.IsPlaying;
        var paused = editorPlaybackOwned && App.Player.IsPaused;
        EditorPlayButton.IsEnabled = hasDocument;
        EditorPlayIcon.Glyph = playing ? "\uE769" : "\uE768";
        EditorPlayText.Text = playing ? L10n.T("common.pause") : paused ? L10n.T("common.resume") : L10n.T("ed.preview");
        EditorStopButton.IsEnabled = hasDocument;
        EditorPlaybackSlider.IsEnabled = hasDocument;
        if (!hasDocument)
        {
            EditorPlaybackTime.Text = "0:00 / 0:00";
            SetEditorProgressSilently(0);
            return;
        }
        if (isEditorSeeking) return;
        var position = editorPlaybackOwned
            ? App.Player.CurrentPosition
            : roll.PlaybackPosition;
        UpdateEditorPlaybackProgress(position, document!.Duration);
    }

    private static string FormatTime(double seconds)
    {
        var totalSeconds = (int)Math.Round(Math.Max(0, seconds), MidpointRounding.AwayFromZero);
        return string.Format("{0}:{1:00}", totalSeconds / 60, totalSeconds % 60);
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
        => await OpenAsync();

    private async Task OpenAsync()
    {
        if (dirty)
        {
            var choice = await new ContentDialog
            {
                Title = L10n.T("ed.unsavedTitle"),
                Content = L10n.T("ed.unsavedContent"),
                PrimaryButtonText = L10n.T("ed.discardAndOpen"),
                CloseButtonText = L10n.T("common.cancel"),
                XamlRoot = XamlRoot,
            }.ShowAsync();
            if (choice != ContentDialogResult.Primary) return;
        }

        string? path;
        try
        {
            path = await PickerHelper.PickFileAsync(".mid", ".midi");
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(L10n.T("common.cannotOpenPicker"), ex.Message);
            return;
        }
        if (path is null) return;
        LoadFile(path);
    }

    private void LoadFile(string path)
    {
        try
        {
            var (notes, duration) = MidiFileParser.ParseNotes(path);
            if (notes.Count == 0)
            {
                _ = ShowMessageAsync(L10n.T("common.noNotes"), L10n.T("common.noNotesInMidi"));
                return;
            }
            if (editorPlaybackOwned) StopEditorPlayback(resetPosition: false);
            roll.Detach();
            document = new MidiEditorDocument(notes, duration);
            loadedPath = path;
            dirty = false;
            SetAddNoteMode(false);
            FilePathBox.Text = path;
            roll.Initialize(RollViewport, document);
            roll.FocusCanvas();
            TotalDurationBox.IsEnabled = true;
            UpdateUi();
            suppressTotalDuration = true;
            try
            {
                TotalDurationBox.Text = FormatSecondsText(document.Duration);
            }
            finally
            {
                suppressTotalDuration = false;
            }
        }
        catch (Exception ex)
        {
            _ = ShowMessageAsync(L10n.T("common.cannotReadMidi"), ex.Message);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
        => await SaveAsync();

    private async Task SaveAsync()
    {
        if (document is null) return;
        string? path;
        try
        {
            path = await PickerHelper.PickSaveFileAsync(
                Path.GetFileNameWithoutExtension(loadedPath ?? "edited") + "-edited.mid",
                ".mid");
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(L10n.T("ed.cannotOpenSaveDialog"), ex.Message);
            return;
        }
        if (path is null) return;
        try
        {
            document.Save(path);
            dirty = false;
            UpdateUi();
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(L10n.T("ed.saveFailed"), ex.Message);
        }
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => document?.Undo();

    private void Redo_Click(object sender, RoutedEventArgs e) => document?.Redo();

    private void Delete_Click(object sender, RoutedEventArgs e)
        => document?.Delete(roll.Selection);

    private void SelectAll_Click(object sender, RoutedEventArgs e) => roll.SelectAll();

    private void AddNoteButton_Click(object sender, RoutedEventArgs e)
        => SetAddNoteMode(AddNoteButton.IsChecked == true);

    private void TransposeDown_Click(object sender, RoutedEventArgs e) => Transpose(-1);

    private void TransposeUp_Click(object sender, RoutedEventArgs e) => Transpose(1);

    private void OctaveDown_Click(object sender, RoutedEventArgs e) => Transpose(-12);

    private void OctaveUp_Click(object sender, RoutedEventArgs e) => Transpose(12);

    private void Transpose(int semitones)
        => roll.TransposeSelection(semitones);

    private async void Fold_Click(object sender, RoutedEventArgs e)
    {
        if (document is null) return;
        var layout = CurrentKeyLayout;
        var indexes = roll.Selection.Count > 0 ? roll.Selection.ToArray() : null;
        var changed = document.FoldToPitches(indexes, layout.KeyPitches);
        if (changed == 0)
        {
            var scope = L10n.T(indexes is null ? "ed.allNotes" : "ed.selectedNotes");
            await ShowMessageAsync(L10n.T("ed.noFoldNeededTitle"), L10n.F("ed.noFoldNeededContent", scope, L10n.LayoutName(layout)));
        }
    }

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        if (document is null) return;
        var layout = CurrentKeyLayout;
        var removed = document.DeleteNotInPitches(layout.KeyPitches);
        if (removed == 0)
        {
            await ShowMessageAsync(L10n.T("ed.noUnplayableTitle"), L10n.F("ed.noUnplayableContent", L10n.LayoutName(layout)));
        }
    }

    private async void Trim_Click(object sender, RoutedEventArgs e)
    {
        if (document is null) return;
        var removed = document.DeleteShorterThan(0.05);
        if (removed == 0)
        {
            await ShowMessageAsync(L10n.T("ed.noNoiseTitle"), L10n.T("ed.noNoiseContent"));
        }
    }

    private void ZoomSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (suppressZoom) return;
        roll.PixelsPerSecond = e.NewValue;
        UpdateZoomIndicator();
    }

    private void Roll_ZoomChanged(double percent)
    {
        suppressZoom = true;
        try
        {
            ZoomSlider.Value = Math.Clamp(percent, ZoomSlider.Minimum, ZoomSlider.Maximum);
        }
        finally
        {
            suppressZoom = false;
        }
        UpdateZoomIndicator();
    }

    private void UpdateZoomIndicator()
    {
        ZoomPercentText.Text = $"{Math.Round(roll.ZoomPercent)}%";
    }

    private void ExpandedMode_Click(object sender, RoutedEventArgs e)
        => SetExpandedView(!isExpandedView);

    private void SetExpandedView(bool expanded)
    {
        ExpandButton.Content = L10n.T(expanded ? "ed.collapse" : "ed.expand");
        ToolTipService.SetToolTip(ExpandButton, L10n.T(expanded ? "ed.collapseTip" : "ed.expandTip"));
        IntroPanel.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        FileBarBorder.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        FooterStatsPanel.Visibility = Visibility.Visible;
        if (isExpandedView != expanded)
        {
            isExpandedView = expanded;
            PageRoot.Padding = expanded ? new Thickness(12, 10, 12, 12) : new Thickness(24, 18, 24, 24);
            PageRoot.RowSpacing = expanded ? 8 : 12;
            if (expanded) roll.FocusCanvas();
        }
        if (App.MainWindow is not null) App.MainWindow.SetEditorExpandedMode(expanded);
        UpdateUi();
    }

    private void PopulateKeyLayouts(string? selectedId)
    {
        selectedId ??= "full";
        suppressLayout = true;
        try
        {
            KeyLayoutBox.Items.Clear();
            ComboBoxItem? target = null;
            foreach (var preset in KeyboardLayoutPresets.All)
            {
                var item = new ComboBoxItem
                {
                    Content = L10n.LayoutName(preset),
                    Tag = preset.Id,
                };
                KeyLayoutBox.Items.Add(item);
                if (string.Equals(preset.Id, selectedId, StringComparison.OrdinalIgnoreCase)) target = item;
            }
            KeyLayoutBox.SelectedItem = target ?? (ComboBoxItem)KeyLayoutBox.Items[0];
        }
        finally
        {
            suppressLayout = false;
        }
    }

    private void LoadInstrumentOptions()
    {
        suppressInstrument = true;
        try
        {
            InstrumentCatalog.Populate(InstrumentBox);
            SyncInstrumentSelection();
        }
        finally
        {
            suppressInstrument = false;
        }
    }

    private void SyncInstrumentSelection()
    {
        string folder;
        if (App.Player.HasSelection)
        {
            folder = App.Player.Instrument is { } instrument
                ? Path.Combine(InstrumentCatalog.InstrumentsRoot, instrument.CurrentInstrument)
                : string.Empty;
        }
        else
        {
            folder = InstrumentCatalog.SavedFolder();
        }
        suppressInstrument = true;
        try
        {
            InstrumentCatalog.SelectFolder(InstrumentBox, folder);
        }
        finally
        {
            suppressInstrument = false;
        }
    }

    private async void InstrumentBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressInstrument) return;
        var box = (ComboBox)sender;
        var folder = box.SelectedItem is ComboBoxItem item ? item.Tag?.ToString() ?? string.Empty : string.Empty;
        if (InstrumentChangeMatches(folder)) return;

        await ApplyInstrumentAsync(folder);
    }

    private bool InstrumentChangeMatches(string folder)
    {
        if (folder.Length == 0) return App.Player.Instrument is null;
        return App.Player.Instrument is not null
            && string.Equals(
                Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)),
                App.Instruments.CurrentInstrument,
                StringComparison.OrdinalIgnoreCase);
    }

    private async Task ApplyInstrumentAsync(string folder)
    {
        instrumentLoadCts?.Cancel();
        var cts = new CancellationTokenSource();
        instrumentLoadCts = cts;
        var token = cts.Token;

        var alreadyPausedForSwitch = instrumentChangeInProgress && instrumentResumeAfterChange;
        var continuation = PlaybackContinuation.Capture(App.Player.IsPlaying, App.Player.IsPaused);
        if (continuation.ShouldPause) App.Player.Pause();

        var sequence = App.Instruments.NextLoadSequence();
        instrumentChangeInProgress = true;
        instrumentResumeAfterChange = continuation.ShouldResume || alreadyPausedForSwitch;
        InstrumentBox.IsEnabled = false;
        try
        {
            if (folder.Length == 0)
            {
                App.Player.SetInstrument(null, sequence);
            }
            else
            {
                var applied = await Task.Run(() => App.Instruments.LoadInstrument(folder, sequence), token);
                if (token.IsCancellationRequested || !applied) return;
                App.Player.SetInstrument(App.Instruments, sequence);
                App.Instruments.SetDeviceVolume(App.Player.Volume);
            }

            var settings = AppSettings.Load();
            settings.AudioInstrument = folder;
            AppSettings.Save(settings);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                SyncInstrumentSelection();
                await ShowMessageAsync(L10n.T("ed.instrumentLoadFailed"), ex.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(instrumentLoadCts, cts))
            {
                instrumentLoadCts.Dispose();
                instrumentLoadCts = null;
                InstrumentBox.IsEnabled = true;
                instrumentChangeInProgress = false;
                var resume = instrumentResumeAfterChange;
                instrumentResumeAfterChange = false;
                // Keep paused playback paused when it was already paused before
                // the switch; only resume if it was actively playing.
                if (resume && App.Player.IsPaused) App.Player.Resume();
            }
        }
    }

    private void KeyLayoutBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressLayout) return;
        roll.SetKeyLayout(CurrentKeyLayout);
        UpdateUi();
    }

    private async void EditorPage_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = IsKeyDown(VirtualKey.Control);
        var shift = IsKeyDown(VirtualKey.Shift);

        if (e.Key == VirtualKey.F11)
        {
            SetExpandedView(!isExpandedView);
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == VirtualKey.O)
        {
            e.Handled = true;
            await OpenAsync();
            return;
        }
        if (document is null) return;
        if (ctrl && e.Key == VirtualKey.S)
        {
            e.Handled = true;
            await SaveAsync();
            return;
        }

        // Text and numeric editors keep their normal editing shortcuts.
        if (IsTextEditingControlFocused()) return;

        switch (e.Key)
        {
            case VirtualKey.Delete:
                document.Delete(roll.Selection);
                e.Handled = true;
                break;
            case VirtualKey.Z when ctrl:
                if (shift) document.Redo();
                else document.Undo();
                e.Handled = true;
                break;
            case VirtualKey.Y when ctrl:
                document.Redo();
                e.Handled = true;
                break;
            case VirtualKey.A when ctrl:
                roll.SelectAll();
                e.Handled = true;
                break;
            case VirtualKey.N when !ctrl && !shift:
                SetAddNoteMode(!roll.InsertMode);
                e.Handled = true;
                break;
            case VirtualKey.Escape:
                if (roll.InsertMode) SetAddNoteMode(false);
                else roll.ClearSelection();
                e.Handled = true;
                break;
            case VirtualKey.Left when roll.Selection.Count > 0:
                if (shift) roll.ResizeSelection(-TimeStep(ctrl));
                else roll.NudgeSelection(-TimeStep(ctrl), 0);
                e.Handled = true;
                break;
            case VirtualKey.Right when roll.Selection.Count > 0:
                if (shift) roll.ResizeSelection(TimeStep(ctrl));
                else roll.NudgeSelection(TimeStep(ctrl), 0);
                e.Handled = true;
                break;
            case VirtualKey.Up when roll.Selection.Count > 0:
                roll.TransposeSelection(shift ? 12 : 1);
                e.Handled = true;
                break;
            case VirtualKey.Down when roll.Selection.Count > 0:
                roll.TransposeSelection(shift ? -12 : -1);
                e.Handled = true;
                break;
        }
    }

    private static bool IsKeyDown(VirtualKey key)
        => (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key)
            & Windows.UI.Core.CoreVirtualKeyStates.Down) == Windows.UI.Core.CoreVirtualKeyStates.Down;

    private bool IsTextEditingControlFocused()
    {
        if (XamlRoot is null) return false;
        return FocusManager.GetFocusedElement(XamlRoot) is TextBox
            or RichEditBox
            or PasswordBox
            or AutoSuggestBox
            or NumberBox
            or ComboBox;
    }

    private static double TimeStep(bool ctrl) => ctrl ? 0.5 : 0.05;

    private void SetAddNoteMode(bool enabled)
    {
        roll.InsertMode = enabled;
        AddNoteButton.IsChecked = enabled;
        AddNoteButton.Content = L10n.T(enabled ? "ed.addNoteOn" : "ed.addNote");
    }

    private void Roll_SelectionChanged() => UpdateUi();

    private void Roll_DocumentChanged()
    {
        if (editorPlaybackOwned) StopEditorPlayback(resetPosition: false);
        dirty = true;
        UpdateUi();
    }

    private void UpdateUi()
    {
        if (SaveButton is null || StatsText is null || KeyLayoutBox is null) return;
        var hasDocument = document is not null;
        SaveButton.IsEnabled = hasDocument;
        SelectAllButton.IsEnabled = hasDocument;
        AddNoteButton.IsEnabled = hasDocument;
        FoldButton.IsEnabled = hasDocument;
        CleanButton.IsEnabled = hasDocument;
        TrimButton.IsEnabled = hasDocument;
        UndoButton.IsEnabled = document?.CanUndo == true;
        RedoButton.IsEnabled = document?.CanRedo == true;
        var hasSelection = roll.Selection.Count > 0;
        DeleteButton.IsEnabled = hasDocument && hasSelection;
        UpdateEditorPlaybackUi();
        UpdateLengthBox();
        TransposeDownButton.IsEnabled = hasDocument;
        TransposeUpButton.IsEnabled = hasDocument;
        OctaveDownButton.IsEnabled = hasDocument;
        OctaveUpButton.IsEnabled = hasDocument;

        if (document is null)
        {
            SelectionText.Text = L10n.T("ed.fileNotOpen");
            StatsText.Text = string.Empty;
            DirtyText.Text = string.Empty;
            return;
        }

        SelectionText.Text = hasSelection
            ? L10n.F("ed.selectedCount", roll.Selection.Count)
            : L10n.T("ed.noSelectionHint");
        var direct = MidiPlayabilityCalculator.AnalyzeDirect(
            document.Notes.Select(note => note.Pitch));
        var folded = MidiPlayabilityCalculator.Analyze(
            document.Notes.Select(note => note.Pitch));
        StatsText.Text = L10n.F(
            "ed.statsFormat",
            document.Notes.Count,
            document.Duration,
            direct.RatioText,
            folded.RatioText,
            L10n.LayoutName(CurrentKeyLayout));
        DirtyText.Text = dirty ? L10n.T("ed.unsavedMark") : string.Empty;
        suppressTotalDuration = true;
        try
        {
            if (!Equals(FocusManager.GetFocusedElement(XamlRoot), TotalDurationBox))
            {
                TotalDurationBox.Text = FormatSecondsText(document.Duration);
            }
        }
        finally
        {
            suppressTotalDuration = false;
        }
    }

    private static string FormatSecondsText(double seconds)
        => Math.Round(seconds, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static bool IsPlainNumberText(string? text) => DurationTextParser.IsPlainNumber(text);

    private void UpdateLengthBox()
    {
        suppressLength = true;
        try
        {
            TotalDurationLabel.Opacity = document is not null ? 1.0 : 0.55;
            TotalDurationBox.PlaceholderText = L10n.T("ed.notOpened");
            if (document is not null && roll.Selection.Count == 1)
            {
                var index = roll.Selection.First();
                if (index < document.Notes.Count)
                {
                    var note = document.Notes[index];
                    LengthBox.IsEnabled = true;
                    LengthBox.PlaceholderText = "";
                    LengthLabel.Opacity = 1.0;
                    ToolTipService.SetToolTip(LengthLabel, L10n.T("ed.lengthSelectedLabelTip"));
                    ToolTipService.SetToolTip(LengthBox, L10n.T("ed.lengthSelectedBoxTip"));
                    if (!Equals(FocusManager.GetFocusedElement(XamlRoot), LengthBox))
                    {
                        LengthBox.Text = FormatSecondsText(note.End - note.Start);
                    }
                    return;
                }
            }

            LengthBox.IsEnabled = false;
            LengthLabel.Opacity = 0.55;
            ToolTipService.SetToolTip(LengthLabel, L10n.T("ed.lengthIdleLabelTip"));
            if (document is not null && roll.Selection.Count > 1)
            {
                LengthBox.Text = string.Empty;
                LengthBox.PlaceholderText = L10n.T("ed.multiSelectedPlaceholder");
                ToolTipService.SetToolTip(LengthBox, L10n.T("ed.lengthMultiBoxTip"));
                return;
            }

            LengthBox.Text = string.Empty;
            LengthBox.PlaceholderText = L10n.T("ed.noNoteSelected");
            ToolTipService.SetToolTip(LengthBox, L10n.T("ed.lengthIdleBoxTip"));
        }
        finally
        {
            suppressLength = false;
        }
    }

    private void LengthBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (suppressLength || document is null) return;
        if (!LengthBox.IsEnabled || roll.Selection.Count != 1) return;
        // Live-apply while typing plain numbers, but never rewrite Text mid-edit.
        if (!IsPlainNumberText(LengthBox.Text)) return;
        if (!DurationTextParser.TryParseSeconds(LengthBox.Text, out var seconds) || seconds <= 0) return;
        var index = roll.Selection.First();
        if (index >= document.Notes.Count) return;
        var note = document.Notes[index];
        document.ResizeNote(index, note.Start + Math.Max(0.05, seconds));
    }

    private void LengthBox_LostFocus(object sender, RoutedEventArgs e)
        => CommitLengthBoxText();

    private void LengthBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        CommitLengthBoxText();
        e.Handled = true;
    }

    private void CommitLengthBoxText()
    {
        if (suppressLength || document is null || !LengthBox.IsEnabled || roll.Selection.Count != 1) return;
        var index = roll.Selection.First();
        if (index < document.Notes.Count
            && DurationTextParser.TryParseSeconds(LengthBox.Text, out var seconds)
            && seconds > 0)
        {
            document.ResizeNote(index, document.Notes[index].Start + Math.Clamp(seconds, 0.05, 7200));
        }
        index = roll.Selection.Count == 1 ? roll.Selection.First() : -1;
        if (index < 0 || index >= document.Notes.Count)
        {
            UpdateLengthBox();
            return;
        }
        suppressLength = true;
        try
        {
            var note = document.Notes[index];
            LengthBox.Text = FormatSecondsText(note.End - note.Start);
        }
        finally
        {
            suppressLength = false;
        }
    }

    private void TotalDurationBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (suppressTotalDuration || document is null || !TotalDurationBox.IsEnabled) return;
        if (!IsPlainNumberText(TotalDurationBox.Text)) return;
        if (DurationTextParser.TryParseSeconds(TotalDurationBox.Text, out var seconds))
        {
            document.SetDuration(seconds);
        }
    }

    private void TotalDurationBox_LostFocus(object sender, RoutedEventArgs e)
        => CommitTotalDurationBoxText();

    private void TotalDurationBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        CommitTotalDurationBoxText();
        e.Handled = true;
    }

    private void CommitTotalDurationBoxText()
    {
        if (suppressTotalDuration || document is null) return;
        if (DurationTextParser.TryParseSeconds(TotalDurationBox.Text, out var seconds) && seconds >= 0)
        {
            document.SetDuration(Math.Min(7200, seconds));
        }
        suppressTotalDuration = true;
        try
        {
            TotalDurationBox.Text = FormatSecondsText(document.Duration);
        }
        finally
        {
            suppressTotalDuration = false;
        }
    }

    private void Help_Click(object sender, RoutedEventArgs e)
    {
        var content = new StackPanel { Spacing = 14 };

        content.Children.Add(BuildHelpGroup(
            L10n.T("ed.helpGroupMouse"),
            new (string, string)[]
            {
                (L10n.T("ed.actSelect"), L10n.T("ed.actSelectDesc")),
                (L10n.T("ed.actMove"), L10n.T("ed.actMoveDesc")),
                (L10n.T("ed.actResize"), L10n.T("ed.actResizeDesc")),
                (L10n.T("ed.actBox"), L10n.T("ed.actBoxDesc")),
                (L10n.T("ed.actInsert"), L10n.T("ed.actInsertDesc")),
                (L10n.T("ed.actSeek"), L10n.T("ed.actSeekDesc")),
            }));

        content.Children.Add(BuildHelpGroup(
            L10n.T("ed.helpGroupView"),
            new (string, string)[]
            {
                (L10n.T("ed.actWheelV"), L10n.T("ed.actWheelVDesc")),
                (L10n.T("ed.actWheelH"), L10n.T("ed.actWheelHDesc")),
                (L10n.T("ed.actMiddlePan"), L10n.T("ed.actMiddlePanDesc")),
                (L10n.T("ed.actZoom"), L10n.T("ed.actZoomDesc")),
                (L10n.T("ed.actExpand"), L10n.T("ed.actExpandDesc")),
            }));

        content.Children.Add(BuildHelpGroup(
            L10n.T("ed.helpGroupKeys"),
            new (string, string)[]
            {
                ("← / →", L10n.T("ed.keyArrowsLRDesc")),
                ("Shift + ← / →", L10n.T("ed.keyShiftLRDesc")),
                ("↑ / ↓", L10n.T("ed.keyArrowsUDDesc")),
                ("Shift + ↑ / ↓", L10n.T("ed.keyShiftUDDesc")),
                ("Delete", L10n.T("ed.keyDeleteDesc")),
                ("Ctrl + A", L10n.T("ed.keyCtrlADesc")),
                ("Ctrl + Z", L10n.T("ed.keyUndoDesc")),
                ("Ctrl + Y", L10n.T("ed.keyRedoDesc")),
                ("N", L10n.T("ed.keyNDesc")),
                ("Esc", L10n.T("ed.keyEscDesc")),
                ("Ctrl + O", L10n.T("ed.keyCtrlODesc")),
                ("Ctrl + S", L10n.T("ed.keyCtrlSDesc")),
                ("F11", L10n.T("ed.keyF11Desc")),
            }));

        var scroll = new ScrollViewer
        {
            Content = content,
            MaxHeight = 620,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var dialog = new ContentDialog
        {
            Title = L10n.T("ed.helpDialogTitle"),
            Content = scroll,
            CloseButtonText = L10n.T("common.ok"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 860.0;
        dialog.Resources["ContentDialogMinWidth"] = 680.0;
        _ = dialog.ShowAsync();
    }

    private static UIElement BuildHelpGroup(string title, (string Key, string Desc)[] rows)
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 14,
            Margin = new Thickness(0, 2, 0, 2),
        });

        var keyColWidth = LocalizationService.CurrentLanguage == "zh-CN" ? 186.0 : 212.0;
        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(keyColWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (var i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var keyBorder = new Border
            {
                Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"],
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 3, 8, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = rows[i].Key,
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
                    FontSize = 12,
                    TextWrapping = TextWrapping.NoWrap,
                },
            };
            var descBlock = new TextBlock
            {
                Text = rows[i].Desc,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                LineHeight = 18,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            };
            Grid.SetRow(keyBorder, i);
            Grid.SetRow(descBlock, i);
            Grid.SetColumn(descBlock, 1);
            grid.Children.Add(keyBorder);
            grid.Children.Add(descBlock);
        }

        panel.Children.Add(grid);
        return panel;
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
