namespace GenshinMusicStudio.Core;

/// <summary>
/// Maps Basic Pitch output frame indices back to source audio seconds using the
/// exact window hop used for slicing, avoiding cumulative drift across windows.
/// </summary>
public static class BasicPitchFrameTiming
{
    public static double[] Create(
        int frameCount,
        int hopSizeSamples,
        int fftHopSamples,
        int sampleRate,
        int framesPerWindow)
    {
        if (frameCount < 0 || hopSizeSamples <= 0 || fftHopSamples <= 0 || sampleRate <= 0 || framesPerWindow <= 0)
            throw new ArgumentOutOfRangeException(nameof(frameCount), "帧数必须非负，时间参数必须为正数。");

        var times = new double[frameCount];
        for (var t = 0; t < frameCount; t++)
        {
            var window = t / framesPerWindow;
            var localFrame = t % framesPerWindow;
            times[t] = (window * hopSizeSamples + localFrame * (double)fftHopSamples) / sampleRate;
        }
        return times;
    }
}
