namespace PedalCircuit.Core;

/// <summary>Result of one transient run: time axis plus input and output node voltages.</summary>
public record SimResult(double[] Time, double[] Output, double[] Input, string Log)
{
    /// <summary>
    /// Every node's DC voltage at the operating point, keyed by net name ("vcc", "n2"...).
    /// Ground (net 0) is not listed: it is 0 V by definition. Empty if the operating point failed.
    /// </summary>
    public IReadOnlyDictionary<string, double> DcVoltages { get; init; } = new Dictionary<string, double>();

    /// <summary>The shortest and longest time each <see cref="Delay"/> reached during the run, in seconds, keyed by its SPICE name.</summary>
    public IReadOnlyDictionary<string, (double Shortest, double Longest)> DelayRanges { get; init; } =
        new Dictionary<string, (double, double)>();
}

/// <summary>Runs a SPICE deck. NgSpiceEngine is the only implementation for now.</summary>
public interface ISimulator
{
    Task<SimResult> RunAsync(string deck, string outputNode, CancellationToken ct = default);
}

/// <summary>Plays a waveform through the speakers. The app never touches NAudio directly.</summary>
public interface IAudioOutput
{
    /// <summary>Plays volts. <paramref name="matchLoudness"/> is explained at <see cref="PlaybackLevel"/>.</summary>
    void Play(double[] samples, int sampleRate, bool matchLoudness);
    void Stop();
}
