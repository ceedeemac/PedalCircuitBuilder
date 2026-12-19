using System.Numerics;
using MathNet.Numerics.IntegralTransforms;

namespace PedalCircuit.Core;

/// <summary>A magnitude spectrum: one level per frequency bin, from 0 Hz up to Nyquist.</summary>
public sealed record Spectrum(double[] FrequencyHz, double[] Magnitude)
{
    /// <summary>Spacing between bins, in Hz.</summary>
    public double BinHz => FrequencyHz.Length > 1 ? FrequencyHz[1] - FrequencyHz[0] : 0;

    /// <summary>The level in dB relative to 1 V peak (0 dB = a 1 V peak sine). Silence floors at -240 dB.</summary>
    public static double ToDb(double magnitude) => 20 * Math.Log10(Math.Max(magnitude, 1e-12));

    /// <summary>The bin with the largest magnitude between two frequencies.</summary>
    public (double FrequencyHz, double Magnitude) PeakBetween(double fromHz, double toHz)
    {
        double bestF = 0, bestM = -1;
        for (int k = 0; k < FrequencyHz.Length; k++)
        {
            if (FrequencyHz[k] < fromHz || FrequencyHz[k] > toHz) continue;
            if (Magnitude[k] > bestM) { bestM = Magnitude[k]; bestF = FrequencyHz[k]; }
        }
        return (bestF, Math.Max(bestM, 0));
    }
}

/// <summary>FFT of a waveform, for the spectrum plot only.</summary>
public static class SpectrumAnalyzer
{
    /// <summary>
    /// Hann-windowed FFT of the whole waveform, zero-padded to a power of two. The DC level is
    /// removed first, and magnitudes are scaled so a sine of peak A that lasts the whole
    /// waveform reads close to A at its frequency.
    /// </summary>
    public static Spectrum Analyze(double[] samples, int sampleRate)
    {
        if (samples.Length < 2) return new Spectrum([], []);

        int n = 1;
        while (n < samples.Length) n <<= 1;
        double mean = samples.Average();
        var buf = new Complex[n];
        double windowSum = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            double w = 0.5 * (1 - Math.Cos(2 * Math.PI * i / (samples.Length - 1)));
            windowSum += w;
            buf[i] = new Complex((samples[i] - mean) * w, 0);
        }
        Fourier.Forward(buf, FourierOptions.Matlab);   // Matlab: no scaling, so we scale below

        int half = n / 2;
        var freq = new double[half];
        var mag = new double[half];
        for (int k = 0; k < half; k++)
        {
            freq[k] = (double)k * sampleRate / n;
            mag[k] = buf[k].Magnitude * 2 / windowSum;
        }
        return new Spectrum(freq, mag);
    }
}
