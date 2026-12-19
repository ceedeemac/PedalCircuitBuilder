using NAudio.Wave;
using PedalCircuit.Core;

namespace PedalCircuit.Audio;

/// <summary>Plays a simulated waveform (in volts) through the default speakers.</summary>
public sealed class AudioPlayer : IAudioOutput, IDisposable
{
    WasapiPlayer? _out;

    public void Play(double[] samples, int sampleRate)
    {
        Stop();
        var provider = new BufferSampleProvider(ForSpeakers(samples, sampleRate), sampleRate);
        _out = new WasapiPlayerBuilder().Build();   // default speakers, shared mode
        _out.Init(provider.ToWaveProvider());
        _out.Play();
    }

    public void Stop()
    {
        _out?.Stop();
        _out?.Dispose();
        _out = null;
    }

    public void Dispose() => Stop();

    /// <summary>Saves a waveform as a 32-bit float mono WAV.</summary>
    public static void SaveWav(string path, double[] samples, int sampleRate)
    {
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1));
        var buf = ForSpeakers(samples, sampleRate);
        writer.WriteSamples(buf, 0, buf.Length);
    }

    /// <summary>Normalized, with short fades at both ends so playback doesn't click.</summary>
    public static float[] ForSpeakers(double[] samples, int sampleRate)
    {
        var buf = Normalize(samples);
        PlaybackFade.Apply(buf, sampleRate);
        return buf;
    }

    /// <summary>
    /// Volts to the -1..+1 range. Removes DC offset and scales the peak to 0.9 so a
    /// quiet circuit is still audible and a loud one does not clip.
    /// </summary>
    public static float[] Normalize(double[] samples)
    {
        if (samples.Length == 0) return [];
        double mean = samples.Average();
        double peak = samples.Max(s => Math.Abs(s - mean));
        double gain = peak > 1e-12 ? 0.9 / peak : 0;
        var result = new float[samples.Length];
        for (int i = 0; i < samples.Length; i++) result[i] = (float)((samples[i] - mean) * gain);
        return result;
    }

    sealed class BufferSampleProvider(float[] data, int sampleRate) : ISampleProvider
    {
        int _pos;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1);

        public int Read(Span<float> buffer)
        {
            int n = Math.Min(buffer.Length, data.Length - _pos);
            if (n <= 0) return 0;
            data.AsSpan(_pos, n).CopyTo(buffer);
            _pos += n;
            return n;
        }
    }
}
