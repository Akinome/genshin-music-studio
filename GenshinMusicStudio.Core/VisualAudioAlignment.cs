namespace GenshinMusicStudio.Core;

/// <summary>
/// Estimates the offset between visual key presses and the audible notes by
/// checking which candidate shift makes each detected pitch appear among the
/// strongest spectral peaks right after its onset.
/// </summary>
public static class VisualAudioAlignment
{
    private const int SampleRate = 22050;
    private const int WindowSamples = 4096; // ~0.186 s at 22050 Hz, power of two for the FFT

    /// <summary>Chooses the shift (seconds) with the best pitch-confirmation rate.</summary>
    /// <param name="samples">Mono audio at 22050 Hz.</param>
    /// <param name="notes">Detected visual notes.</param>
    /// <param name="candidateShifts">Shifts to evaluate, in seconds.</param>
    /// <returns>The best shift and its confirmation rate between zero and one.</returns>
    public static (double Shift, double Score) EstimateShift(
        ReadOnlySpan<float> samples,
        IReadOnlyList<NativeNote> notes,
        IReadOnlyList<double> candidateShifts)
    {
        if (notes.Count == 0 || candidateShifts.Count == 0) return (0, 0);

        var window = BuildWindow(WindowSamples);
        var bands = BuildPitchBands(WindowSamples);
        var spectrum = new double[WindowSamples / 2 + 1];
        var real = new double[WindowSamples];
        var imaginary = new double[WindowSamples];

        var bestShift = 0.0;
        var bestScore = -1.0;
        foreach (var shift in candidateShifts)
        {
            var ratioSum = 0.0;
            var total = 0;
            foreach (var note in notes)
            {
                var startSample = (int)Math.Round((note.Start + shift) * SampleRate);
                if (startSample < 0 || startSample + WindowSamples > samples.Length) continue;
                total++;

                for (var i = 0; i < WindowSamples; i++)
                {
                    real[i] = samples[startSample + i] * window[i];
                    imaginary[i] = 0;
                }
                Fft(real, imaginary);
                for (var bin = 0; bin < spectrum.Length; bin++)
                {
                    spectrum[bin] = real[bin] * real[bin] + imaginary[bin] * imaginary[bin];
                }

                var bandIndex = note.Pitch - Key21Layout.LowPitch;
                if (bandIndex < 0 || bandIndex >= bands.Length) continue;
                var expectedEnergy = bands[bandIndex].Sum(spectrum);
                var totalEnergy = 0.0;
                foreach (var band in bands)
                {
                    if (band is not null) totalEnergy += band.Sum(spectrum);
                }
                // Score by how much of the band energy sits at the expected pitch;
                // silence contributes zero instead of matching every empty band.
                if (totalEnergy > 1e-6) ratioSum += expectedEnergy / totalEnergy;
            }

            var score = total == 0 ? 0 : ratioSum / total;
            if (score > bestScore)
            {
                bestScore = score;
                bestShift = shift;
            }
        }

        return (bestShift, Math.Max(0, bestScore));
    }

    private static double[] BuildWindow(int length)
    {
        var window = new double[length];
        for (var i = 0; i < length; i++)
        {
            window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (length - 1));
        }
        return window;
    }

    private static PitchBand[] BuildPitchBands(int windowSamples)
    {
        var binWidth = (double)SampleRate / windowSamples;
        var bands = new PitchBand[Key21Layout.HighPitch - Key21Layout.LowPitch + 1];
        for (var key = 0; key < Key21Layout.KeyCount; key++)
        {
            var octave = key / 7;
            var degree = key % 7;
            var pitch = Key21Layout.LowPitch + octave * 12 + Key21Layout.DegreeToSemitone(degree);
            var frequency = 440 * Math.Pow(2, (pitch - 69) / 12.0);
            var low = Math.Max(1, (int)Math.Floor(frequency * 0.98 / binWidth));
            var high = Math.Min(windowSamples / 2, (int)Math.Ceiling(frequency * 1.02 / binWidth));
            bands[pitch - Key21Layout.LowPitch] = new PitchBand(low, high, pitch);
        }
        return bands;
    }

    private static void Fft(double[] real, double[] imaginary)
    {
        var n = real.Length;
        var j = 0;
        for (var i = 1; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imaginary[i], imaginary[j]) = (imaginary[j], imaginary[i]);
            }
        }

        for (var length = 2; length <= n; length <<= 1)
        {
            var angle = -2 * Math.PI / length;
            var wReal = Math.Cos(angle);
            var wImaginary = Math.Sin(angle);
            for (var start = 0; start < n; start += length)
            {
                var currentReal = 1.0;
                var currentImaginary = 0.0;
                for (var offset = 0; offset < length / 2; offset++)
                {
                    var even = start + offset;
                    var odd = even + length / 2;
                    var tReal = currentReal * real[odd] - currentImaginary * imaginary[odd];
                    var tImaginary = currentReal * imaginary[odd] + currentImaginary * real[odd];
                    real[odd] = real[even] - tReal;
                    imaginary[odd] = imaginary[even] - tImaginary;
                    real[even] += tReal;
                    imaginary[even] += tImaginary;
                    var nextReal = currentReal * wReal - currentImaginary * wImaginary;
                    currentImaginary = currentReal * wImaginary + currentImaginary * wReal;
                    currentReal = nextReal;
                }
            }
        }
    }

    private sealed record PitchBand(int LowBin, int HighBin, int Pitch)
    {
        public double Sum(double[] spectrum)
        {
            var total = 0.0;
            for (var bin = LowBin; bin <= HighBin; bin++) total += spectrum[bin];
            return total;
        }
    }
}
