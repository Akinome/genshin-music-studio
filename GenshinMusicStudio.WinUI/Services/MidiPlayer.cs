using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GenshinMusicStudio_WinUI.Services;

public sealed class MidiPlayer : IDisposable
{
    private const int HarpProgram = 46;
    private const double WindowsSynthVelocityMultiplier = 2.0;
    private const int WindowsSynthMinimumVelocity = 72;

    [DllImport("winmm.dll")]
    private static extern int midiOutOpen(out IntPtr handle, int device, IntPtr callback, IntPtr instance, int flags);

    [DllImport("winmm.dll")]
    private static extern int midiOutClose(IntPtr handle);

    [DllImport("winmm.dll")]
    private static extern int midiOutShortMsg(IntPtr handle, int message);

    [DllImport("winmm.dll")]
    private static extern int midiOutSetVolume(IntPtr handle, uint volume);

    public sealed record MidiNote(double Start, double End, int Pitch, int Velocity);

    private readonly object gate = new();
    private readonly object runGate = new();
    private Thread? thread;
    /// <summary>
    /// One token per playback run. Seeking or pausing cancels the current
    /// run and starts a new one with a fresh token, so a finishing thread can
    /// never stop the run that replaced it (the old shared stop flag caused
    /// "finished but still shows pause/stop" after dragging the progress bar).
    /// </summary>
    private volatile CancellationTokenSource? runCts;
    /// <summary>
    /// Incremented for every new run. Only the run that still owns the latest
    /// generation is allowed to report progress or the stop notification.
    /// </summary>
    private int runGeneration;
    private IntPtr handle;
    private bool opened;
    private CancellationTokenSource? handleOwner;
    private IReadOnlyList<string> playlist = Array.Empty<string>();
    private double volume = 0.9;
    private double velocityBoost = 1.5;
    private List<(double Start, double Duration)> fileRanges = new();
    private Stopwatch? playbackClock;
    private double pausedPosition;
    private double playbackStart;
    private double currentDuration;
    private long instrumentSequence;
    private int playbackIndex;

    public event Action<bool>? PlayingChanged;
    public event Action<string, double, double>? ProgressChanged;
    public event Action<string>? PlaybackError;

    public bool IsPlaying
    {
        get
        {
            // The run token is cleared in PlayLoop's finally block before the
            // stop notification is raised, so this turns false as soon as the
            // sheet finishes. Using thread.IsAlive here made the UI depend on
            // a Thread object that the finishing thread had already replaced.
            var run = runCts;
            return run is { IsCancellationRequested: false };
        }
    }
    public bool IsPaused { get; private set; }
    public string? PlayingFolder { get; private set; }
    public string? CurrentFile { get; private set; }
    public double CurrentFileStart { get; private set; }
    public double CurrentDuration => currentDuration;

    /// <summary>
    /// True once a selection has been applied, including the Windows synth.
    /// A null <see cref="Instrument"/> alone cannot distinguish "picked the
    /// Windows synth" from "nothing selected yet".
    /// </summary>
    public bool HasSelection { get; private set; }

    public InstrumentPlayer? Instrument { get; set; }

    /// <summary>Receives lyre keystrokes so a sheet can be played inside the game.</summary>
    public GameKeySender? GameOutput { get; set; }

    /// <summary>When true, note-ons are also sent to the game window.</summary>
    public bool PlayInGame { get; set; }

    /// <summary>
    /// When true, notes outside the current instrument's range are folded
    /// onto the nearest key instead of being dropped. This applies to local
    /// audio, the Windows synth and the keys sent to the game.
    /// </summary>
    public bool AutoFold { get; set; }

    /// <summary>
    /// Applies an instrument selection only when it is still the newest one.
    /// A null instrument means the Windows MIDI synth; it still counts as a
    /// selection so an older background load cannot override it.
    /// </summary>
    public void SetInstrument(InstrumentPlayer? instrument, long sequence)
    {
        var closeWindowsSynth = false;
        lock (gate)
        {
            if (sequence < instrumentSequence) return;
            instrumentSequence = sequence;
            Instrument = instrument;
            HasSelection = true;
            closeWindowsSynth = instrument is not null;
        }
        // Keep the Windows synth handle alive across pause/seek/resume so a
        // progress-bar seek never races a queued close. Only release it when
        // switching to an instrument that uses its own audio output.
        if (closeWindowsSynth) QueueSynthesizerClose();
    }

