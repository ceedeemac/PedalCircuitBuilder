namespace PedalCircuit.Core;

/// <summary>
/// Short fades at the start and end of a sound, so playback and saved WAVs don't click when
/// the speaker jumps from silence to the note or is cut off mid-wave. Applied only to audio:
/// the simulation and the plot keep the waveform exactly as computed.
/// </summary>
public static class PlaybackFade
{
    public const double FadeInSec = 0.005;
    public const double FadeOutSec = 0.010;

    /// <summary>Applies raised-cosine fades in place. Fades shrink to fit a sound shorter than both together.</summary>
    public static void Apply(float[] samples, int sampleRate)
    {
        int n = samples.Length;
        int fadeIn = Math.Min((int)(FadeInSec * sampleRate), n / 2);
        int fadeOut = Math.Min((int)(FadeOutSec * sampleRate), n - fadeIn);

        for (int i = 0; i < fadeIn; i++)
            samples[i] *= (float)Gain(i, fadeIn);
        for (int i = 0; i < fadeOut; i++)
            samples[n - 1 - i] *= (float)Gain(i, fadeOut);
    }

    /// <summary>0 at i = 0, rising smoothly to 1 at i = length.</summary>
    static double Gain(int i, int length) => 0.5 - 0.5 * Math.Cos(Math.PI * i / length);
}
