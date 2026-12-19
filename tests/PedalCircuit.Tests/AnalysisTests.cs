using PedalCircuit.Core;
using PedalCircuit.Spice;

namespace PedalCircuit.Tests;

/// <summary>Build plan step 7: the spectrum and the bias check, without ngspice.</summary>
public class SpectrumTests
{
    static double[] Sine(double hz, double amplitude, double seconds, int sr = 48_000) =>
        Enumerable.Range(0, (int)(seconds * sr)).Select(i => amplitude * Math.Sin(2 * Math.PI * hz * i / sr)).ToArray();

    [Fact]
    public void A_sine_peaks_at_its_frequency_with_its_amplitude()
    {
        var s = SpectrumAnalyzer.Analyze(Sine(1000, 0.5, 0.5), 48_000);
        var (f, m) = s.PeakBetween(20, 20_000);
        Assert.InRange(f, 1000 - 2 * s.BinHz, 1000 + 2 * s.BinHz);
        Assert.InRange(m, 0.45, 0.55);
    }

    [Fact]
    public void Two_partials_show_as_two_peaks_and_nothing_between()
    {
        var a = Sine(110, 0.1, 1);
        var b = Sine(330, 0.01, 1);
        var s = SpectrumAnalyzer.Analyze(a.Zip(b, (x, y) => x + y).ToArray(), 48_000);

        Assert.InRange(s.PeakBetween(100, 120).Magnitude, 0.09, 0.11);
        Assert.InRange(s.PeakBetween(320, 340).Magnitude, 0.009, 0.011);
        Assert.True(Spectrum.ToDb(s.PeakBetween(180, 260).Magnitude) < -80, "Leakage between the partials.");
    }

    [Fact]
    public void A_DC_offset_does_not_swamp_the_spectrum()
    {
        var s = SpectrumAnalyzer.Analyze(Sine(440, 0.1, 0.5).Select(v => v + 4.5).ToArray(), 48_000);
        Assert.True(s.PeakBetween(20, 20_000).Magnitude < 0.11);
        Assert.InRange(s.PeakBetween(430, 450).Magnitude, 0.09, 0.11);
    }

    [Fact]
    public void Too_few_samples_give_an_empty_spectrum() =>
        Assert.Empty(SpectrumAnalyzer.Analyze([1.0], 48_000).Magnitude);
}

public class BiasCheckTests
{
    [Theory]
    [InlineData(1.0, 4.3, 0.36, BiasState.Ok)]
    [InlineData(0.1, 9.0, 0.0, BiasState.CutOff)]
    [InlineData(0.8, 0.15, 0.1, BiasState.Saturated)]
    public void Npn_verdicts(double vb, double vc, double ve, BiasState expected) =>
        Assert.Equal(expected, BiasCheck.Judge(new NpnTransistor("Q1"), vb, vc, ve, 9).State);

    [Theory]
    [InlineData(8.3, 4.5, 9.0, BiasState.Ok)]
    [InlineData(9.0, 0.0, 9.0, BiasState.CutOff)]
    [InlineData(8.2, 8.9, 9.0, BiasState.Saturated)]
    public void Pnp_verdicts_flip_every_sign(double vb, double vc, double ve, BiasState expected) =>
        Assert.Equal(expected, BiasCheck.Judge(new PnpTransistor("Q1"), vb, vc, ve, 9).State);

    [Fact]
    public void Ok_summary_says_where_the_collector_sits()
    {
        var r = BiasCheck.Judge(new NpnTransistor("Q1"), 1.0, 4.5, 0.36, 9);
        Assert.Contains("50%", r.Summary);
        Assert.False(r.IsFlagged);
    }

    [Fact]
    public void Missing_voltages_give_unknown_not_a_crash()
    {
        var c = DemoCircuits.TransistorBoost();
        var netlist = Netlister.Build(c);
        var r = Assert.Single(BiasCheck.Analyze(c, netlist.NetOf, new Dictionary<string, double>()));
        Assert.Equal(BiasState.Unknown, r.State);
    }