    public double CurrentPosition
    {
        get
        {
            var position = playbackClock is null
                ? (IsPaused ? pausedPosition : playbackStart)
                : playbackStart + playbackClock.Elapsed.TotalSeconds;
            return MidiPlaybackTimeline.ClampToDuration(position, currentDuration);
        }
    }

    public double Volume
    {
        get => volume;
        set
        {
            volume = Math.Clamp(value, 0.0, 1.0);
            ApplyVolume();
        }
    }

    public double VelocityBoost
    {
        get => velocityBoost;
        set => velocityBoost = Math.Clamp(value, 0.5, 4.0);
    }

    private void ApplyVolume()
    {
        var level = (uint)Math.Round(volume * 0xFFFF);
        var both = level | (level << 16);
        lock (gate)
        {
            if (opened)
            {
                midiOutSetVolume(handle, both);
            }
            if (manualOpened)
            {
                midiOutSetVolume(manualHandle, both);
            }
        }
    }

    public static (List<MidiNote> Notes, double Duration) ParseNotes(string path)
    {
        // Keep the existing nested model for the visualizers while the actual
        // parsing and pairing logic lives in the testable core library.
        var (parsedNotes, duration) = MidiFileParser.ParseNotes(path);
        var notes = parsedNotes
            .Select(note => new MidiNote(note.Start, note.End, note.Pitch, note.Velocity))
            .ToList();
        return (notes, duration);
    }

    /// <summary>
    /// 计算当前谱面在 21 键风物之诗琴上的可播率。
    /// 这里只把 UI 的 <see cref="MidiNote"/> 映射成核心库需要的音高序列。
    /// </summary>
    /// <param name="notes">解析后的谱面音符。</param>
    /// <returns>可播数量、不可播数量和可播率。</returns>
    public static MidiPlayability CalculatePlayability(IReadOnlyList<MidiNote> notes)
    {
        ArgumentNullException.ThrowIfNull(notes);
        // Strict range: a note outside C3-B5 is not counted as playable,
        // matching what the game and the local player actually sound.
        return MidiPlayabilityCalculator.AnalyzeDirect(notes.Select(note => note.Pitch));
    }

    public void Play(IReadOnlyList<string> files, string? folder = null, double startAt = 0)
    {
        if (files.Count == 0) return;
        Stop();
        PlayingFolder = folder;
        CurrentFile = files.Count > 0 ? files[0] : null;
        CurrentFileStart = 0;
        playlist = files;
        playbackStart = Math.Max(0, startAt);
        playbackIndex = 0;
        currentDuration = 0;
        StartRunThread();
        PlayingChanged?.Invoke(true);
    }

    public void Pause()
    {
        if (!IsPlaying) return;
        var folder = PlayingFolder;
        pausedPosition = CurrentPosition;
        LogPlayback($"PAUSE at {pausedPosition:F3}s");
        IsPaused = true;
        StopRunThread();
        PlayingFolder = folder;
        Instrument?.Suspend();
        // Never leave game keys pressed while paused.
        GameOutput?.ReleaseAll();
        // Silence the Windows synth too, otherwise its held notes keep ringing
        // and stack up once playback resumes.
        SilenceSynthesizer();
        PlayingChanged?.Invoke(false);
    }

    public void Resume()
    {
        if (!IsPaused) return;
        IsPaused = false;
        playbackStart = pausedPosition;
        LogPlayback($"RESUME from {playbackStart:F3}s");
        Instrument?.ResumeOutput();
        StartRunThread();
        PlayingChanged?.Invoke(true);
    }

