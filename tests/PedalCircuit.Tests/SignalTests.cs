using PedalCircuit.Core;
using PedalCircuit.Spice;

namespace PedalCircuit.Tests;

/// <summary>The freqDef rules, the presets and the dry-note synth (build plan step 6).</summary>
public class SignalTests
{
    [Fact]
    public void Every_preset_is_a_valid_note()
    {
        Assert.NotEmpty(SignalPresets.All);
        foreach (var preset in SignalPresets.All)
            Assert.Empty(preset.Signal.Problems());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(24_000)]
    [InlineData(double.NaN)]
    public void Frequency_must_be_audible_and_below_half_the_sample_rate(double hz) =>
        Assert.NotNull(SignalRules.CheckFrequency(hz));

    [Fact]
    public void Problems_name_the_partial_and_the_field()
    {
        var signal = new Signal([new FreqDef(110, 0.1, 1), new FreqDef(220, 0, 1, DelaySec: 3)], NoteLengthSec: 2);
        var problems = signal.Problems();
        Assert.Equal(2, problems.Count);
        Assert.StartsWith("Partial 2: Amplitude", problems[0]);
        Assert.StartsWith("Partial 2: Delay", problems[1]);
    }

    [Theory]
    [InlineData(0.005)]
    [InlineData(11)]
    public void Note_length_has_limits(double sec) =>
        Assert.NotEmpty(new Signal([new FreqDef(110, 0.1, 1)], sec).Problems());

    [Fact]
    public void Too_many_partials_is_a_problem()
    {
        var partials = Enumerable.Range(1, 11).Select(i => new FreqDef(100 * i, 0.01, 0)).ToList();
        Assert.Contains(new Signal(partials).Problems(), p => p.Contains("1 to 10"));
    }

    [Fact]
    public void Synth_follows_the_SIN_formula()
    {
        var signal = new Signal([new FreqDef(1000, 0.5, 10, PhaseDeg: 90, DelaySec: 0.01)], 0.1);
        var y = SignalSynth.Render(signal);

        Assert.Equal(4801, y.Length);
        Assert.Equal(0.5, y[0], 9);                 // before the delay: VA·sin(90°)
        Assert.Equal(0.5, y[480], 9);               // at t = TD the sine starts at its phase
        double t = 0.05;                            // 40 ms after the delay: a whole number of cycles
        Assert.Equal(0.5 * Math.Exp(-0.04 * 10), y[(int)(t * 48_000)], 6);
    }
}

/// <summary>The dry note computed in C# must match what ngspice puts on the input net.</summary>
[Collection("ngspice")]
public class SignalSynthVsNgSpiceTests
{
    [Fact]
    public async Task Synth_matches_ngspice_input_sample_for_sample()
    {
        var signal = new Signal(
        [
            new FreqDef(110, 0.1, 3),
            new FreqDef(330, 0.05, 6, PhaseDeg: 45),
            new FreqDef(523.25, 0.04, 2, PhaseDeg: 30, DelaySec: 0.0123),
        ], NoteLengthSec: 0.1);

        var run = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("Synth check", ReferenceDecks.RcLowPass(), signal), "out");
        var dry = SignalSynth.Render(signal);

        int n = Math.Min(run.Input.Length, dry.Length);
        Assert.True(Math.Abs(run.Input.Length - dry.Length) <= 1, $"ngspice gave {run.Input.Length} samples, synth {dry.Length}.");
        double worst = 0;
        int worstAt = 0;
        for (int i = 0; i < n; i++)
        {
            double d = Math.Abs(run.Input[i] - dry[i]);
            if (d > worst) { worst = d; worstAt = i; }
        }
        Assert.True(worst < 1e-4, $"Worst difference {worst:G3} V at sample {worstAt} (ngspice {run.Input[worstAt]:G6}, synth {dry[worstAt]:G6}).");
    }
}
