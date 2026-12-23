using System.Globalization;

namespace PedalCircuit.Core;

/// <summary>
/// Turns volts into the -1..+1 range the speakers take. With loudness matched, every sound peaks at
/// the same level, so a quiet circuit is easy to hear. Without it, all sounds share one fixed scale,
/// so a boost sounds louder than its input. Either way the peak never passes <see cref="Peak"/>.
/// </summary>
public static class PlaybackLevel
{
    /// <summary>The loudest a sound may peak, where 1 is the most the speakers can take.</summary>
    public const double Peak = 0.9;

    /// <summary>On the fixed scale, a sound this many volts from its middle plays at <see cref="Peak"/>.</summary>
    public const double FullScaleVolts = 2.0;

    /// <summary>
    /// The sound for the speakers, with its DC offset removed. On the fixed scale, a sound over
    /// <see cref="FullScaleVolts"/> is turned down as a whole. Clipping it would add distortion the
    /// circuit didn't make.
    /// </summary>
    public static float[] ToSpeakers(double[] samples, bool matchLoudness)
    {
        if (samples.Length == 0) return [];
        var (mean, peak) = Measure(samples);
        double fullScale = matchLoudness ? peak : Math.Max(peak, FullScaleVolts);
        double gain = fullScale > 1e-12 ? Peak / fullScale : 0;
        var result = new float[samples.Length];
        for (int i = 0; i < samples.Length; i++) result[i] = (float)((samples[i] - mean) * gain);
        return result;
    }

    /// <summary>
    /// Says how loud a sound is on the fixed scale, and by how much it had to be turned down, if at all.
    /// </summary>
    /// <param name="name">What the sound is, to start the sentence: "The output".</param>
    public static string Describe(string name, double[] samples)
    {
        double peak = samples.Length == 0 ? 0 : Measure(samples).Peak;
        var level = $"{name} peaks at {Volts(peak)}";
        double cutDb = 20 * Math.Log10(Math.Max(peak, FullScaleVolts) / FullScaleVolts);
        return cutDb < 0.05
            ? level + "."
            : $"{level}, over the {Volts(FullScaleVolts)} limit, so it was turned down by {F(cutDb, "0.#")} dB.";
    }

    static (double Mean, double Peak) Measure(double[] samples)
    {
        double mean = samples.Average();
        return (mean, samples.Max(s => Math.Abs(s - mean)));
    }

    static string Volts(double v) => v >= 0.9995 ? F(v, "0.##") + " V" : F(v * 1000, "0.#") + " mV";

    static string F(double v, string format) => v.ToString(format, CultureInfo.InvariantCulture);
}
