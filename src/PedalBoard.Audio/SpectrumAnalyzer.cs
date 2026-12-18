using System.Numerics;
using MathNet.Numerics.IntegralTransforms;

namespace PedalBoard.Audio;

/// <summary>FFT of the output waveform, for the spectrum plot only.</summary>
public static class SpectrumAnalyzer
{
    /// <summary>Returns (frequency Hz, magnitude) pairs up to Nyquist, Hann-windowed.</summary>
    public static (double[] FrequencyHz, double[] Magnitude) Analyze(double[] samples, int sampleRate)
    {
        int n = 1;
        while (n < samples.Length) n <<= 1;
        var buf = new Complex[n];
        for (int i = 0; i < samples.Length; i++)
        {
            double w = 0.5 * (1 - Math.Cos(2 * Math.PI * i / Math.Max(1, samples.Length - 1)));
            buf[i] = new Complex(samples[i] * w, 0);
        }
        Fourier.Forward(buf, FourierOptions.Matlab);

        int half = n / 2;
        var freq = new double[half];
        var mag = new double[half];
        for (int k = 0; k < half; k++)
        {
            freq[k] = (double)k * sampleRate / n;
            mag[k] = buf[k].Magnitude * 2 / samples.Length;
        }
        return (freq, mag);
    }
}
