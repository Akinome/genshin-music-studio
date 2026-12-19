using System.Diagnostics;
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
    private bool suppressEditorProgress;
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
        KeyLayoutBox.SelectedIndex = 0;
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
        editorSyncTimer?.Stop();
        App.Player.PlayingChanged -= Player_PlayingChanged;
        App.Player.ProgressChanged -= Player_ProgressChanged;
        StopEditorRenderLoop();
        if (editorPlaybackOwned) StopEditorPlayback(resetPosition: false);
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
            _ = ShowMessageAsync("试听失败", ex.Message);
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
                if (!isEditorSeeking)
                {
                    var position = Math.Clamp(
                        App.Player.CurrentPosition,
                        0,
                        document?.Duration ?? 0);
                    roll.SetPlaybackPosition(position);
                    UpdateEditorPlaybackProgress(position, document?.Duration ?? 0);
                }
            }
            else
            {
                // Natural playback completion keeps the playhead at the end.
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
        var expected = playing ? "暂停" : "继续";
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
        EditorPlayText.Text = playing ? "暂停" : paused ? "继续" : "试听";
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
        => string.Format("{0:0}:{1:00}", (int)(seconds / 60), (int)seconds % 60);

    private async void Open_Click(object sender, RoutedEventArgs e)
        => await OpenAsync();

    private async Task OpenAsync()
    {
        if (dirty)
        {
            var choice = await new ContentDialog
            {
                Title = "有未保存的修改",
                Content = "打开新文件会丢弃当前未保存的修改，确定继续吗？",
                PrimaryButtonText = "丢弃并打开",
                CloseButtonText = "取消",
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
            await ShowMessageAsync("无法打开文件选择器", ex.Message);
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
                _ = ShowMessageAsync("没有音符", "该 MIDI 文件中没有识别到音符。");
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
                TotalDurationBox.Value = Math.Round(document.Duration, 2);
            }
            finally
            {
                suppressTotalDuration = false;
            }
        }
        catch (Exception ex)
        {
            _ = ShowMessageAsync("无法读取 MIDI", ex.Message);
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
            await ShowMessageAsync("无法打开保存对话框", ex.Message);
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
            await ShowMessageAsync("保存失败", ex.Message);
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
            var scope = indexes is null ? "所有音符" : "选中音符";
            await ShowMessageAsync("无需折叠", $"{scope}都已落在「{layout.DisplayName}」的琴键上。");
        }
    }

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        if (document is null) return;
        var layout = CurrentKeyLayout;
        var removed = document.DeleteNotInPitches(layout.KeyPitches);
        if (removed == 0)
        {
            await ShowMessageAsync("没有不可弹音", $"所有音符都在「{layout.DisplayName}」的琴键上。");
        }
    }

    private async void Trim_Click(object sender, RoutedEventArgs e)
    {
        if (document is null) return;
        var removed = document.DeleteShorterThan(0.05);
        if (removed == 0)
        {
            await ShowMessageAsync("没有杂音", "没有短于 0.05 秒的音符。");
        }
    }

    private void ZoomSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (suppressZoom) return;
        roll.PixelsPerSecond = e.NewValue;
    }

    private void KeyLayoutBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        roll.SetKeyLayout(CurrentKeyLayout);
        UpdateUi();
    }

    private async void EditorPage_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = IsKeyDown(VirtualKey.Control);
        var shift = IsKeyDown(VirtualKey.Shift);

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
        AddNoteButton.Content = enabled ? "新建音符：开" : "新建音符";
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
            SelectionText.Text = "未打开文件";
            StatsText.Text = string.Empty;
            DirtyText.Text = string.Empty;
            return;
        }

        SelectionText.Text = hasSelection
            ? $"已选中 {roll.Selection.Count} 个音符"
            : "未选中音符（点击选择，空白处拖动框选）";
        var direct = MidiPlayabilityCalculator.AnalyzeDirect(
            document.Notes.Select(note => note.Pitch));
        var folded = MidiPlayabilityCalculator.Analyze(
            document.Notes.Select(note => note.Pitch));
        StatsText.Text =
            $"共 {document.Notes.Count} 个音符 · 时长 {document.Duration:F1}s · "
            + $"21键直接可播率 {direct.RatioText} · "
            + $"八度折叠后 {folded.RatioText} · 当前范围 {CurrentKeyLayout.DisplayName}";
        DirtyText.Text = dirty ? "● 未保存" : string.Empty;
        suppressTotalDuration = true;
        try
        {
            TotalDurationBox.Value = Math.Round(document.Duration, 2);
        }
        finally
        {
            suppressTotalDuration = false;
        }
    }

    private void UpdateLengthBox()
    {
        suppressLength = true;
        try
        {
            if (document is not null && roll.Selection.Count == 1)
            {
                var index = roll.Selection.First();
                if (index < document.Notes.Count)
                {
                    var note = document.Notes[index];
                    LengthBox.IsEnabled = true;
                    LengthBox.Value = Math.Round(note.End - note.Start, 2);
                    return;
                }
            }
            LengthBox.IsEnabled = false;
            LengthBox.Value = double.NaN;
        }
        finally
        {
            suppressLength = false;
        }
    }

    private void LengthBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (suppressLength || document is null) return;
        if (double.IsNaN(args.NewValue) || roll.Selection.Count != 1) return;
        var index = roll.Selection.First();
        if (index >= document.Notes.Count) return;
        var note = document.Notes[index];
        document.ResizeNote(index, note.Start + args.NewValue);
    }

    private void TotalDurationBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (suppressTotalDuration || document is null) return;
        if (double.IsNaN(args.NewValue)) return;
        document.SetDuration(args.NewValue);
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        await new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "确定",
            XamlRoot = XamlRoot,
        }.ShowAsync();
    }
}