    /// <summary>
    /// Jumps to an absolute position in the current timeline. Active playback
    /// restarts its schedule from the new position; paused playback moves the
    /// paused position and stays paused.
    /// </summary>
    public void Seek(double position)
    {
        if (!IsPlaying && !IsPaused) return;

        var duration = currentDuration;
        var target = Math.Max(0, position);
        if (duration > 0) target = Math.Min(target, duration);

        if (IsPaused)
        {
            pausedPosition = target;
            playbackStart = target;
            playbackIndex = 0;
            LogPlayback($"SEEK paused to {target:F3}s");
            ReportProgress(target, duration, null);
            return;
        }

        var folder = PlayingFolder;
        // Cancelling the old run also bumps the generation, so its delayed
        // stop notification is ignored and can no longer desync the UI.
        StopRunThread();
        // Silence any note still held on the old synth handle before the new
        // run resumes; the handle itself stays open so seeking never races
        // midiOutOpen against a background midiOutClose.
        SilenceSynthesizer();
        Instrument?.Suspend();
        GameOutput?.ReleaseAll();
        pausedPosition = target;
        playbackStart = target;
        playbackIndex = 0;
        IsPaused = false;
        PlayingFolder = folder;
        LogPlayback($"SEEK to {target:F3}s");
        StartRunThread();
        PlayingChanged?.Invoke(true);
    }

    public void Stop()
    {
        // Cancel and join first so a finishing thread cannot publish progress
        // for a track whose duration is about to be cleared.
        StopRunThread();
        SilenceSynthesizer();
        IsPaused = false;
        pausedPosition = 0;
        playbackStart = 0;
        currentDuration = 0;
        playbackIndex = 0;
        CurrentFileStart = 0;
        PlayingFolder = null;
        CurrentFile = null;
        CurrentFileStart = 0;
        GameOutput?.ReleaseAll();
        PlayingChanged?.Invoke(false);
    }

    public void Dispose()
    {
        Stop();
        CloseSynthesizer();
    }

    private IntPtr manualHandle;
    private bool manualOpened;

    private void CloseSynthesizer()
    {
        var (playbackHandle, manualSynthHandle) = DetachSynthesizerHandles();
        CloseDetachedSynthesizer(playbackHandle, manualSynthHandle);
    }

    /// <summary>
    /// Detaches the current synth handles before closing them on a background
    /// thread. Detaching is synchronous, so a resumed playback thread can open
    /// or reuse a fresh handle without the queued close racing it. midiOutClose
    /// can block for seconds in the driver, so it must never run on the UI or
    /// playback thread.
    /// </summary>
    private void QueueSynthesizerClose()
    {
        var (playbackHandle, manualSynthHandle) = DetachSynthesizerHandles();
        if (playbackHandle == IntPtr.Zero && manualSynthHandle == IntPtr.Zero) return;
        ThreadPool.QueueUserWorkItem(_ =>
            CloseDetachedSynthesizer(playbackHandle, manualSynthHandle));
    }

    private (IntPtr Playback, IntPtr Manual) DetachSynthesizerHandles()
    {
        lock (gate)
        {
            var playbackHandle = handle;
            var manualSynthHandle = manualOpened ? manualHandle : IntPtr.Zero;
            handle = IntPtr.Zero;
            handleOwner = null;
            opened = false;
            manualHandle = IntPtr.Zero;
            manualOpened = false;
            return (playbackHandle, manualSynthHandle);
        }
    }

    private static void CloseDetachedSynthesizer(
        IntPtr playbackHandle,
        IntPtr manualSynthHandle)
    {
        if (playbackHandle != IntPtr.Zero)
        {
            for (var note = 0; note < 128; note++)
            {
                midiOutShortMsg(playbackHandle, 0x80 | (note << 8));
            }
            midiOutClose(playbackHandle);
        }
        if (manualSynthHandle != IntPtr.Zero)
        {
            for (var note = 0; note < 128; note++)
            {
                midiOutShortMsg(manualSynthHandle, 0x80 | (note << 8));
            }
            midiOutClose(manualSynthHandle);
        }
    }

