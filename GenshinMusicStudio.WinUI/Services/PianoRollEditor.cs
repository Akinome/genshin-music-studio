using System.Diagnostics;
using GenshinMusicStudio.Core;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using PointerUpdateKind = Microsoft.UI.Input.PointerUpdateKind;

namespace GenshinMusicStudio_WinUI.Services;

/// <summary>
/// Static piano-roll editor: pitch on the vertical axis, time on the
/// horizontal axis. Click selects, Ctrl+click toggles, dragging a note moves
/// it, dragging its right edge resizes it, dragging empty space box-selects.
/// Holding the middle mouse button drags to pan the canvas.
/// </summary>
public sealed class PianoRollEditor
{
    private sealed class EditorCanvas : Canvas
    {
        public void SetCursor(Microsoft.UI.Input.InputCursor? cursor) => ProtectedCursor = cursor;
    }

    private const double KeyLabelWidth = 64;
    private const double RowHeight = 18;
    private const double KeyColumnWidth = 18;
    private const double NoteNameColumnWidth = 34;
    private static readonly FontFamily LabelFontFamily =
        new("Cascadia Mono, Consolas, Microsoft YaHei UI");
    private const double ResizeGripWidth = 12;
    private const double InsertSnapSeconds = 0.05;
    private const double NewNoteDurationSeconds = 0.25;
    private const double AutoScrollEdge = 36;
    // Slow, steady scrolling while scrubbing; the old values raced ahead of
    // the pointer and made a small drag jump to the end of the sheet.
    private const double AutoScrollMinSpeed = 250;
    private const double AutoScrollMaxSpeed = 1000;
    private const double AutoScrollMaxFrameSeconds = 0.05;
    private const double WheelZoomStep = 1.12;
    private const double WheelScrollPixels = 120;

    private static readonly Color PlayableRowColor = Color.FromArgb(255, 34, 36, 44);
    private static readonly Color ChromaticRowColor = Color.FromArgb(255, 24, 25, 31);
    private static readonly Color NoteColor = Color.FromArgb(255, 86, 156, 255);
    private static readonly Color UnplayableNoteColor = Color.FromArgb(255, 200, 120, 70);
    private static readonly Color SelectedNoteColor = Color.FromArgb(255, 255, 196, 66);
    private static readonly Color GridLineColor = Color.FromArgb(255, 52, 55, 66);
    private static readonly Color SelectionBoxColor = Color.FromArgb(70, 120, 180, 255);
    private static readonly Color PlayheadColor = Color.FromArgb(255, 255, 88, 102);

    private Grid? viewport;
    private ScrollViewer? scroller;
    private EditorCanvas? canvas;
    private Rectangle? selectionBox;
    private Rectangle? playheadLine;
    private Rectangle? playheadHandle;
    private MidiEditorDocument? document;
    private Canvas? keyLabelLayer;
    private TranslateTransform? keyLabelTransform;
    private readonly Dictionary<int, Rectangle> noteRects = new();
    private readonly HashSet<int> selection = new();
    private readonly Dictionary<int, ParsedMidiNote> dragOrigins = new();

    private bool autoScrollFrameAttached;
    private long lastAutoScrollFrameTimestamp;
    private double pixelsPerSecond = 100;
    private bool draggingNote;
    private bool resizingNote;
    private bool pointerActive;
    private bool boxSelecting;
    private bool draggingPlayhead;
    private bool panningMiddleButton;
    private uint panPointerId;
    private Windows.Foundation.Point lastPanViewportPoint;
    private int dragIndex = -1;
    private double playbackPosition;
    private double? wheelZoomAnchorSeconds;
    private double? wheelZoomAnchorViewportX;
    private Windows.Foundation.Point dragStartPoint;
    private Windows.Foundation.Point lastPointerViewportPoint;
    private double dragOriginalStart;
    private double dragOriginalEnd;
    private KeyboardLayoutPreset keyLayout = KeyboardLayoutPresets.FullMidi;

    public event Action? SelectionChanged;
    public event Action? DocumentChanged;
    public event Action? PlayheadScrubStarted;
    public event Action<double>? PlayheadScrubbed;
    public event Action<double, bool>? PlayheadScrubCompleted;

    public IReadOnlyCollection<int> Selection => selection;

    public bool InsertMode { get; set; }

    public KeyboardLayoutPreset KeyLayout => keyLayout;

    private IReadOnlyList<int> ViewPitches => keyLayout.KeyPitches;

    private int ViewLowPitch => keyLayout.LowPitch;

    private int ViewHighPitch => keyLayout.HighPitch;

    public double PlaybackPosition
    {
        get => playbackPosition;
        set
        {
            playbackPosition = Math.Clamp(value, 0, document?.Duration ?? 0);
            if (!draggingPlayhead) UpdatePlayheadVisual();
        }
    }

    public double PixelsPerSecond
    {
        get => pixelsPerSecond;
        set
        {
            var clamped = Math.Clamp(value, 30, 400);
            if (Math.Abs(clamped - pixelsPerSecond) < 0.01) return;
            var oldPixelsPerSecond = pixelsPerSecond;
            pixelsPerSecond = clamped;
            Rebuild(oldPixelsPerSecond);
        }
    }

    public double ZoomPercent => Math.Round(pixelsPerSecond);

    public event Action<double>? ZoomChanged;