    [Fact]
    public void Voltage_tags_prefer_transistor_pins_and_skip_ground()
    {
        var c = DemoCircuits.TransistorBoost();
        var netlist = Netlister.Build(c);
        var pins = BiasCheck.LabelPins(c, netlist.NetOf);
        var q1 = c.Components.OfType<NpnTransistor>().Single();

        Assert.DoesNotContain(Netlister.GroundNet, pins.Keys);
        Assert.Equal(q1.Base, pins[netlist.NetOf[q1.Base]]);
        Assert.Equal(q1.Collector, pins[netlist.NetOf[q1.Collector]]);
        Assert.Equal(q1.Emitter, pins[netlist.NetOf[q1.Emitter]]);
        Assert.Contains(Netlister.SupplyNet, pins.Keys);
        // One tag per net, ground aside.
        Assert.Equal(netlist.NetOf.Values.Distinct().Count(n => n != Netlister.GroundNet), pins.Count);
    }
}

/// <summary>Real ngspice runs: the operating point and the bias check on it.</summary>
[Collection("ngspice")]
public class BiasSimulationTests
{
    static readonly Signal Short = new([new FreqDef(440, 0.05, 0)], 0.01);

    static async Task<(Circuit Circuit, Netlist Netlist, SimResult Result)> Run(Action<Circuit>? change = null)
    {
        var c = DemoCircuits.TransistorBoost();
        change?.Invoke(c);
        var netlist = Netlister.Build(c);
        Assert.True(netlist.IsValid, string.Join("; ", netlist.Problems));
        var result = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("bias", c, Short), "out");
        return (c, netlist, result);
    }

    static T Part<T>(Circuit c, string refDes) where T : Component =>
        c.Components.OfType<T>().Single(p => p.RefDes == refDes);

    [Fact]
    public async Task The_run_reports_every_node_voltage()
    {
        var (c, netlist, r) = await Run();

        Assert.InRange(r.DcVoltages["vcc"], 8.999, 9.001);
        Assert.InRange(r.DcVoltages["out"], -0.01, 0.01);   // C2 blocks the DC, RL pulls it to 0
        foreach (var net in netlist.NetOf.Values.Distinct().Where(n => n != Netlister.GroundNet))
            Assert.True(r.DcVoltages.ContainsKey(net), $"No DC voltage for net {net}.");
        Assert.DoesNotContain(r.DcVoltages.Keys, k => k.Contains('#'));
    }

    [Fact]
    public async Task The_demo_boost_is_biased_near_half_the_supply()
    {
        var (c, netlist, r) = await Run();
        var q = Assert.Single(BiasCheck.Analyze(c, netlist.NetOf, r.DcVoltages));

        Assert.Equal(BiasState.Ok, q.State);
        Assert.InRange(q.Vb, 0.8, 1.2);      // the doc says "near 1 V"
        Assert.InRange(q.Vc, 3.0, 6.0);      // and "near 4.3 V"
        Assert.InRange(q.Vbe, 0.55, 0.75);
    }

    [Fact]
    public async Task Without_the_base_feed_resistor_the_transistor_is_cut_off()
    {
        var (c, netlist, r) = await Run(c => c.Remove(Part<Resistor>(c, "R1")));
        var q = Assert.Single(BiasCheck.Analyze(c, netlist.NetOf, r.DcVoltages));

        Assert.Equal(BiasState.CutOff, q.State);
        Assert.True(q.IsFlagged);
        Assert.InRange(q.Vc, 8.9, 9.01);    // no current, so no drop across RC
    }

    [Fact]
    public async Task A_huge_collector_resistor_saturates_the_transistor()
    {
        var (c, netlist, r) = await Run(c => Part<Resistor>(c, "RC").Value = 1e6);
        var q = Assert.Single(BiasCheck.Analyze(c, netlist.NetOf, r.DcVoltages));

        Assert.Equal(BiasState.Saturated, q.State);
        Assert.Contains("saturated", q.Summary);
    }
}
