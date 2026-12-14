using Xunit;

namespace GenshinMusicStudio.Core.Tests;

public sealed class VisualAudioAlignmentTests
{
    private const int SampleRate = 22050;

    [Fact]
    public void EstimateShift_PrefersShiftThatAlignsAudio()
    {
        const double offset = 0.2;
        var notes = new List<NativeNote>();
        var samples = new float[SampleRate * 6];
        var onsets = new[] { 0.5, 1.4, 2.3, 3.2, 4.1 };
        var pitches = new[] { 60, 64, 67, 72, 76 };
        for (var i = 0; i < onsets.Length; i++)
        {
            notes.Add(new NativeNote(onsets[i], onsets[i] + 0.15, pitches[i], 0.8));
            AddTone(samples, onsets[i] + offset, pitches[i], 0.35);
        }

        var (shift, score) = VisualAudioAlignment.EstimateShift(samples, notes,
            new[] { 0.0, 0.067, 0.133, 0.2, 0.267, 0.333 });

        Assert.InRange(shift, 0.15, 0.3);
        Assert.True(score > 0.8, $"score={score}");
    }

    [Fact]
    public void EstimateShift_ReturnsZeroForEmptyInput()
    {
        var (shift, score) = VisualAudioAlignment.EstimateShift(
            new float[SampleRate], new List<NativeNote>(), new[] { 0.0, 0.2 });
        Assert.Equal(0, shift);
        Assert.Equal(0, score);
    }

    private static void AddTone(float[] samples, double startSeconds, int pitch, double durationSeconds)
    {
        var frequency = 440 * Math.Pow(2, (pitch - 69) / 12.0);
        var start = (int)(startSeconds * SampleRate);
        var length = (int)(durationSeconds * SampleRate);
        for (var i = 0; i < length && start + i < samples.Length; i++)
        {
            var envelope = Math.Min(1.0, (length - i) / (0.05 * SampleRate));
            samples[start + i] += (float)(0.5 * envelope * Math.Sin(2 * Math.PI * frequency * i / SampleRate));
        }
    }
}