    public void Initialize(Grid owner, MidiEditorDocument editorDocument)
    {
        viewport = owner;
        document = editorDocument;
        document.Changed += Document_Changed;
        selection.Clear();

        owner.Children.Clear();
        scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Enabled,
            ZoomMode = ZoomMode.Disabled,
        };
        scroller.ViewChanged += Scroller_ViewChanged;
        canvas = new EditorCanvas
        {
            Background = new SolidColorBrush(Color.FromArgb(255, 20, 21, 26)),
            IsTabStop = true,
        };
        canvas.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Canvas_PointerPressed), true);
        canvas.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Canvas_PointerMoved), true);
        canvas.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Canvas_PointerReleased), true);
        canvas.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(Canvas_PointerCaptureLost), true);
        canvas.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Canvas_PointerWheelChanged), true);
        scroller.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Scroller_PointerWheelChanged), true);
        scroller.Content = canvas;
        owner.Children.Add(scroller);
        Rebuild();
    }

    public void Detach()
    {
        StopAutoScroll();
        panningMiddleButton = false;
        pointerActive = false;
        if (scroller is not null) scroller.RemoveHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Scroller_PointerWheelChanged));
        if (canvas is not null) canvas.RemoveHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Canvas_PointerWheelChanged));
        if (scroller is not null) scroller.ViewChanged -= Scroller_ViewChanged;
        if (document is not null) document.Changed -= Document_Changed;
        document = null;
        scroller = null;
        canvas = null;
        selectionBox = null;
        playheadLine = null;
        playheadHandle = null;
        keyLabelLayer = null;
        keyLabelTransform = null;
    }

    public void FocusCanvas() => canvas?.Focus(FocusState.Programmatic);

    public void SetKeyLayout(KeyboardLayoutPreset layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (string.Equals(keyLayout.Id, layout.Id, StringComparison.OrdinalIgnoreCase)) return;
        keyLayout = layout;
        if (document is not null)
        {
            selection.RemoveWhere(index =>
                index < 0
                || index >= document.Notes.Count
                || !layout.ContainsPitch(document.Notes[index].Pitch));
        }
        Rebuild();
        SelectionChanged?.Invoke();
    }

    /// <summary>
    /// Updates the playhead position only. Scrolling is deliberately kept
    /// separate: scrubbing uses the edge auto-scroll timer, one-off seeks can
    /// call <see cref="RevealPlayhead"/>, and active playback calls
    /// <see cref="FollowPlayback"/>.
    /// </summary>
    public void SetPlaybackPosition(double seconds)
    {
        PlaybackPosition = seconds;
    }

    /// <summary>
    /// Explicit one-off seek visibility helper (for example while dragging
    /// the slider). It is never called by playhead scrubbing.
    /// </summary>
    public void RevealPlayhead()
    {
        if (draggingPlayhead) return;
        EnsurePlayheadVisible();
    }

    /// <summary>
    /// Continuous playback follow. The playhead is free to travel across the
    /// sheet while it is in the front part of the viewport; once it reaches
    /// the right-side follow line, the sheet scrolls forward with it. This
    /// only moves forward, so playback never snaps the view backwards when
    /// the playhead is behind the currently visible area.
    /// </summary>
    public void FollowPlayback()
    {
        if (draggingPlayhead || scroller is null || document is null) return;
        var viewportWidth = ViewportWidth();
        var usable = viewportWidth - KeyLabelWidth;
        if (usable <= 0) return;

        var left = scroller.HorizontalOffset;
        var playheadX = TimeToX(playbackPosition);
        var followViewportX = KeyLabelWidth + usable * 0.70;
        var followX = left + followViewportX;
        if (playheadX <= followX + 0.5) return;

        var target = Math.Clamp(
            playheadX - followViewportX,
            0,
            Math.Max(0, scroller.ScrollableWidth));
        if (target <= left + 0.5) return;
        scroller.ChangeView(target, null, null, true);
    }

    public void SelectAll()
    {
        if (document is null) return;
        selection.Clear();
        for (var index = 0; index < document.Notes.Count; index++) selection.Add(index);
        RefreshNoteStyles();
        SelectionChanged?.Invoke();
    }

    public void ClearSelection()
    {
        SetSelection(Array.Empty<int>());
    }

    public void NudgeSelection(double secondsDelta, int semitoneDelta)
    {
        if (document is null || selection.Count == 0) return;
        if (document.MoveNotes(selection, secondsDelta, semitoneDelta) == 0) return;
        SetSelection(document.LastMovedIndexes);
    }

    public void ResizeSelection(double secondsDelta)
    {
        if (document is null || selection.Count == 0) return;
        var indexes = selection.ToArray();
        if (document.ResizeNotes(indexes, secondsDelta) == 0) return;
        SetSelection(indexes);
    }

    public void TransposeSelection(int semitones)
    {
        if (document is null) return;
        var indexes = selection.Count > 0
            ? selection.ToArray()
            : Enumerable.Range(0, document.Notes.Count).ToArray();
        if (document.Transpose(indexes, semitones) == 0) return;
        SetSelection(indexes);
    }

    private void Document_Changed()
    {
        selection.Clear();
        Rebuild();
        DocumentChanged?.Invoke();
        SelectionChanged?.Invoke();
    }

    private double RollHeight => ViewPitches.Count * RowHeight;

    private double TimeToX(double seconds) => KeyLabelWidth + seconds * pixelsPerSecond;

    private double XToTime(double x) => Math.Max(0, (x - KeyLabelWidth) / pixelsPerSecond);

    private double PitchToY(int pitch)
    {
        for (var index = ViewPitches.Count - 1; index >= 0; index--)
        {
            if (ViewPitches[index] == pitch)
            {
                return (ViewPitches.Count - 1 - index) * RowHeight;
            }
        }
        return 0;
    }

    private int YToPitch(double y)
    {
        var topIndex = (int)Math.Clamp(
            Math.Floor(y / RowHeight),
            0,
            Math.Max(0, ViewPitches.Count - 1));
        return ViewPitches[ViewPitches.Count - 1 - topIndex];
    }

    private void Rebuild()
        => Rebuild(pixelsPerSecond);

    private void Rebuild(double oldPixelsPerSecond)
    {
        if (canvas is null || document is null) return;
        var previousOffset = scroller?.HorizontalOffset ?? 0;
        var oldSecondsAtCursor = Math.Max(0, (previousOffset + KeyLabelWidth) / oldPixelsPerSecond);
        var anchorSeconds = wheelZoomAnchorSeconds;
        var anchorViewportX = wheelZoomAnchorViewportX;
        wheelZoomAnchorSeconds = null;
        wheelZoomAnchorViewportX = null;
        canvas.Children.Clear();
        noteRects.Clear();

        var width = Math.Max(TimeToX(document.Duration) + 120, 600);
        canvas.Width = width;
        canvas.Height = RollHeight;

        keyLabelTransform = new TranslateTransform();
        keyLabelLayer = new Canvas
        {
            Width = KeyLabelWidth,
            Height = RollHeight,
            IsHitTestVisible = false,
            RenderTransform = keyLabelTransform,
        };
        foreach (var pitch in ViewPitches)
        {
            var playable = MidiPlayabilityCalculator.IsDirectLyrePitch(pitch);
            var row = new Rectangle
            {
                Width = width,
                Height = RowHeight,
                Fill = new SolidColorBrush(playable ? PlayableRowColor : ChromaticRowColor),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(row, 0);
            Canvas.SetTop(row, PitchToY(pitch));
            canvas.Children.Add(row);
        }

        for (var second = 0; second <= document.Duration + 1; second++)
        {
            var line = new Rectangle
            {
                Width = 1,
                Height = RollHeight,
                Fill = new SolidColorBrush(GridLineColor),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(line, TimeToX(second));
            canvas.Children.Add(line);

            var timeLabel = new TextBlock
            {
                Text = second + "s",
                FontSize = 9,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 110, 115, 130)),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(timeLabel, TimeToX(second) + (second == 0 ? 10 : 4));
            Canvas.SetTop(timeLabel, 1);
            canvas.Children.Add(timeLabel);
        }

        for (var index = 0; index < document.Notes.Count; index++)
        {
            var note = document.Notes[index];
            if (!keyLayout.ContainsPitch(note.Pitch)) continue;
            var rect = new Rectangle
            {
                Width = Math.Max(4, (note.End - note.Start) * pixelsPerSecond),
                Height = RowHeight - 2,
                RadiusX = 3,
                RadiusY = 3,
                Tag = index,
            };
            Canvas.SetLeft(rect, TimeToX(note.Start));
            Canvas.SetTop(rect, PitchToY(note.Pitch) + 1);
            canvas.Children.Add(rect);
            noteRects[index] = rect;
        }

        RenderKeyLabelColumn();
        canvas.Children.Add(keyLabelLayer);

        selectionBox = new Rectangle
        {
            Fill = new SolidColorBrush(SelectionBoxColor),
            Stroke = new SolidColorBrush(Color.FromArgb(200, 120, 180, 255)),
            StrokeThickness = 1,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        canvas.Children.Add(selectionBox);
        playheadLine = new Rectangle
        {
            Width = 2,
            Height = RollHeight,
            Fill = new SolidColorBrush(PlayheadColor),
            IsHitTestVisible = false,
        };
        Canvas.SetTop(playheadLine, 0);
        canvas.Children.Add(playheadLine);
        playheadHandle = new Rectangle
        {
            Width = 11,
            Height = 9,
            RadiusX = 3,
            RadiusY = 3,
            Fill = new SolidColorBrush(PlayheadColor),
            IsHitTestVisible = false,
        };
        Canvas.SetTop(playheadHandle, 0);
        canvas.Children.Add(playheadHandle);
        UpdateStickyLabels();
        UpdatePlayheadVisual();
        RefreshNoteStyles();
        if (scroller is not null && Math.Abs(oldPixelsPerSecond - pixelsPerSecond) > 0.01)
        {
            var target = Math.Clamp(
                anchorSeconds is not null && anchorViewportX is not null
                    ? TimeToX(anchorSeconds.Value) - anchorViewportX.Value
                    : TimeToX(oldSecondsAtCursor) - KeyLabelWidth - (ViewportWidth() - KeyLabelWidth) * 0.1,
                0,
                Math.Max(0, scroller.ScrollableWidth));
            scroller.ChangeView(target, null, null, true);
        }
        ZoomChanged?.Invoke(ZoomPercent);
    }

    private void SetSelection(IEnumerable<int> indexes)
    {
        selection.Clear();
        if (document is not null)
        {
            foreach (var index in indexes)
            {
                if (index >= 0 && index < document.Notes.Count) selection.Add(index);
            }
        }
        RefreshNoteStyles();
        SelectionChanged?.Invoke();
    }

    private void UpdatePlayheadVisual()
    {
        if (playheadLine is null) return;
        var x = TimeToX(playbackPosition);
        Canvas.SetLeft(playheadLine, x - 1);
        if (playheadHandle is not null) Canvas.SetLeft(playheadHandle, x - 5.5);
    }

    private void UpdateStickyLabels()
    {
        if (scroller is null || keyLabelTransform is null) return;
        // Move the whole sticky column with one compositor transform instead
        // of repositioning ~88 Border elements on every ViewChanged.
        keyLabelTransform.X = scroller.HorizontalOffset;
    }

    /// <summary>
    /// Builds the sticky key column with two fixed-width, monospaced cells:
    /// the physical key on the left and the note name on the right. Previously
    /// both were concatenated into one proportional-font label, so "E F5" and
    /// "D#5" had different widths and the column looked ragged.
    /// </summary>
    private void RenderKeyLabelColumn()
    {
        if (keyLabelLayer is null) return;
        foreach (var pitch in ViewPitches)
        {
            // Labels follow the selected range: 21-key keeps its three rows,
            // 14-key instruments show QWERTYU over ASDFGHJ, and the drum kit
            // shows QW/AS and IO/KL. The full-MIDI arrangement range has no
            // in-game key bed of its own, so in-range notes keep the 21-key
            // lyre labels as a reference.
            var key = keyLayout.GameKeyForPitch(pitch);
            var playable = key.Length > 0;
            var keyForeground = new SolidColorBrush(Color.FromArgb(255, 120, 196, 255));
            var nameForeground = new SolidColorBrush(playable
                ? Color.FromArgb(255, 178, 184, 205)
                : Color.FromArgb(255, 104, 108, 124));

            var row = new Border
            {
                Width = KeyLabelWidth,
                Height = RowHeight,
                Background = new SolidColorBrush(playable
                    ? Color.FromArgb(246, 30, 32, 40)
                    : Color.FromArgb(246, 24, 25, 31)),
                IsHitTestVisible = false,
            };

            var grid = new Grid
            {
                Width = KeyLabelWidth,
                Height = RowHeight,
                Padding = new Thickness(6, 0, 6, 0),
                ColumnSpacing = 4,
            };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(KeyColumnWidth) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NoteNameColumnWidth) });

            var keyText = new TextBlock
            {
                Text = key,
                FontFamily = LabelFontFamily,
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = keyForeground,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            var nameText = new TextBlock
            {
                Text = PitchName(pitch),
                FontFamily = LabelFontFamily,
                FontSize = 11,
                Foreground = nameForeground,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            Grid.SetColumn(nameText, 1);
            grid.Children.Add(keyText);
            grid.Children.Add(nameText);
            row.Child = grid;

            Canvas.SetTop(row, PitchToY(pitch));
            keyLabelLayer.Children.Add(row);
        }
    }

    private void EnsurePlayheadVisible()
    {
        if (scroller is null || document is null || scroller.ViewportWidth <= 0) return;
        var x = TimeToX(playbackPosition);
        var left = scroller.HorizontalOffset;
        var viewportWidth = ViewportWidth();
        var right = left + viewportWidth;
        const double safeMargin = 28;
        double target;
        // The sticky key column covers the left 56 px of the viewport, so
        // "visible" starts at left + KeyLabelWidth rather than at left. Use
        // the same safe margin on both sheet edges and keep the playhead near
        // the edge it crossed instead of jumping it to 30% of the viewport.
        var sheetLeft = left + KeyLabelWidth;
        if (x < sheetLeft + safeMargin)
        {
            target = x - (KeyLabelWidth + safeMargin);
        }
        else if (x > right - safeMargin)
        {
            target = x - (viewportWidth - safeMargin);
        }
        else
        {
            return;
        }
        target = Math.Clamp(target, 0, scroller.ScrollableWidth);
        if (Math.Abs(target - left) > 0.5)
        {
            scroller.ChangeView(target, null, null, true);
        }
    }

    private void SetPlayheadFromPointer(double x)
    {
        if (document is null) return;
        playbackPosition = Math.Round(
            Math.Clamp(XToTime(x), 0, document.Duration), 2);
        UpdatePlayheadVisual();
        PlayheadScrubbed?.Invoke(playbackPosition);
    }

    private bool HitTestPlayhead(Windows.Foundation.Point point)
    {
        if (document is null || playheadLine is null) return false;
        return Math.Abs(point.X - TimeToX(playbackPosition)) <= 8
            && point.Y >= 0
            && point.Y <= RollHeight;
    }

    private void RefreshNoteStyles()
    {
        if (document is null) return;
        foreach (var (index, rect) in noteRects)
        {
            if (index >= document.Notes.Count) continue;
            var note = document.Notes[index];
            var playable = MidiPlayabilityCalculator.IsDirectLyrePitch(note.Pitch);
            rect.Fill = new SolidColorBrush(selection.Contains(index)
                ? SelectedNoteColor
                : playable ? NoteColor : UnplayableNoteColor);
            rect.Stroke = selection.Contains(index)
                ? new SolidColorBrush(Colors.White)
                : null;
            rect.StrokeThickness = selection.Contains(index) ? 1.5 : 0;
        }
    }

    private void Canvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (canvas is null || scroller is null || document is null) return;
        var point = e.GetCurrentPoint(canvas);
        if (point.Properties.PointerUpdateKind == PointerUpdateKind.MiddleButtonPressed)
        {
            BeginMiddlePan(e);
            return;
        }
        if (panningMiddleButton)
        {
            e.Handled = true;
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;
        if (PointerInKeyColumn(point.Position))
        {
            pointerActive = false;
            return;
        }
        canvas.Focus(FocusState.Pointer);
        pointerActive = true;
        dragStartPoint = point.Position;
        lastPointerViewportPoint = ToViewportPoint(point.Position);
        StopAutoScroll();

        var hitIndex = HitTestNote(point.Position);
        var ctrl = (Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
            & Windows.UI.Core.CoreVirtualKeyStates.Down) == Windows.UI.Core.CoreVirtualKeyStates.Down;

        if (HitTestPlayhead(point.Position))
        {
            dragIndex = -1;
            draggingNote = false;
            resizingNote = false;
            boxSelecting = false;
            draggingPlayhead = true;
            PlayheadScrubStarted?.Invoke();
            SetPlayheadFromPointer(point.Position.X);
            canvas.CapturePointer(e.Pointer);
            e.Handled = true;
            return;
        }

        if (InsertMode && hitIndex < 0)
        {
            pointerActive = false;
            var start = Math.Round(XToTime(point.Position.X) / InsertSnapSeconds) * InsertSnapSeconds;
            var pitch = YToPitch(point.Position.Y);
            var index = document.AddNote(start, start + NewNoteDurationSeconds, pitch);
            if (index >= 0) SetSelection(new[] { index });
            e.Handled = true;
            return;
        }

        if (hitIndex >= 0)
        {
            var note = document.Notes[hitIndex];
            var wasSelected = selection.Contains(hitIndex);
            if (ctrl)
            {
                if (wasSelected) selection.Remove(hitIndex);
                else selection.Add(hitIndex);
                RefreshNoteStyles();
                SelectionChanged?.Invoke();
                if (wasSelected)
                {
                    pointerActive = false;
                    e.Handled = true;
                    return;
                }
            }
            else if (!wasSelected)
            {
                selection.Clear();
                selection.Add(hitIndex);
            }
            RefreshNoteStyles();
            SelectionChanged?.Invoke();

            dragIndex = hitIndex;
            dragOriginalStart = note.Start;
            dragOriginalEnd = note.End;
            dragOrigins.Clear();
            foreach (var index in selection)
            {
                if (index >= 0 && index < document.Notes.Count)
                    dragOrigins[index] = document.Notes[index];
            }
            var noteRight = TimeToX(note.End);
            var noteWidth = noteRight - TimeToX(note.Start);
            var grip = Math.Min(ResizeGripWidth, Math.Max(4, noteWidth * 0.4));
            resizingNote = point.Position.X >= noteRight - grip;
            draggingNote = !resizingNote;
            canvas.CapturePointer(e.Pointer);
            e.Handled = true;
            return;
        }

        if (!ctrl) selection.Clear();
        RefreshNoteStyles();
        SelectionChanged?.Invoke();
        boxSelecting = true;
        if (selectionBox is not null)
        {
            selectionBox.Visibility = Visibility.Visible;
            Canvas.SetLeft(selectionBox, point.Position.X);
            Canvas.SetTop(selectionBox, point.Position.Y);
            selectionBox.Width = 0;
            selectionBox.Height = 0;
        }
        canvas.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Scroller_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (e.Handled || canvas is null || scroller is null) return;
        var point = e.GetCurrentPoint(canvas);
        if (point.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse) return;
        var delta = point.Properties.MouseWheelDelta;
        if (delta == 0) return;
        var ctrl = IsControlDown();
        var shift = IsShiftDown();
        if (ctrl || shift || point.Properties.IsHorizontalMouseWheel)
        {
            HandleWheel(delta, zoom: ctrl, horizontal: shift || point.Properties.IsHorizontalMouseWheel);
            e.Handled = true;
        }
    }

    private void Canvas_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (e.Handled || canvas is null || scroller is null) return;
        var point = e.GetCurrentPoint(canvas);
        if (point.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse) return;
        var delta = point.Properties.MouseWheelDelta;
        if (delta == 0) return;

        var ctrl = IsControlDown();
        var shift = IsShiftDown();
        var zoom = ctrl && !shift;
        var horizontal = !zoom && (shift || point.Properties.IsHorizontalMouseWheel);
        if (!zoom && !horizontal) return;

        var anchorViewportX = zoom
            ? Math.Clamp(point.Position.X - scroller.HorizontalOffset, KeyLabelWidth, ViewportWidth())
            : (double?)null;
        HandleWheel(delta, zoom, horizontal, anchorViewportX, point.Position.X);
        e.Handled = true;
    }

    private void HandleWheel(int delta, bool zoom, bool horizontal,
        double? anchorViewportX = null, double? anchorCanvasX = null)
    {
        if (scroller is null || canvas is null) return;
        if (zoom)
        {
            if (anchorViewportX is not null && anchorCanvasX is not null)
            {
                wheelZoomAnchorSeconds = XToTime(anchorCanvasX.Value);
                wheelZoomAnchorViewportX = anchorViewportX.Value;
            }
            var factor = delta > 0 ? WheelZoomStep : 1.0 / WheelZoomStep;
            PixelsPerSecond = pixelsPerSecond * factor;
            return;
        }

        var direction = delta > 0 ? -1 : 1;
        if (horizontal)
        {
            var target = Math.Clamp(
                scroller.HorizontalOffset + direction * WheelScrollPixels,
                0,
                scroller.ScrollableWidth);
            scroller.ChangeView(target, null, null, true);
        }
    }

    private static bool IsControlDown()
        => (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
            & Windows.UI.Core.CoreVirtualKeyStates.Down) == Windows.UI.Core.CoreVirtualKeyStates.Down;

    private static bool IsShiftDown()
        => (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
            & Windows.UI.Core.CoreVirtualKeyStates.Down) == Windows.UI.Core.CoreVirtualKeyStates.Down;

    private void Canvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (canvas is null || scroller is null || document is null) return;
        if (panningMiddleButton)
        {
            UpdateMiddlePan(e);
            return;
        }
        var point = e.GetCurrentPoint(canvas).Position;

        if (!pointerActive)
        {
            UpdateHoverCursor(point);
            return;
        }

        if (draggingPlayhead)
        {
            lastPointerViewportPoint = ToViewportPoint(point);
            SetPlayheadFromPointer(point.X);
            UpdateAutoScroll(lastPointerViewportPoint);
            return;
        }

        if (boxSelecting && selectionBox is not null)
        {
            lastPointerViewportPoint = ToViewportPoint(point);
            UpdateSelectionBox(point);
            UpdateAutoScroll(lastPointerViewportPoint);
            return;
        }

        if (dragIndex < 0 || dragIndex >= document.Notes.Count) return;
        if (!noteRects.TryGetValue(dragIndex, out var rect)) return;

        if (draggingNote)
        {
            var (secondsDelta, semitoneDelta) = CalculateDragDelta(point, dragOrigins.Values);
            foreach (var (index, origin) in dragOrigins)
            {
                if (!noteRects.TryGetValue(index, out var draggedRect)) continue;
                Canvas.SetLeft(draggedRect, TimeToX(origin.Start + secondsDelta));
                Canvas.SetTop(draggedRect, PitchToY(origin.Pitch + semitoneDelta) + 1);
            }
        }
        else if (resizingNote)
        {
            var newEnd = Math.Max(dragOriginalStart + 0.05, XToTime(point.X));
            rect.Width = Math.Max(4, (newEnd - dragOriginalStart) * pixelsPerSecond);
        }
    }

    private void UpdateSelectionBox(Windows.Foundation.Point contentPoint)
    {
        if (selectionBox is null) return;
        Canvas.SetLeft(selectionBox, Math.Min(dragStartPoint.X, contentPoint.X));
        Canvas.SetTop(selectionBox, Math.Min(dragStartPoint.Y, contentPoint.Y));
        selectionBox.Width = Math.Abs(contentPoint.X - dragStartPoint.X);
        selectionBox.Height = Math.Abs(contentPoint.Y - dragStartPoint.Y);
    }

    private bool PointerInKeyColumn(Windows.Foundation.Point contentPoint)
    {
        if (scroller is null) return false;
        var viewportX = contentPoint.X - scroller.HorizontalOffset;
        return viewportX >= 0 && viewportX < KeyLabelWidth;
    }

    /// <summary>
    /// Converts a canvas (content) point into viewport coordinates, which is
    /// what the auto-scroll edge test needs. GetCurrentPoint(scroller) is NOT
    /// that value: it is relative to the content, so a pointer near the
    /// visible right edge looked like it was far past it once the sheet had
    /// scrolled, and a tiny drag raced the playhead to the end.
    /// </summary>
    private Windows.Foundation.Point ToViewportPoint(Windows.Foundation.Point contentPoint)
        => scroller is null
            ? contentPoint
            : new Windows.Foundation.Point(
                contentPoint.X - scroller.HorizontalOffset,
                contentPoint.Y - scroller.VerticalOffset);

    /// <summary>
    /// Width of the actually visible sheet area. Falls back to the control
    /// size only when the viewport has not been measured yet.
    /// </summary>
    private double ViewportWidth()
        => scroller is { ViewportWidth: > 0 } s ? s.ViewportWidth : scroller?.ActualWidth ?? 0;

    /// <summary>
    /// Height of the actually visible sheet area, see <see cref="ViewportWidth"/>.
    /// </summary>
    private double ViewportHeight()
        => scroller is { ViewportHeight: > 0 } s ? s.ViewportHeight : scroller?.ActualHeight ?? 0;

    /// <summary>
    /// Left edge of the usable sheet area inside the viewport. The key-label
    /// column is sticky (UpdateStickyLabels pins it to HorizontalOffset), so
    /// it always covers the left 56px of the viewport, no matter how far the
    /// sheet has scrolled. Returning Math.Max(0, KeyLabelWidth - offset) made
    /// the left edge jump to 0 once scrolled, which is why the left side
    /// scrolled much faster than the right.
    /// </summary>
    private double SheetLeftInViewport() => KeyLabelWidth;

    /// <summary>
    /// Horizontal auto-scroll amount, measured inside the usable sheet area.
    /// The left edge starts after the key-label column and the right edge is
    /// the viewport edge, so the scroll speed is based on where the pointer is
    /// relative to the sheet rather than the whole window.
    /// </summary>
    private double HorizontalAutoScrollDelta(double pointerViewportX, double elapsedSeconds)
    {
        var left = SheetLeftInViewport();
        var right = ViewportWidth();
        var usable = right - left;
        if (usable <= AutoScrollEdge * 2) return 0;

        // Measure against the two edges of the usable sheet. The trigger
        // zones have identical widths and both sides feed the same speed
        // function, so mirrored pointer positions produce mirrored deltas.
        var leftTrigger = left + AutoScrollEdge;
        var rightTrigger = right - AutoScrollEdge;
        if (pointerViewportX < leftTrigger)
        {
            return -AutoScrollSpeed(leftTrigger - pointerViewportX) * elapsedSeconds;
        }
        if (pointerViewportX > rightTrigger)
        {
            return AutoScrollSpeed(pointerViewportX - rightTrigger) * elapsedSeconds;
        }
        return 0;
    }

    private void UpdateAutoScroll(Windows.Foundation.Point viewportPoint)
    {
        if ((!boxSelecting && !draggingPlayhead) || scroller is null)
        {
            StopAutoScroll();
            return;
        }

        // Use the real scrollable viewport, not the ScrollViewer's own size:
        // ActualWidth includes the scrollbars, so the edge test fired before
        // the pointer reached the visible edge of the sheet.
        var horizontal = HorizontalAutoScrollDelta(viewportPoint.X, 1);
        var vertical = AutoScrollDelta(viewportPoint.Y, ViewportHeight(), 1);
        if (horizontal == 0 && vertical == 0) StopAutoScroll();
        else StartAutoScroll();
    }

    private void AutoScrollFrame_Rendering(object? sender, object e)
    {
        if (!pointerActive || (!boxSelecting && !draggingPlayhead) || scroller is null)
        {
            StopAutoScroll();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var elapsed = lastAutoScrollFrameTimestamp == 0
            ? 1.0 / 60.0
            : (now - lastAutoScrollFrameTimestamp) / (double)Stopwatch.Frequency;
        lastAutoScrollFrameTimestamp = now;
        elapsed = Math.Clamp(elapsed, 0.001, AutoScrollMaxFrameSeconds);

        var horizontalDelta = HorizontalAutoScrollDelta(lastPointerViewportPoint.X, elapsed);
        var verticalDelta = AutoScrollDelta(lastPointerViewportPoint.Y, ViewportHeight(), elapsed);
        if (horizontalDelta == 0 && verticalDelta == 0)
        {
            StopAutoScroll();
            return;
        }

        var targetHorizontal = Math.Clamp(
            scroller.HorizontalOffset + horizontalDelta, 0, scroller.ScrollableWidth);
        var targetVertical = Math.Clamp(
            scroller.VerticalOffset + verticalDelta, 0, scroller.ScrollableHeight);
        if (Math.Abs(targetHorizontal - scroller.HorizontalOffset) < 0.1
            && Math.Abs(targetVertical - scroller.VerticalOffset) < 0.1)
        {
            StopAutoScroll();
            return;
        }
        scroller.ChangeView(targetHorizontal, targetVertical, null, true);
    }

    private void Scroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        UpdateStickyLabels();
        if (!pointerActive || scroller is null) return;
        if (draggingPlayhead)
        {
            // Re-anchor to the offset ScrollViewer actually applied. This keeps
            // the dragged red line exactly under the pointer instead of moving
            // the line first and letting the viewport catch up a frame later.
            SetPlayheadFromPointer(
                lastPointerViewportPoint.X + scroller.HorizontalOffset);
        }
        else if (boxSelecting)
        {
            UpdateSelectionBox(new Windows.Foundation.Point(
                lastPointerViewportPoint.X + scroller.HorizontalOffset,
                lastPointerViewportPoint.Y + scroller.VerticalOffset));
        }
    }

    private static double AutoScrollDelta(
        double position,
        double viewportSize,
        double elapsedSeconds)
    {
        if (viewportSize <= AutoScrollEdge * 2) return 0;
        if (position < AutoScrollEdge)
        {
            return -AutoScrollSpeed(AutoScrollEdge - position) * elapsedSeconds;
        }
        if (position > viewportSize - AutoScrollEdge)
        {
            return AutoScrollSpeed(position - (viewportSize - AutoScrollEdge))
                * elapsedSeconds;
        }
        return 0;
    }

    private static double AutoScrollSpeed(double depth)
        => Math.Min(AutoScrollMaxSpeed, AutoScrollMinSpeed + Math.Max(0, depth) * 39);

    private void StartAutoScroll()
    {
        if (autoScrollFrameAttached) return;
        autoScrollFrameAttached = true;
        lastAutoScrollFrameTimestamp = 0;
        CompositionTarget.Rendering += AutoScrollFrame_Rendering;
    }

    private void StopAutoScroll()
    {
        if (!autoScrollFrameAttached) return;
        autoScrollFrameAttached = false;
        lastAutoScrollFrameTimestamp = 0;
        CompositionTarget.Rendering -= AutoScrollFrame_Rendering;
    }

    private void Canvas_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (panningMiddleButton)
        {
            if (canvas is not null
                && e.Pointer.PointerId == panPointerId
                && e.GetCurrentPoint(canvas).Properties.PointerUpdateKind == PointerUpdateKind.MiddleButtonReleased)
            {
                EndMiddlePan(e, releaseCapture: true);
            }
            e.Handled = true;
            return;
        }
        FinishPointer(e, commit: true);
    }

    private void Canvas_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (panningMiddleButton)
        {
            if (e.Pointer.PointerId == panPointerId) EndMiddlePan(e, releaseCapture: false);
            e.Handled = true;
            return;
        }
        FinishPointer(e, commit: false);
    }

    private void BeginMiddlePan(PointerRoutedEventArgs e)
    {
        if (canvas is null || scroller is null || viewport is null) return;
        // Do not interrupt an active left-button note drag or box selection.
        if (panningMiddleButton || pointerActive) return;

        panningMiddleButton = true;
        panPointerId = e.Pointer.PointerId;
        StopAutoScroll();
        // Measure in the outer viewport so scrolling does not shift the reference point.
        lastPanViewportPoint = e.GetCurrentPoint(viewport).Position;
        canvas.SetCursor(Microsoft.UI.Input.InputSystemCursor.Create(
            Microsoft.UI.Input.InputSystemCursorShape.SizeAll));
        canvas.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void UpdateMiddlePan(PointerRoutedEventArgs e)
    {
        if (canvas is null || scroller is null || viewport is null) return;
        if (e.Pointer.PointerId != panPointerId) return;

        var current = e.GetCurrentPoint(viewport).Position;
        var deltaX = current.X - lastPanViewportPoint.X;
        var deltaY = current.Y - lastPanViewportPoint.Y;
        var targetX = Math.Clamp(scroller.HorizontalOffset - deltaX, 0, scroller.ScrollableWidth);
        var targetY = Math.Clamp(scroller.VerticalOffset - deltaY, 0, scroller.ScrollableHeight);
        scroller.ChangeView(targetX, targetY, null, true);
        lastPanViewportPoint = current;
        e.Handled = true;
    }

    private void EndMiddlePan(PointerRoutedEventArgs e, bool releaseCapture)
    {
        if (!panningMiddleButton) return;
        panningMiddleButton = false;
        if (canvas is null) return;
        if (releaseCapture) canvas.ReleasePointerCapture(e.Pointer);
        UpdateHoverCursor(e.GetCurrentPoint(canvas).Position);
        e.Handled = true;
    }

    private void FinishPointer(PointerRoutedEventArgs e, bool commit)
    {
        if (canvas is null || document is null) return;
        if (!pointerActive) return;
        pointerActive = false;
        StopAutoScroll();
        if (commit) canvas.ReleasePointerCapture(e.Pointer);

        if (draggingPlayhead)
        {
            draggingPlayhead = false;
            PlayheadScrubCompleted?.Invoke(playbackPosition, commit);
            return;
        }

        if (boxSelecting)
        {
            boxSelecting = false;
            draggingNote = false;
            resizingNote = false;
            dragOrigins.Clear();
            if (selectionBox is not null)
            {
                selectionBox.Visibility = Visibility.Collapsed;
                if (commit)
                {
                    var left = Canvas.GetLeft(selectionBox);
                    var top = Canvas.GetTop(selectionBox);
                    var right = left + selectionBox.Width;
                    var bottom = top + selectionBox.Height;
                    foreach (var (index, rect) in noteRects)
                    {
                        var noteLeft = Canvas.GetLeft(rect);
                        var noteTop = Canvas.GetTop(rect);
                        if (noteLeft < right && noteLeft + rect.Width > left
                            && noteTop < bottom && noteTop + rect.Height > top)
                        {
                            selection.Add(index);
                        }
                    }
                }
                RefreshNoteStyles();
                SelectionChanged?.Invoke();
            }
            return;
        }

        if (dragIndex < 0)
        {
            dragOrigins.Clear();
            return;
        }
        var index2 = dragIndex;
        var origins = new Dictionary<int, ParsedMidiNote>(dragOrigins);
        var wasDragging = draggingNote;
        var wasResizing = resizingNote;
        dragIndex = -1;
        draggingNote = false;
        resizingNote = false;
        dragOrigins.Clear();
        if (index2 >= document.Notes.Count)
        {
            Rebuild();
            return;
        }

        var point = e.GetCurrentPoint(canvas).Position;
        if (wasDragging && commit)
        {
            var deltaX = point.X - dragStartPoint.X;
            var deltaY = point.Y - dragStartPoint.Y;
            if (Math.Abs(deltaX) > 2 || Math.Abs(deltaY) > 2)
            {
                var (secondsDelta, semitoneDelta) = CalculateDragDelta(point, origins.Values);
                if (document.MoveNotes(origins.Keys, secondsDelta, semitoneDelta) > 0)
                {
                    SetSelection(document.LastMovedIndexes);
                    return;
                }
            }
        }
        else if (wasResizing && commit)
        {
            var newEnd = XToTime(point.X);
            if (Math.Abs(newEnd - dragOriginalEnd) * pixelsPerSecond > 2)
            {
                if (document.ResizeNote(index2, newEnd))
                {
                    SetSelection(new[] { index2 });
                    return;
                }
            }
        }
        Rebuild();
    }

    private (double Seconds, int Semitones) CalculateDragDelta(
        Windows.Foundation.Point point,
        IEnumerable<ParsedMidiNote> origins)
    {
        var notes = origins.ToList();
        if (notes.Count == 0) return (0, 0);

        var rawSeconds = Math.Abs(point.X - dragStartPoint.X) <= 2
            ? 0
            : (point.X - dragStartPoint.X) / pixelsPerSecond;
        var rawSemitones = Math.Abs(point.Y - dragStartPoint.Y) <= 2
            ? 0
            : (int)Math.Round(-(point.Y - dragStartPoint.Y) / RowHeight);
        var minimumStart = notes.Min(note => note.Start);
        var minimumPitch = notes.Min(note => note.Pitch);
        var maximumPitch = notes.Max(note => note.Pitch);
        return (
            Math.Max(rawSeconds, -minimumStart),
            (int)Math.Clamp(
                rawSemitones,
                ViewLowPitch - minimumPitch,
                ViewHighPitch - maximumPitch));
    }

    private void UpdateHoverCursor(Windows.Foundation.Point point)
    {
        if (canvas is null || document is null) return;
        if (PointerInKeyColumn(point))
        {
            canvas.SetCursor(null);
            return;
        }
        if (HitTestPlayhead(point))
        {
            canvas.SetCursor(Microsoft.UI.Input.InputSystemCursor.Create(
                Microsoft.UI.Input.InputSystemCursorShape.SizeWestEast));
            return;
        }
        var hitIndex = HitTestNote(point);
        if (hitIndex < 0 || hitIndex >= document.Notes.Count)
        {
            canvas.SetCursor(InsertMode
                ? Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Cross)
                : null);
            return;
        }
        var note = document.Notes[hitIndex];
        var noteRight = TimeToX(note.End);
        var noteWidth = noteRight - TimeToX(note.Start);
        var grip = Math.Min(ResizeGripWidth, Math.Max(4, noteWidth * 0.4));
        canvas.SetCursor(point.X >= noteRight - grip
            ? Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.SizeWestEast)
            : Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.SizeAll));
    }

    private int HitTestNote(Windows.Foundation.Point point)
    {
        foreach (var (index, rect) in noteRects)
        {
            var left = Canvas.GetLeft(rect);
            var top = Canvas.GetTop(rect);
            if (point.X >= left && point.X <= left + rect.Width
                && point.Y >= top && point.Y <= top + rect.Height)
            {
                return index;
            }
        }
        return -1;
    }

    private static string PitchName(int pitch)
    {
        string[] names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        return names[pitch % 12] + (pitch / 12 - 1);
    }
}
