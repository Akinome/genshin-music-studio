namespace GenshinMusicStudio.Core;

/// <summary>
/// Editable in-memory MIDI document with undo/redo. Notes are stored in
/// seconds so the editor works directly with the parser/writer pair used
/// for Genshin-playable sheets.
/// </summary>
public sealed class MidiEditorDocument
{
    private const double MinimumNoteLength = 0.05;

    private readonly List<ParsedMidiNote> notes = new();
    private readonly Stack<(List<ParsedMidiNote> Notes, double Duration)> undoStack = new();
    private readonly Stack<(List<ParsedMidiNote> Notes, double Duration)> redoStack = new();
    private readonly List<int> lastMovedIndexes = new();

    public MidiEditorDocument(IEnumerable<ParsedMidiNote> notes, double duration)
    {
        ArgumentNullException.ThrowIfNull(notes);
        this.notes.AddRange(notes.OrderBy(note => note.Start));
        Duration = Math.Max(0, duration);
    }

    /// <summary>Current notes ordered by start time.</summary>
    public IReadOnlyList<ParsedMidiNote> Notes => notes;

    /// <summary>Total timeline duration in seconds.</summary>
    public double Duration { get; private set; }

    /// <summary>
    /// Sets the total file duration. Values shorter than the last note end
    /// are raised to it, because notes cannot outlive the file timeline.
    /// </summary>
    /// <returns>True when the duration changed.</returns>
    public bool SetDuration(double seconds)
    {
        var lastEnd = notes.Count > 0 ? notes.Max(note => note.End) : 0;
        var target = Math.Max(Math.Max(0, seconds), lastEnd);
        if (Math.Abs(target - Duration) < 1e-9) return false;
        PushUndo();
        Duration = target;
        NotifyChanged();
        return true;
    }

    public bool CanUndo => undoStack.Count > 0;
    public bool CanRedo => redoStack.Count > 0;

    /// <summary>Raises after every mutation, undo, or redo.</summary>
    public event Action? Changed;

    /// <summary>Deletes notes by index. Out-of-range indexes are ignored.</summary>
    /// <returns>Number of notes actually removed.</returns>
    public int Delete(IEnumerable<int> indexes)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        var targets = indexes.Where(index => index >= 0 && index < notes.Count)
            .Distinct()
            .OrderByDescending(index => index)
            .ToList();
        if (targets.Count == 0) return 0;

