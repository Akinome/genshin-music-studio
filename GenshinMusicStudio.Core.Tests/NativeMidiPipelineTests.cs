using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class NativeMidiPipelineTests
{
    [Fact]
    public void Reader_ConvertsTempoChangesAndSkipsPercussionChannel()
    {
        // 480 ticks/beat. Tempo 500000 (0.5s/beat) for first beat, then 250000 (0.25s/beat).
        var track = new List<byte>();
        void Event(int delta, params byte[] data)
        {
            track.AddRange(TestMidiBuilder.VarLen(delta));
            track.AddRange(data);
        }

        Event(0, 0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20);
        Event(0, 0x90, 60, 100);          // C4 on at t=0
        Event(480, 0xFF, 0x51, 0x03, 0x03, 0xD0, 0x90); // tempo change at t=0.5s
        Event(0, 0x80, 60, 0);            // C4 off at tick 480 (end = 0.5s)
        Event(0, 0x90, 62, 90);           // D4 on at t=0.5s
        Event(0, 0x99, 36, 100);          // percussion on (channel 10)
        Event(480, 0x80, 62, 0);          // D4 off at tick 960 (end = 0.75s)
        Event(0, 0x89, 36, 0);            // percussion off
        Event(0, 0xFF, 0x2F, 0x00);

        var (notes, duration) = MidiSequenceReader.Read(TestMidiBuilder.CreateSingleTrack(track.ToArray()));

        Assert.Equal(2, notes.Count);
        Assert.Equal(0, notes[0].Start, 6);
        Assert.Equal(0.5, notes[0].End, 6);
        Assert.Equal(60, notes[0].Pitch);
        Assert.Equal(0.5, notes[1].Start, 6);
        Assert.Equal(0.75, notes[1].End, 6);
        Assert.Equal(62, notes[1].Pitch);
        Assert.Equal(0.75, duration, 6);
    }

    [Fact]
    public void Converter_FoldsAllNotesToWhiteKeysAndPreservesDuration()
    {
        var notes = new[]
        {
            new NativeNote(0.0, 0.3, 61, 0.8),  // C#4 black key
            new NativeNote(0.2, 0.6, 66, 0.7),  // F#4 black key
            new NativeNote(0.4, 0.9, 100, 0.6), // out of range
        };

        var result = NativeGenshinConverter.Convert(notes, 2.0, new NativeConvertOptions(PreserveDuration: true));

        Assert.NotEmpty(result.Notes);
        Assert.Equal(1.0, result.Scale, 6);
        Assert.Equal(2.0, result.DurationSeconds, 6);
        Assert.All(result.Notes, note =>
        {
            Assert.Contains(note.Pitch, MidiPlayabilityCalculator.LyrePitches);
            Assert.InRange(note.End - note.Start, 0.034, 2.0);
        });
        Assert.Equal(0.3, result.Notes.First(n => n.Start < 0.05).End, 2);
    }

    [Fact]
    public void Converter_MelodyOnlyProducesMonophonicNotes()
    {
        var notes = new[]
        {
            new NativeNote(0.0, 0.5, 60, 0.5),
            new NativeNote(0.0, 0.5, 64, 0.6),
            new NativeNote(0.0, 0.5, 67, 0.9),
        };

        var result = NativeGenshinConverter.Convert(notes, 1.0, new NativeConvertOptions(MelodyOnly: true));

        Assert.NotEmpty(result.Notes);
        for (var i = 1; i < result.Notes.Count; i++)
        {
            Assert.True(result.Notes[i].Start >= result.Notes[i - 1].Start + 0.04 - 1e-6);
        }
    }

    [Fact]
    public void Evaluator_ScoresIdenticalMidiAsPerfectF1()
    {
        var notes = new[] { new NativeNote(0.0, 0.4, 60, 0.8), new NativeNote(0.5, 0.9, 62, 0.8) };
        var path = Path.Combine(Path.GetTempPath(), $"bp-eval-{Guid.NewGuid():N}.mid");
        try
        {
            NativeMidiWriter.WriteNotes(path, notes, 1.0, minimumNoteDurationSeconds: 0.03);
            var metrics = MidiModelEvaluator.Evaluate(path, path);
            Assert.Equal("1.000", metrics["Note F1"]);
            Assert.Equal("100.0%", metrics["Pitch 准确率"]);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Converter_AutoTransposeTurnsDmajorIntoMostlyWhiteKeys()
    {
        // D 大调音阶：D E F# G A B C#（黑键 F# 与 C#）
        var scalePitches = new[] { 62, 64, 66, 67, 69, 71, 73 };
        var notes = scalePitches
            .Select((pitch, index) => new NativeNote(index * 0.5, index * 0.5 + 0.4, pitch, 0.8))
            .ToList();

        var auto = NativeGenshinConverter.Convert(notes, 4.0, new NativeConvertOptions(AutoTranspose: true));
        var manual = NativeGenshinConverter.Convert(notes, 4.0, new NativeConvertOptions(AutoTranspose: false));

        Assert.Equal(-2, auto.TransposeSemitones);
        Assert.Equal(0, auto.RemainingBlackNotes);
        Assert.Equal(0, manual.TransposeSemitones);
        Assert.Equal(2, manual.RemainingBlackNotes);
        Assert.Equal(auto.DurationSeconds, manual.DurationSeconds, 6);
    }

    [Fact]
    public void Converter_SlowDownUsesRequestedMinimumGapInOutputTimeline()
    {
        // 两组音符起始间隔 50ms（大于 30ms 和弦窗口），MinGap=100ms 且保持时长关闭 -> 应放慢约 2 倍。
        var notes = new[]
        {
            new NativeNote(0.0, 0.04, 60, 0.8),
            new NativeNote(0.05, 0.09, 64, 0.8),
        };

        var result = NativeGenshinConverter.Convert(
            notes, 1.0, new NativeConvertOptions(PreserveDuration: false, MinGapMs: 100, AutoTranspose: false));

        Assert.InRange(result.Scale, 2.0, 2.1);
        for (var i = 1; i < result.Notes.Count; i++)
        {
            Assert.True(result.Notes[i].Start - result.Notes[i - 1].Start >= 0.1 - 1e-6);
        }
    }

    [Fact]
    public void FrameTiming_MapsWindowFramesWithoutCumulativeDrift()
    {
        // hop = 43844 - 30*256 = 36164 samples, framesPerWindow = 142
        var times = BasicPitchFrameTiming.Create(142 * 101, 36164, 256, 22050, 142);

        Assert.Equal(0, times[0], 6);
        Assert.Equal(36164 / 22050.0, times[142], 6);
        // 第 100 个窗口的起点时间严格等于 100 * hop / sampleRate
        Assert.Equal(100 * 36164 / 22050.0, times[14200], 6);
    }
}
