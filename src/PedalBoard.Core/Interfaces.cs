namespace PedalBoard.Core;

/// <summary>Result of one transient run: time axis plus input and output node voltages.</summary>
public record SimResult(double[] Time, double[] Output, double[] Input, string Log);

/// <summary>Runs a SPICE deck. NgSpiceEngine is the only implementation for now.</summary>
public interface ISimulator
{
    Task<SimResult> RunAsync(string deck, string outputNode, CancellationToken ct = default);
}

/// <summary>Plays a waveform through the speakers. The app never touches NAudio directly.</summary>
public interface IAudioOutput
{
    void Play(double[] samples, int sampleRate);
    void Stop();
}