        PushUndo();
        foreach (var index in targets)
        {
            notes.RemoveAt(index);
        }
        NotifyChanged();
        return targets.Count;
    }

    /// <summary>Transposes the selected notes (or all notes) by semitones.</summary>
    /// <returns>Number of notes changed.</returns>
    public int Transpose(IEnumerable<int>? indexes, int semitones)
    {
        if (semitones == 0) return 0;
        var targets = ResolveIndexes(indexes);
        var changed = targets
            .Where(index => Math.Clamp(notes[index].Pitch + semitones, 0, 127) != notes[index].Pitch)
            .ToList();
        if (changed.Count == 0) return 0;

        PushUndo();
        foreach (var index in changed)
        {
            notes[index] = notes[index] with
            {
                Pitch = Math.Clamp(notes[index].Pitch + semitones, 0, 127),
            };
        }
        NotifyChanged();
        return changed.Count;
    }

    /// <summary>Folds every out-of-range or chromatic pitch onto the nearest lyre key.</summary>
    /// <returns>Number of notes changed.</returns>
    public int FoldAllToLyre() => FoldToPitches(null, MidiPlayabilityCalculator.LyrePitches);

    /// <summary>
    /// Folds selected notes, or every note when no indexes are supplied, onto
    /// the nearest pitch in a layout.
    /// </summary>
    /// <returns>Number of notes changed.</returns>
    public int FoldToPitches(
        IEnumerable<int>? indexes,
        IReadOnlyCollection<int> targetPitches)
    {
        ArgumentNullException.ThrowIfNull(targetPitches);
        if (targetPitches.Count == 0) return 0;

        var targets = ResolveIndexes(indexes);
        var changed = new List<int>();
        foreach (var index in targets)
        {
            var folded = NearestPitch(notes[index].Pitch, targetPitches);
            if (folded != notes[index].Pitch) changed.Add(index);
        }
        if (changed.Count == 0) return 0;

        PushUndo();
        foreach (var index in changed)
        {
            notes[index] = notes[index] with
            {
                Pitch = NearestPitch(notes[index].Pitch, targetPitches),
            };
        }
        NotifyChanged();
        return changed.Count;
    }

    /// <summary>Removes notes whose pitch cannot be played on the 21-key lyre.</summary>
    /// <returns>Number of notes removed.</returns>
    public int DeleteUnplayable()
    {
        var targets = Enumerable.Range(0, notes.Count)
            .Where(index => !MidiPlayabilityCalculator.IsDirectLyrePitch(notes[index].Pitch))
            .ToList();
        return Delete(targets);
    }

    /// <summary>Deletes notes that are not keys in the selected layout.</summary>
    /// <returns>Number of notes removed.</returns>
    public int DeleteNotInPitches(IReadOnlyCollection<int> targetPitches)
    {
        ArgumentNullException.ThrowIfNull(targetPitches);
        var playable = targetPitches.ToHashSet();
        var targets = Enumerable.Range(0, notes.Count)
            .Where(index => !playable.Contains(notes[index].Pitch))
            .ToList();
        return Delete(targets);
    }

    /// <summary>Removes notes shorter than the given threshold.</summary>
    /// <returns>Number of notes removed.</returns>
    public int DeleteShorterThan(double seconds)
    {
        if (seconds <= 0) return 0;
        var targets = Enumerable.Range(0, notes.Count)
            .Where(index => notes[index].End - notes[index].Start < seconds)
            .ToList();
        return Delete(targets);
    }

    /// <summary>Adds a note and returns its index after the list is sorted by start time.</summary>
    public int AddNote(double start, double end, int pitch, int velocity = 100)
    {
        var safeStart = Math.Max(0, start);
        var safeEnd = Math.Max(safeStart + MinimumNoteLength, end);
        var note = new ParsedMidiNote(
            safeStart,
            safeEnd,
            Math.Clamp(pitch, 0, 127),
            Math.Clamp(velocity, 1, 127));

        PushUndo();
        var entries = notes
            .Select(existing => (Note: existing, IsNew: false))
            .Append((Note: note, IsNew: true))
            .OrderBy(entry => entry.Note.Start)
            .ToList();
        notes.Clear();
        notes.AddRange(entries.Select(entry => entry.Note));
        Duration = Math.Max(Duration, safeEnd);
        var insertedIndex = entries.FindIndex(entry => entry.IsNew);
        NotifyChanged();
        return insertedIndex;
    }

    /// <summary>Moves one note to a new pitch and start while keeping its length.</summary>
    public bool MoveNote(int index, int pitch, double start)
    {
        if (index < 0 || index >= notes.Count) return false;
        var note = notes[index];
        var newStart = Math.Max(0, start);
        var newPitch = Math.Clamp(pitch, 0, 127);
        if (newPitch == note.Pitch && Math.Abs(newStart - note.Start) < 1e-9) return false;

        return MoveNotes(new[] { index }, newStart - note.Start, newPitch - note.Pitch) > 0;
    }

    /// <summary>
    /// Moves the selected notes together while preserving their relative
    /// timing and pitch intervals.
    /// </summary>
    /// <returns>Number of notes moved.</returns>
    public int MoveNotes(IEnumerable<int> indexes, double secondsDelta, int semitoneDelta)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        var targets = ResolveIndexes(indexes);
        lastMovedIndexes.Clear();
        if (targets.Count == 0) return 0;

        var minimumStart = targets.Min(index => notes[index].Start);
        var minimumPitch = targets.Min(index => notes[index].Pitch);
        var maximumPitch = targets.Max(index => notes[index].Pitch);
        var appliedTimeDelta = Math.Max(secondsDelta, -minimumStart);
        var appliedPitchDelta = Math.Clamp(semitoneDelta, -minimumPitch, 127 - maximumPitch);
        if (Math.Abs(appliedTimeDelta) < 1e-9 && appliedPitchDelta == 0) return 0;

        var targetSet = targets.ToHashSet();
        var entries = notes
            .Select((note, index) => (Note: note, IsMoved: targetSet.Contains(index)))
            .ToList();
        for (var index = 0; index < entries.Count; index++)
        {
            if (!entries[index].IsMoved) continue;
            var note = entries[index].Note;
            entries[index] = (
                note with
                {
                    Start = note.Start + appliedTimeDelta,
                    End = note.End + appliedTimeDelta,
                    Pitch = note.Pitch + appliedPitchDelta,
                },
                true);
        }

        PushUndo();
        var ordered = entries.OrderBy(entry => entry.Note.Start).ToList();
        notes.Clear();
        notes.AddRange(ordered.Select(entry => entry.Note));
        for (var index = 0; index < ordered.Count; index++)
        {
            if (ordered[index].IsMoved) lastMovedIndexes.Add(index);
        }
        NotifyChanged();
        return lastMovedIndexes.Count;
    }

    /// <summary>Changes one note's end time, keeping at least the minimum length.</summary>
    public bool ResizeNote(int index, double end)
    {
        if (index < 0 || index >= notes.Count) return false;
        var note = notes[index];
        var newEnd = Math.Max(note.Start + MinimumNoteLength, end);
        if (Math.Abs(newEnd - note.End) < 1e-9) return false;

        PushUndo();
        notes[index] = note with { End = newEnd };
        Duration = Math.Max(Duration, newEnd);
        NotifyChanged();
        return true;
    }

    /// <summary>Changes the end time of multiple selected notes by a relative amount.</summary>
    /// <returns>Number of notes whose end time changed.</returns>
    public int ResizeNotes(IEnumerable<int> indexes, double secondsDelta)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        var targets = ResolveIndexes(indexes);
        var changed = targets
            .Select(index => (
                Index: index,
                End: Math.Max(notes[index].Start + MinimumNoteLength, notes[index].End + secondsDelta)))
            .Where(item => Math.Abs(item.End - notes[item.Index].End) >= 1e-9)
            .ToList();
        if (changed.Count == 0) return 0;

        PushUndo();
        foreach (var item in changed)
        {
            notes[item.Index] = notes[item.Index] with { End = item.End };
        }
        Duration = Math.Max(Duration, notes.Max(note => note.End));
        NotifyChanged();
        return changed.Count;
    }

    /// <summary>Restores the previous state, if any.</summary>
    public bool Undo()
    {
        if (undoStack.Count == 0) return false;
        redoStack.Push(Snapshot());
        Restore(undoStack.Pop());
        return true;
    }

    /// <summary>Reapplies the last undone change, if any.</summary>
    public bool Redo()
    {
        if (redoStack.Count == 0) return false;
        undoStack.Push(Snapshot());
        Restore(redoStack.Pop());
        return true;
    }

    /// <summary>Writes the current notes as a Genshin-playable MIDI file.</summary>
    public void Save(string path)
    {
        var native = notes
            .Select(note => new NativeNote(
                note.Start,
                note.End,
                note.Pitch,
                Math.Clamp(note.Velocity / 127.0, 1.0 / 127.0, 1.0)))
            .ToList();
        NativeMidiWriter.WriteNotes(path, native, Duration);
    }

    /// <summary>Nearest playable lyre pitch, preferring the octave-folded value.</summary>
    public static int NearestLyrePitch(int pitch)
    {
        return NearestPitch(pitch, MidiPlayabilityCalculator.LyrePitches);
    }

    private static int NearestPitch(
        int pitch,
        IReadOnlyCollection<int> targetPitches)
    {
        var samePitchClass = targetPitches
            .Where(candidate => candidate % 12 == pitch % 12)
            .OrderBy(candidate => Math.Abs(candidate - pitch))
            .ThenBy(candidate => candidate)
            .FirstOrDefault(-1);
        if (samePitchClass >= 0) return samePitchClass;

        return targetPitches
            .OrderBy(candidate => Math.Abs(candidate - pitch))
            .ThenBy(candidate => candidate)
            .First();
    }

    private List<int> ResolveIndexes(IEnumerable<int>? indexes)
        => (indexes ?? Enumerable.Range(0, notes.Count))
            .Where(index => index >= 0 && index < notes.Count)
            .Distinct()
            .ToList();

    /// <summary>Index of the note changed by the last <see cref="MoveNote"/> call.</summary>
    public int LastMovedIndex => lastMovedIndexes.Count == 1 ? lastMovedIndexes[0] : -1;

    /// <summary>New indexes of the notes changed by the last move operation.</summary>
    public IReadOnlyList<int> LastMovedIndexes => lastMovedIndexes;

    private void PushUndo()
    {
        undoStack.Push(Snapshot());
        redoStack.Clear();
    }

    private (List<ParsedMidiNote>, double) Snapshot() => (new List<ParsedMidiNote>(notes), Duration);

    private void Restore((List<ParsedMidiNote> Notes, double Duration) snapshot)
    {
        notes.Clear();
        notes.AddRange(snapshot.Notes);
        Duration = snapshot.Duration;
        NotifyChanged();
    }

    private void NotifyChanged() => Changed?.Invoke();
}
