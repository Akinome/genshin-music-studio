using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class VisualKeyTranscriptionTests
{
    private const int Frames = 120;
    private const double Fps = 30;

    [Fact]
    public void PitchForKey_MatchesPhysicalLayout()
    {
        Assert.Equal(72, VisualKeyTranscription.PitchForKey(0));  // Q
        Assert.Equal(83, VisualKeyTranscription.PitchForKey(6));  // U
        Assert.Equal(60, VisualKeyTranscription.PitchForKey(7));  // A
        Assert.Equal(48, VisualKeyTranscription.PitchForKey(14)); // Z
        Assert.Equal(59, VisualKeyTranscription.PitchForKey(20)); // M
        for (var key = 0; key < Key21Layout.KeyCount; key++)
        {
            var pitch = VisualKeyTranscription.PitchForKey(key);
            Assert.InRange(pitch, Key21Layout.LowPitch, Key21Layout.HighPitch);
            var expectedIndex = (2 - key / 7) * 7 + key % 7;
            Assert.Equal(expectedIndex, Key21Layout.KeyIndexForPitch(pitch));
        }
    }

    [Fact]
    public void PitchForVisualRow_TwoRowsSkipsMiddleAltoOctave()
    {
        Assert.Equal(72, VisualKeyTranscription.PitchForVisualRow(0, 2, 0)); // treble do
        Assert.Equal(83, VisualKeyTranscription.PitchForVisualRow(0, 2, 6)); // treble ti
        Assert.Equal(48, VisualKeyTranscription.PitchForVisualRow(1, 2, 0)); // bass do
        Assert.Equal(59, VisualKeyTranscription.PitchForVisualRow(1, 2, 6)); // bass ti
    }

    [Fact]
    public void DetectNotes_SupportsTwoRowKeyPitchMap()
    {
        var times = new List<double>();
        var means = new List<double[]>();
        var deviations = new List<double[]>();
        for (var frame = 0; frame < Frames; frame++)
        {
            times.Add(frame / Fps);
            var mean = new double[14];
            var deviation = new double[14];
            Array.Fill(mean, 205);
            Array.Fill(deviation, 38);
            means.Add(mean);
            deviations.Add(deviation);
        }
        Flash(means, deviations, key: 0, startFrame: 10, endFrame: 12);
        Flash(means, deviations, key: 7, startFrame: 10, endFrame: 12);
        var pitches = Enumerable.Range(0, 2)
            .SelectMany(row => Enumerable.Range(0, 7)
                .Select(column => VisualKeyTranscription.PitchForVisualRow(row, 2, column)))
            .ToArray();

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations, pitches);

        Assert.Equal(2, notes.Count);
        Assert.All(notes, note => Assert.Equal(10 / Fps, note.Start, 3));
        Assert.Contains(notes, note => note.Pitch == 72);
        Assert.Contains(notes, note => note.Pitch == 48);
    }

    [Fact]
    public void DetectNotes_FindsSingleFlash()
    {
        var (times, means, deviations) = Baseline();
        Flash(means, deviations, key: 8, startFrame: 30, endFrame: 32);

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations);

        var note = Assert.Single(notes);
        Assert.Equal(VisualKeyTranscription.PitchForKey(8), note.Pitch);
        Assert.Equal(30 / Fps, note.Start, 3);
    }

    [Fact]
    public void DetectNotes_KeepsSimultaneousKeysSeparate()
    {
        var (times, means, deviations) = Baseline();
        Flash(means, deviations, key: 0, startFrame: 10, endFrame: 12);
        Flash(means, deviations, key: 14, startFrame: 10, endFrame: 12);

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations);

        Assert.Equal(2, notes.Count);
        Assert.All(notes, note => Assert.Equal(10 / Fps, note.Start, 3));
        Assert.Contains(notes, note => note.Pitch == 72);
        Assert.Contains(notes, note => note.Pitch == 48);
    }

    [Fact]
    public void DetectNotes_MergesRunAcrossOneDroppedFrame()
    {
        var (times, means, deviations) = Baseline();
        Flash(means, deviations, key: 3, startFrame: 20, endFrame: 20);
        Flash(means, deviations, key: 3, startFrame: 22, endFrame: 23);

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations);

        Assert.Single(notes);
    }

    [Fact]
    public void DetectNotes_SeparatesRunsWithTwoDroppedFrames()
    {
        var (times, means, deviations) = Baseline();
        Flash(means, deviations, key: 3, startFrame: 20, endFrame: 20);
        Flash(means, deviations, key: 3, startFrame: 23, endFrame: 24);

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations);

        Assert.Equal(2, notes.Count);
    }

    [Fact]
    public void DetectNotes_SeparatesRunsWithThreeFrameGap()
    {
        var (times, means, deviations) = Baseline();
        Flash(means, deviations, key: 3, startFrame: 20, endFrame: 21);
        Flash(means, deviations, key: 3, startFrame: 25, endFrame: 26);

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations);

        Assert.Equal(2, notes.Count);
    }

    [Fact]
    public void DetectNotes_MapsStrengthToPrototypeVelocity()
    {
        var (times, means, deviations) = Baseline();
        Flash(means, deviations, key: 6, startFrame: 40, endFrame: 42);

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations);

        var note = Assert.Single(notes);
        // Baseline deviation 38, flashed deviation 3 -> strength (38 - 3) / 38.
        var expectedVelocity = Math.Clamp(Math.Round(60 + (35.0 / 38.0) / 2), 40, 120);
        Assert.Equal(expectedVelocity / 127.0, note.Amplitude, 6);
    }

    [Fact]
    public void DetectNotes_SeparatesRetriggersWithGap()
    {
        var (times, means, deviations) = Baseline();
        Flash(means, deviations, key: 5, startFrame: 20, endFrame: 21);
        Flash(means, deviations, key: 5, startFrame: 30, endFrame: 31);

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations);

        Assert.Equal(2, notes.Count);
        Assert.Equal(20 / Fps, notes[0].Start, 3);
        Assert.Equal(30 / Fps, notes[1].Start, 3);
    }

    [Fact]
    public void DetectNotes_IgnoresDarkFrames()
    {
        var (times, means, deviations) = Baseline();
        for (var frame = 0; frame < 10; frame++)
        {
            for (var key = 0; key < Key21Layout.KeyCount; key++)
            {
                means[frame][key] = 0;
                deviations[frame][key] = 0;
            }
        }
        Flash(means, deviations, key: 2, startFrame: 50, endFrame: 52);

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations);

        var note = Assert.Single(notes);
        Assert.Equal(VisualKeyTranscription.PitchForKey(2), note.Pitch);
    }

    [Fact]
    public void DetectNotes_UsesOneFrameForInstantFlash()
    {
        var (times, means, deviations) = Baseline();
        Flash(means, deviations, key: 1, startFrame: 40, endFrame: 40);

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations);

        var note = Assert.Single(notes);
        Assert.Equal(1 / Fps, note.End - note.Start, 6);
    }

    [Fact]
    public void DetectNotes_UsesNextFrameAsVisualRelease()
    {
        var (times, means, deviations) = Baseline();
        Flash(means, deviations, key: 1, startFrame: 40, endFrame: 44);

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations);

        var note = Assert.Single(notes);
        Assert.Equal(5 / Fps, note.End - note.Start, 6);
    }

    [Fact]
    public void DetectNotes_EstimatesReleaseForHighlightAtVideoEnd()
    {
        var (times, means, deviations) = Baseline();
        Flash(means, deviations, key: 1, startFrame: Frames - 2, endFrame: Frames - 1);

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations);

        var note = Assert.Single(notes);
        Assert.Equal(2 / Fps, note.End - note.Start, 6);
    }

    [Fact]
    public void DetectNotes_ExtendsHoldUntilKeyColorReturns()
    {
        var (times, means, deviations) = Baseline();
        var holds = BaselineHolds();
        Flash(means, deviations, key: 4, startFrame: 20, endFrame: 22);
        Hold(holds, key: 4, startFrame: 23, endFrame: 53);

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations,
            Enumerable.Range(0, Key21Layout.KeyCount).Select(VisualKeyTranscription.PitchForKey).ToArray(),
            holds);

        var note = Assert.Single(notes);
        Assert.Equal(34 / Fps, note.End - note.Start, 6);
    }

    [Fact]
    public void DetectNotes_DoesNotExtendHoldWhenKeyIsNotVisible()
    {
        var (times, means, deviations) = Baseline();
        var holds = BaselineHolds();
        Flash(means, deviations, key: 4, startFrame: 20, endFrame: 22);
        for (var frame = 23; frame <= 60; frame++)
        {
            means[frame][4] = 0;
            Hold(holds, key: 4, startFrame: frame, endFrame: frame);
        }

        var notes = VisualKeyTranscription.DetectNotes(times, means, deviations,
            Enumerable.Range(0, Key21Layout.KeyCount).Select(VisualKeyTranscription.PitchForKey).ToArray(),
            holds);

        var note = Assert.Single(notes);
        Assert.Equal(3 / Fps, note.End - note.Start, 6);
    }

    [Fact]
    public void ShiftNotes_MovesAndClampsAtZero()
    {
        var notes = new List<NativeNote>
        {
            new(0.05, 0.2, 60, 0.8),
            new(1.0, 1.2, 64, 0.8),
        };

        var shifted = VisualKeyTranscription.ShiftNotes(notes, -0.1);
        Assert.Equal(0, shifted[0].Start);
        Assert.Equal(0.9, shifted[1].Start, 3);

        var forward = VisualKeyTranscription.ShiftNotes(notes, 0.2);
        Assert.Equal(0.25, forward[0].Start, 3);
    }

    private static (List<double> Times, List<double[]> Means, List<double[]> Deviations) Baseline()
    {
        var times = new List<double>();
        var means = new List<double[]>();
        var deviations = new List<double[]>();
        for (var frame = 0; frame < Frames; frame++)
        {
            times.Add(frame / Fps);
            var mean = new double[Key21Layout.KeyCount];
            var deviation = new double[Key21Layout.KeyCount];
            Array.Fill(mean, 205);
            Array.Fill(deviation, 38);
            means.Add(mean);
            deviations.Add(deviation);
        }
        return (times, means, deviations);
    }

    private static List<double[]> BaselineHolds()
    {
        var holds = new List<double[]>();
        for (var frame = 0; frame < Frames; frame++)
        {
            var values = new double[Key21Layout.KeyCount];
            Array.Fill(values, 220);
            holds.Add(values);
        }
        return holds;
    }

    private static void Flash(List<double[]> means, List<double[]> deviations, int key, int startFrame, int endFrame)
    {
        for (var frame = startFrame; frame <= endFrame; frame++)
        {
            means[frame][key] = 235;
            deviations[frame][key] = 3;
        }
    }

    private static void Hold(List<double[]> holds, int key, int startFrame, int endFrame)
    {
        for (var frame = startFrame; frame <= endFrame; frame++)
            holds[frame][key] = 120;
    }
}
