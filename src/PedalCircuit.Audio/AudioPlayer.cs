using NAudio.Wave;
using PedalCircuit.Core;

namespace PedalCircuit.Audio;

/// <summary>Plays a simulated waveform (in volts) through the default speakers.</summary>
public sealed class AudioPlayer : IAudioOutput, IDisposable
{
    WasapiPlayer? _out;

    public void Play(double[] samples, int sampleRate, bool matchLoudness)
    {
        Stop();
        var provider = new BufferSampleProvider(ForSpeakers(samples, sampleRate, matchLoudness), sampleRate);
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

    /// <summary>Saves a waveform as a 32-bit float mono WAV, at the level <see cref="Play"/> plays it.</summary>
    public static void SaveWav(string path, double[] samples, int sampleRate, bool matchLoudness)
    {
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1));
        var buf = ForSpeakers(samples, sampleRate, matchLoudness);
        writer.WriteSamples(buf, 0, buf.Length);
    }

    /// <summary>Scaled for the speakers, with short fades at both ends so playback doesn't click.</summary>
    public static float[] ForSpeakers(double[] samples, int sampleRate, bool matchLoudness)
    {
        var buf = PlaybackLevel.ToSpeakers(samples, matchLoudness);
        PlaybackFade.Apply(buf, sampleRate);
        return buf;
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
