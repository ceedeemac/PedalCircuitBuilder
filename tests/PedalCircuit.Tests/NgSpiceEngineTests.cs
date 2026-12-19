using PedalCircuit.Core;
using PedalCircuit.Spice;

namespace PedalCircuit.Tests;

/// <summary>Real ngspice runs (build plan step 2, "Hello ngspice").</summary>
[Collection("ngspice")]   // ngspice is one per process: never run these in parallel
public class NgSpiceEngineTests
{
    static double Rms(double[] x) => Math.Sqrt(x.Select(v => v * v).Average());

    [Fact]
    public async Task Rc_low_pass_cuts_a_high_tone_more_than_a_low_one()
    {
        var low  = new Signal([new FreqDef(100, 0.1, 0)], 0.1);
        var high = new Signal([new FreqDef(5000, 0.1, 0)], 0.1);

        var rLow  = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("RC low", ReferenceDecks.RcLowPass(), low), "out");
        var rHigh = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("RC high", ReferenceDecks.RcLowPass(), high), "out");

        // 0.1 s at 48 kHz on the INTERP grid.
        Assert.InRange(rLow.Time.Length, 4800, 4802);
        Assert.Equal(rLow.Time.Length, rLow.Output.Length);

        double gainLow  = Rms(rLow.Output)  / Rms(rLow.Input);
        double gainHigh = Rms(rHigh.Output) / Rms(rHigh.Input);
        Assert.InRange(gainLow, 0.9, 1.01);    // 100 Hz is well under the ~340 Hz corner
        Assert.InRange(gainHigh, 0.0, 0.12);   // 5 kHz is cut by ~24 dB
    }

    [Fact]
    public async Task Transistor_boost_adds_gain()
    {
        var signal = new Signal([new FreqDef(440, 0.05, 0)], 0.1);
        var r = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("Boost", ReferenceDecks.TransistorBoost(), signal), "out");

        // Skip the first 20 ms while the coupling caps settle.
        var settled = r.Output.Skip(960).ToArray();
        var input = r.Input.Skip(960).ToArray();
        double gain = Rms(settled) / Rms(input);
        Assert.True(gain > 3, $"Expected gain > 3, got {gain:F2}. Log:\n{r.Log}");
    }

    [Fact]
    public async Task Bad_deck_reports_an_error_instead_of_crashing()
    {
        await Assert.ThrowsAnyAsync<Exception>(() =>
            NgSpiceEngine.Instance.RunAsync("* broken\nR1 in\n.tran 1u 1m\n.end", "out"));

        // The engine must still work afterwards.
        var ok = await NgSpiceEngine.Instance.RunAsync(
            DeckWriter.Build("after error", ReferenceDecks.RcLowPass(), new Signal([new FreqDef(100, 0.1, 0)], 0.01)), "out");
        Assert.NotEmpty(ok.Output);
    }
}
