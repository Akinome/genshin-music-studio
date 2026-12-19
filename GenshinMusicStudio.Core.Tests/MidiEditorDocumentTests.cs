using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class MidiEditorDocumentTests
{
    private static MidiEditorDocument Sample() => new(
        new[]
        {
            new ParsedMidiNote(0.0, 0.5, 60, 90),
            new ParsedMidiNote(0.5, 1.0, 62, 80),
            new ParsedMidiNote(1.0, 1.03, 61, 70),
            new ParsedMidiNote(1.5, 2.5, 86, 60),
        },
        duration: 3.0);

    [Fact]
    public void Delete_RemovesSelectedNotesAndSupportsUndoRedo()
    {
        var document = Sample();

        Assert.Equal(2, document.Delete(new[] { 0, 2 }));
        Assert.Equal(2, document.Notes.Count);
        Assert.True(document.CanUndo);

        Assert.True(document.Undo());
        Assert.Equal(4, document.Notes.Count);
        Assert.True(document.CanRedo);

        Assert.True(document.Redo());
        Assert.Equal(2, document.Notes.Count);
    }

    [Fact]
    public void Delete_IgnoresOutOfRangeIndexes()
    {
        var document = Sample();
        Assert.Equal(0, document.Delete(new[] { -1, 99 }));
        Assert.False(document.CanUndo);
    }

    [Fact]
    public void Transpose_ShiftsOnlySelectedNotes()
    {
        var document = Sample();

        Assert.Equal(1, document.Transpose(new[] { 1 }, 12));
        Assert.Equal(74, document.Notes[1].Pitch);
        Assert.Equal(60, document.Notes[0].Pitch);
    }

    [Fact]
    public void Transpose_ClampsToMidiRange()
    {
        var document = Sample();
        document.Transpose(new[] { 3 }, 60);
        Assert.Equal(127, document.Notes[3].Pitch);
    }

    [Fact]
    public void FoldAllToLyre_MapsChromaticAndOutOfRangePitches()
    {
        var document = Sample();

        var changed = document.FoldAllToLyre();

        Assert.Equal(2, changed);
        Assert.All(document.Notes, note =>
            Assert.True(MidiPlayabilityCalculator.IsLyrePitch(note.Pitch)));
        Assert.DoesNotContain(
            document.Notes,
            note => note.Pitch == 61 || note.Pitch == 86);
    }

    [Fact]
    public void DeleteUnplayable_RemovesChromaticAndOutOfRangeNotes()
    {
        var document = Sample();
        Assert.Equal(2, document.DeleteUnplayable());
        Assert.DoesNotContain(document.Notes, note => note.Pitch == 61);
        Assert.DoesNotContain(document.Notes, note => note.Pitch == 86);
    }

    [Fact]
    public void FoldToPitches_ChangesOnlySelectedNotes()
    {
        var document = Sample();

        var changed = document.FoldToPitches(
            new[] { 0, 2 },
            KeyboardLayoutPresets.Lyre21.KeyPitches);

        Assert.Equal(1, changed);
        Assert.Equal(60, document.Notes[0].Pitch);
        Assert.Equal(60, document.Notes[2].Pitch);
        Assert.Equal(86, document.Notes[3].Pitch);
    }

    [Fact]
    public void DeleteNotInPitches_UsesTheSelectedLayoutExactly()
    {
        var document = Sample();

        var removed = document.DeleteNotInPitches(
            KeyboardLayoutPresets.Lyre21.KeyPitches);

        Assert.Equal(2, removed);
        Assert.All(
            document.Notes,
            note => Assert.True(
                KeyboardLayoutPresets.Lyre21.ContainsPitch(note.Pitch)));
    }

    [Fact]
    public void DeleteShorterThan_RemovesBlipNotes()
    {
        var document = Sample();
        Assert.Equal(1, document.DeleteShorterThan(0.05));
        Assert.DoesNotContain(document.Notes, note => note.Pitch == 61);
    }

    [Fact]
    public void AddNote_InsertsSortedAndReturnsNewIndex()
    {
        var document = Sample();

        var index = document.AddNote(0.75, 1.25, pitch: 64, velocity: 110);

        Assert.InRange(index, 0, document.Notes.Count - 1);
        Assert.Equal(64, document.Notes[index].Pitch);
        Assert.Equal(0.75, document.Notes[index].Start);
        Assert.Equal(110, document.Notes[index].Velocity);
        Assert.True(document.Notes.SequenceEqual(document.Notes.OrderBy(note => note.Start)));
    }

    [Fact]
    public void AddNote_ExtendsDurationAndSupportsUndo()
    {
        var document = Sample();

        var index = document.AddNote(4.0, 4.5, pitch: 67);

        Assert.Equal(4.5, document.Duration);
        Assert.Equal(67, document.Notes[index].Pitch);
        Assert.True(document.Undo());
        Assert.Equal(4, document.Notes.Count);
        Assert.Equal(3.0, document.Duration);
    }

    [Fact]
    public void AddNote_ClampsPitchVelocityAndMinimumLength()
    {
        var document = Sample();

        var index = document.AddNote(-2, -1, pitch: 200, velocity: 0);

        Assert.Equal(0, document.Notes[index].Start);
        Assert.True(document.Notes[index].End - document.Notes[index].Start >= 0.05);
        Assert.Equal(127, document.Notes[index].Pitch);
        Assert.Equal(1, document.Notes[index].Velocity);
    }

    [Fact]
    public void MoveNote_KeepsLengthAndResortsByStart()
    {
        var document = Sample();

        Assert.True(document.MoveNote(0, pitch: 64, start: 2.0));

        var moved = document.Notes[document.LastMovedIndex];
        Assert.Equal(64, moved.Pitch);
        Assert.Equal(2.0, moved.Start, 6);
        Assert.Equal(2.5, moved.End, 6);
        Assert.True(document.Notes.SequenceEqual(document.Notes.OrderBy(note => note.Start)));
    }

    [Fact]
    public void MoveNotes_MovesSelectionTogetherAndPreservesIntervals()
    {
        var document = Sample();

        Assert.Equal(2, document.MoveNotes(new[] { 0, 1 }, secondsDelta: 0.25, semitoneDelta: 2));

        var moved = document.LastMovedIndexes.Select(index => document.Notes[index]).ToList();
        Assert.Equal(2, moved.Count);
        Assert.Contains(moved, note => note.Start == 0.25 && note.Pitch == 62);
        Assert.Contains(moved, note => note.Start == 0.75 && note.Pitch == 64);
        Assert.Equal(0.5, moved.Max(note => note.Start) - moved.Min(note => note.Start), 6);
    }

    [Fact]
    public void MoveNotes_ClampsWholeGroupAtTimelineStart()
    {
        var document = Sample();

        Assert.Equal(2, document.MoveNotes(new[] { 1, 2 }, secondsDelta: -5.0, semitoneDelta: 0));

        var moved = document.LastMovedIndexes.Select(index => document.Notes[index]).ToList();
        Assert.Equal(0.0, moved.Min(note => note.Start), 6);
        Assert.Equal(0.5, moved.Max(note => note.Start) - moved.Min(note => note.Start), 6);
    }

    [Fact]
    public void MoveNotes_ClampsPitchRangeWithoutCollapsingIntervals()
    {
        var document = Sample();

        Assert.Equal(2, document.MoveNotes(new[] { 1, 3 }, secondsDelta: 0, semitoneDelta: 60));

        var moved = document.LastMovedIndexes.Select(index => document.Notes[index]).ToList();
        Assert.Equal(103, moved.Min(note => note.Pitch));
        Assert.Equal(127, moved.Max(note => note.Pitch));
        Assert.Equal(24, moved.Max(note => note.Pitch) - moved.Min(note => note.Pitch));
    }

    [Fact]
    public void MoveNotes_CanBeUndoneAsOneOperation()
    {
        var document = Sample();
        document.MoveNotes(new[] { 0, 1 }, secondsDelta: 1.0, semitoneDelta: 2);

        Assert.True(document.Undo());

        Assert.Equal(0.0, document.Notes[0].Start);
        Assert.Equal(60, document.Notes[0].Pitch);
        Assert.Equal(0.5, document.Notes[1].Start);
        Assert.Equal(62, document.Notes[1].Pitch);
    }

    [Fact]
    public void ResizeNote_EnforcesMinimumLengthAndExtendsDuration()
    {
        var document = Sample();

        Assert.True(document.ResizeNote(0, end: 0.01));
        Assert.True(document.Notes[0].End - document.Notes[0].Start >= 0.05);

        Assert.True(document.ResizeNote(0, end: 4.0));
        Assert.Equal(4.0, document.Duration);
    }

    [Fact]
    public void ResizeNotes_ChangesSelectedDurationsTogether()
    {
        var document = Sample();

        Assert.Equal(2, document.ResizeNotes(new[] { 0, 1 }, secondsDelta: 0.25));
        Assert.Equal(0.75, document.Notes[0].End, 6);
        Assert.Equal(1.25, document.Notes[1].End, 6);

        Assert.True(document.Undo());
        Assert.Equal(0.5, document.Notes[0].End, 6);
        Assert.Equal(1.0, document.Notes[1].End, 6);
    }

    [Fact]
    public void Undo_RestoresMovedNotePosition()
    {
        var document = Sample();
        document.MoveNote(0, pitch: 64, start: 2.0);

        Assert.True(document.Undo());
        Assert.Equal(60, document.Notes[0].Pitch);
        Assert.Equal(0.0, document.Notes[0].Start);
    }

    [Fact]
    public void NewEdit_ClearsRedoHistory()
    {
        var document = Sample();
        document.Delete(new[] { 0 });
        document.Undo();
        Assert.True(document.CanRedo);

        document.Delete(new[] { 1 });
        Assert.False(document.CanRedo);
    }

    [Fact]
    public void Save_WritesReloadableMidi()
    {
        var document = Sample();
        document.Delete(new[] { 2 });
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".mid");
        try
        {
            document.Save(path);
            var (notes, duration) = MidiFileParser.ParseNotes(path);
            Assert.Equal(3, notes.Count);
            Assert.True(duration >= 2.5);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Changed_FiresOnMutationUndoAndRedo()
    {
        var document = Sample();
        var count = 0;
        document.Changed += () => count++;

        document.Delete(new[] { 0 });
        document.Undo();
        document.Redo();

        Assert.Equal(3, count);
    }

    [Fact]
    public void SetDuration_ExtendsTimelineAndSupportsUndo()
    {
        var document = Sample();

        Assert.True(document.SetDuration(10.0));
        Assert.Equal(10.0, document.Duration);

        Assert.True(document.Undo());
        Assert.Equal(3.0, document.Duration);

        Assert.True(document.Redo());
        Assert.Equal(10.0, document.Duration);
    }

    [Fact]
    public void SetDuration_CannotShrinkBelowLastNoteEnd()
    {
        var document = Sample();

        Assert.True(document.SetDuration(1.0));
        Assert.Equal(2.5, document.Duration);
    }

    [Fact]
    public void SetDuration_SavedFileKeepsNewTimeline()
    {
        var document = Sample();
        document.SetDuration(12.0);
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".mid");
        try
        {
            document.Save(path);
            var (_, duration) = MidiFileParser.ParseNotes(path);
            Assert.True(duration >= 11.9, $"expected >= 11.9 but was {duration}");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