    /// <summary>
    /// Silences every note without closing the Windows synth handle. Pause and
    /// seek both call this before the next playback run reuses the handle.
    /// </summary>
    private void SilenceSynthesizer()
    {
        lock (gate)
        {
            // Detach the old run before sending the reset messages so a
            // cancelled thread can no longer emit note-ons onto this handle.
            handleOwner = null;
            if (!opened || handle == IntPtr.Zero) return;
            for (var note = 0; note < 128; note++)
            {
                midiOutShortMsg(handle, 0x80 | (note << 8));
            }
            for (var channel = 0; channel < 16; channel++)
            {
                midiOutShortMsg(handle, (0xB0 | channel) | (120 << 8));
                midiOutShortMsg(handle, (0xB0 | channel) | (123 << 8));
            }
        }
    }

    private IntPtr EnsurePlaybackSynthesizer(CancellationTokenSource owner)
    {
        lock (gate)
        {
            if (owner.IsCancellationRequested) return IntPtr.Zero;
            if (!opened || handle == IntPtr.Zero)
            {
                if (midiOutOpen(out var openedHandle, 0, IntPtr.Zero, IntPtr.Zero, 0) != 0)
                {
                    handle = IntPtr.Zero;
                    handleOwner = null;
                    opened = false;
                    return IntPtr.Zero;
                }
                handle = openedHandle;
                opened = true;
            }
            handleOwner = owner;
            return handle;
        }
    }

    private void ReleasePlaybackSynthesizerOwner(CancellationTokenSource owner)
    {
        lock (gate)
        {
            if (ReferenceEquals(handleOwner, owner))
            {
                handleOwner = null;
            }
        }
    }

    /// <summary>
    /// Sends a message only while the handle is open and still owned by the
    /// current playback run. Pause/seek clears ownership under the same lock
    /// before sending reset messages, so an old thread can never race them.
    /// </summary>
    private bool TrySendSynthesizerMessage(
        IntPtr expectedHandle,
        CancellationTokenSource owner,
        int message)
    {
        if (expectedHandle == IntPtr.Zero) return false;
        lock (gate)
        {
            if (!opened
                || handle != expectedHandle
                || !ReferenceEquals(handleOwner, owner))
            {
                return false;
            }
            return midiOutShortMsg(expectedHandle, message) == 0;
        }
    }

    public void ManualNoteOn(int pitch, int velocity = 96)
    {
        pitch = FoldPitchForPlayback(pitch);
        if (Instrument is not null)
        {
            Instrument.PlayKey(pitch, Math.Clamp(velocity / 127.0 * velocityBoost, 0.05, 1.0));
            return;
        }
        lock (gate)
        {
            if (!manualOpened)
            {
                if (midiOutOpen(out var openedManualHandle, 0, IntPtr.Zero, IntPtr.Zero, 0) != 0)
                {
                    manualHandle = IntPtr.Zero;
                    manualOpened = false;
                    PlaybackError?.Invoke("无法打开 Windows MIDI 合成器，系统可能未启用 Microsoft GS Wavetable Synth。");
                    return;
                }
                manualHandle = openedManualHandle;
                manualOpened = true;
                midiOutShortMsg(manualHandle, 0xC0 | HarpProgram);
                ConfigureWindowsSynthVolume(manualHandle);
                ApplyVolume();
            }
            var noteOn = 0x90 | (pitch << 8) | (velocity << 16);
            midiOutShortMsg(manualHandle, ScaleWindowsSynthVelocity(noteOn));
        }
    }

    public void ManualNoteOff(int pitch)
    {
        pitch = FoldPitchForPlayback(pitch);
        if (Instrument is not null)
        {
            Instrument.NoteOff(pitch);
            return;
        }
        lock (gate)
        {
            if (manualOpened)
            {
                midiOutShortMsg(manualHandle, 0x80 | (pitch << 8));
            }
        }
    }

    /// <summary>
    /// Starts a new playback thread with its own cancellation token.
    /// <see cref="runCts"/> is replaced first, so a still-finishing older run
    /// is no longer considered active and cannot report progress or stop.
    /// </summary>
    private void StartRunThread()
    {
        var cts = new CancellationTokenSource();
        var worker = new Thread(() => PlayLoop(cts)) { IsBackground = true };
        lock (runGate)
        {
            runCts = cts;
            thread = worker;
        }
        worker.Start();
    }

    /// <summary>
    /// Cancels and joins the current run without emitting a stop notification.
    /// The caller (pause, seek, stop) publishes the resulting state itself.
    /// </summary>
    private void StopRunThread()
    {
        CancellationTokenSource? cts;
        Thread? current;
        lock (runGate)
        {
            cts = runCts;
            current = thread;
            // Detach first: the finishing thread checks this reference before it
            // notifies, so it can no longer desync the UI after a seek.
            runCts = null;
            thread = null;
            // Stop using the old run's clock immediately. Otherwise
            // CurrentPosition adds the old elapsed time to a new seek target
            // while the next run is still opening its audio device.
            playbackClock?.Stop();
            playbackClock = null;
        }
        cts?.Cancel();
        if (cts is not null) ReleasePlaybackSynthesizerOwner(cts);
        // Do NOT join synchronously on the UI thread: PlayLoop's finally may
        // be blocked in midiOutClose, and joining would freeze the UI. The
        // thread is a background thread; it will exit on its own after the
        // cancellation token fires.
        if (current is { IsAlive: true })
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                current.Join(2000);
            });
        }
    }

    private void PlayLoop(CancellationTokenSource cts)
    {
        var token = cts.Token;
        var startFrom = playbackStart;
        var activeInstrument = Instrument;
        var activeLayout = activeInstrument?.Layout;
        var activeSynthHandle = IntPtr.Zero;
        // In-game playback replaces the local sound so the two never overlap.
        var playLocalAudio = !PlayInGame;
        try
        {
            if (!playLocalAudio)
            {
                // Keys go to the game, so make sure no local voice is left sounding.
                activeInstrument?.Suspend();
            }
            else if (activeInstrument is null)
            {
                activeSynthHandle = EnsurePlaybackSynthesizer(cts);
                if (activeSynthHandle == IntPtr.Zero)
                {
                    throw new InvalidOperationException("无法打开 Windows MIDI 合成器。");
                }
                TrySendSynthesizerMessage(
                    activeSynthHandle,
                    cts,
                    0xC0 | HarpProgram);
                ConfigurePlaybackSynthVolume(activeSynthHandle, cts);
                ApplyVolume();
            }
            else
            {
                // Make sure the device is running again if a pause halted it.
                activeInstrument.ResumeOutput();
            }

            fileRanges = new List<(double Start, double Duration)>();
            var events = BuildPlaylistEvents(playlist, fileRanges);
            if (AutoFold && events.Count > 0)
            {
                // Fold every pitch before the event stream reaches local audio,
                // the Windows synth, or the game key sender. Normalize then
                // sees the folded pitches, so retrigger spacing is correct.
                events = PlaybackFold.ApplyAll(events, activeLayout);
            }
            if (PlayInGame)
            {
                // 原神会忽略同一按键仍处于按下状态时的第二次按下。
                // 在本地或游戏输出消费事件流之前，先补好重触发松开。
                events = GameKeyTimeline.Normalize(events, activeLayout);
            }
            var total = events.Count > 0 ? events[^1].Time : 0;
            currentDuration = total;

            // Start the clock only once the synth and playlist are ready, so
            // device setup time is never counted as playback time.
            var clock = Stopwatch.StartNew();
            lock (runGate)
            {
                if (!ReferenceEquals(runCts, cts)) return;
                playbackClock = clock;
            }
            // Resume from the exact next event so nothing already played is
            // replayed (which used to fire a burst of notes after a pause).
            var index = playbackIndex;
            if (startFrom > 0 && index == 0)
            {
                foreach (var note in MidiPlaybackTimeline.ActiveNotesAt(events, startFrom))
                {
                    EmitNoteOn(note.Pitch, note.Velocity, startFrom);
                }
            }

            void EmitNoteOn(int pitch, int velocity, double eventTime)
            {
                if (PlayInGame && GameOutput is not null && GameKeyFor(pitch, activeLayout) is { } downKey)
                {
                    LogPlayback($"KEY DOWN {downKey} @ {eventTime:F3}s");
                    GameOutput.KeyDown(downKey);
                }
                if (playLocalAudio && activeInstrument is not null)
                {
                    activeInstrument.PlayKey(pitch, Math.Clamp(velocityBoost, 0.1, 1.0));
                }
                else if (playLocalAudio)
                {
                    if (!Key21Layout.IsPlayablePitch(pitch)) return;
                    var noteOn = 0x90 | (pitch << 8) | (velocity << 16);
                    TrySendSynthesizerMessage(
                        activeSynthHandle,
                        cts,
                        ScaleWindowsSynthVelocity(noteOn));
                }
            }
            var lastReport = -1.0;
            while (index < events.Count)
            {
                if (token.IsCancellationRequested) return;
                var position = startFrom + clock.Elapsed.TotalSeconds;
                while (index < events.Count
                    && MidiPlaybackTimeline.IsEventDue(
                        events[index].Time,
                        startFrom,
                        clock.Elapsed.TotalSeconds))
                {
                    var evt = events[index++];
                    playbackIndex = index;
                    // Only skip a real backlog (a jump into the middle of a file);
                    // events left over from a pause are emitted right away.
                    if (startFrom > 0 && evt.Time < startFrom - 0.05) continue;
                    if (evt.IsOn)
                    {
                        EmitNoteOn(evt.Pitch, evt.Velocity, evt.Time);
                    }
                    else
                    {
                        // Release exactly when the note ends so a following note on
                        // the same key can retrigger instead of being swallowed.
                        if (PlayInGame && GameOutput is not null && GameKeyFor(evt.Pitch, activeLayout) is { } upKey)
                        {
                            LogPlayback($"KEY UP {upKey} @ {evt.Time:F3}s");
                            GameOutput.KeyUp(upKey);
                        }
                        if (playLocalAudio && activeInstrument is not null)
                        {
                            activeInstrument.NoteOff(evt.Pitch);
                        }
                        else if (playLocalAudio)
                        {
                            if (!Key21Layout.IsPlayablePitch(evt.Pitch)) continue;
                            TrySendSynthesizerMessage(
                                activeSynthHandle,
                                cts,
                                0x80 | (evt.Pitch << 8));
                        }
                    }
                }

                if (position - lastReport >= 0.2)
                {
                    lastReport = position;
                    ReportProgress(position, total, cts);
                }

                if (index >= events.Count) break;
                var nextDue = events[index].Time - startFrom;
                var remaining = nextDue - clock.Elapsed.TotalSeconds;
                // Sleep in small slices so progress keeps moving through long rests.
                Thread.Sleep(remaining > 0.05 ? 10 : 1);
            }
            ReportProgress(total, total, cts);

            var tail = (total - startFrom) + 0.8 - clock.Elapsed.TotalSeconds;
            while (tail > 0 && !token.IsCancellationRequested)
            {
                ReportProgress(total, total, cts);
                Thread.Sleep(200);
                tail = total + 0.8 - clock.Elapsed.TotalSeconds;
            }
        }
        catch (Exception ex)
        {
            // Only the run that still owns playback may report its error.
            if (ReferenceEquals(runCts, cts)) PlaybackError?.Invoke(ex.Message);
        }
        finally
        {
            // The Windows synth handle stays open for fast, race-free
            // pause/seek/resume. Only release this run's ownership; switching
            // instruments or disposing closes the handle itself.
            if (activeSynthHandle != IntPtr.Zero)
            {
                ReleasePlaybackSynthesizerOwner(cts);
            }
            // A seek/pause/stop already detached this run. Clear the run
            // identity atomically under runGate so an old finishing thread can
            // never erase a newer run started by a progress-bar seek.
            var isActiveRun = false;
            lock (runGate)
            {
                if (ReferenceEquals(runCts, cts))
                {
                    playbackClock?.Stop();
                    playbackClock = null;
                    runCts = null;
                    thread = null;
                    PlayingFolder = null;
                    isActiveRun = true;
                }
            }
            if (isActiveRun)
            {
                PlayingChanged?.Invoke(false);
            }
        }
    }

    /// <summary>
    /// Re-schedules the running playback from the current position so a newly
    /// toggled auto-fold option takes effect immediately. Uses the native
    /// pause/resume path, which keeps the timeline and waterfall in sync.
    /// </summary>
    public void RestartForAutoFoldChange()
    {
        if (IsPlaying)
        {
            Pause();
            if (IsPaused) Resume();
        }
        else if (IsPaused)
        {
            // The next Resume builds a fresh schedule from pausedPosition.
            playbackIndex = 0;
        }
    }

    /// <summary>
    /// Raises the Windows synthesizer's channel volume and expression to the
    /// maximum. The General MIDI synthesizer does not always inherit a loud
    /// default volume from the output device.
    /// </summary>
    private static void ConfigureWindowsSynthVolume(IntPtr synthHandle)
    {
        // Controller 7 is channel volume; controller 11 is expression.
        midiOutShortMsg(synthHandle, 0xB0 | (7 << 8) | (127 << 16));
        midiOutShortMsg(synthHandle, 0xB0 | (11 << 8) | (127 << 16));
    }

    private void ConfigurePlaybackSynthVolume(
        IntPtr synthHandle,
        CancellationTokenSource owner)
    {
        // Playback sends are validated against the active handle under gate,
        // so a queued pause/seek close cannot race these messages.
        TrySendSynthesizerMessage(
            synthHandle,
            owner,
            0xB0 | (7 << 8) | (127 << 16));
        TrySendSynthesizerMessage(
            synthHandle,
            owner,
            0xB0 | (11 << 8) | (127 << 16));
    }

    /// <summary>
    /// Applies the user's velocity control plus a fixed Windows-synth gain.
    /// Quiet MIDI notes are lifted so the built-in harp remains audible.
    /// </summary>
    private int ScaleWindowsSynthVelocity(int noteOn)
        => MidiMessage.ScaleVelocityWithFloor(
            noteOn,
            velocityBoost * WindowsSynthVelocityMultiplier,
            WindowsSynthMinimumVelocity);

    /// <summary>Lyre key for a pitch, or null when the pitch has no key.</summary>
    private static char? GameKeyFor(int pitch, InstrumentLayout? layout)
    {
        var key = layout is null
            ? Key21Layout.IsPlayablePitch(pitch)
                ? Key21Layout.PhysicalKeyForPitch(pitch)
                : string.Empty
            : layout.GameKeyForPitch(pitch);
        return string.IsNullOrEmpty(key) ? null : key[0];
    }

    /// <summary>
    /// Folds a pitch to the current instrument's range when automatic folding
    /// is on; otherwise returns it unchanged. A null instrument (Windows synth)
    /// folds into the 21-key C3-B5 range.
    /// </summary>
    private int FoldPitchForPlayback(int pitch)
    {
        if (!AutoFold) return pitch;
        return PlaybackFold.Apply(pitch, Instrument?.Layout);
    }

    /// <summary>Diagnostic trail for pause/resume investigations.</summary>
    private static void LogPlayback(string text)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GenshinMusicStudio");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:HH:mm:ss.fff}] PLAY {text}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    /// <summary>
    /// Publishes progress only while <paramref name="run"/> still owns
    /// playback. A stale thread finishing after a seek must not move the
    /// timeline or the file label of the new run.
    /// </summary>
    private void ReportProgress(double position, double duration, CancellationTokenSource? run)
    {
        if (run is not null && !ReferenceEquals(runCts, run)) return;
        var name = string.Empty;
        var fileStart = 0.0;
        for (var i = fileRanges.Count - 1; i >= 0; i--)
        {
            if (position >= fileRanges[i].Start)
            {
                name = i < playlist.Count ? playlist[i] : string.Empty;
                fileStart = fileRanges[i].Start;
                break;
            }
        }
        CurrentFile = name.Length > 0 ? name : null;
        CurrentFileStart = fileStart;
        ProgressChanged?.Invoke(name, position, duration);
    }

    private static List<MidiPlaybackEvent> BuildPlaylistEvents(
        IReadOnlyList<string> files,
        List<(double Start, double Duration)> ranges)
    {
        var parsedFiles = files
            .Select(file =>
            {
                var (events, duration) = MidiFileParser.ParseFile(file);
                return new MidiFileData(events, duration);
            })
            .ToList();
        return MidiPlaylistBuilder.Build(parsedFiles, ranges);
    }
}
