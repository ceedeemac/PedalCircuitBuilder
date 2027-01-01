using PedalCircuit.Core;
using PedalCircuit.Spice;

namespace PedalCircuit.Tests;

/// <summary>The Delay and LFO parts, netlisted and run in ngspice, and the chorus demo made from them.</summary>
[Collection("ngspice")]   // ngspice is one per process: never run these in parallel
public class DelayTests
{
    /// <summary>A delay fed straight from the input, with an LFO on MOD if a rate is given.</summary>
    static Circuit DelayOnly(double seconds, double? lfoHertz = null)
    {
        var c = new Circuit();
        var d = c.Add(new Delay("DLY1", seconds));
        var gnd = c.Add(new Ground());
        c.Connect(d.Gnd, gnd.Pin);
        if (lfoHertz is { } hz)
        {
            var lfo = c.Add(new Lfo("LFO1", hz));
            c.Connect(lfo.Out, d.Mod);
            c.Connect(lfo.Gnd, gnd.Pin);
        }
        c.InputPin = d.In;
        c.OutputPin = d.Out;
        return c;
    }

    static Task<SimResult> Run(Circuit c, Signal signal) =>
        NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("delay", c, signal), "out");

    static void AssertClose(SimResult r, Func<double, double> expected, double from, double tolerance)
    {
        double worst = r.Time.Zip(r.Output).Where(p => p.First > from).Max(p => Math.Abs(p.Second - expected(p.First)));
        Assert.True(worst < tolerance, $"The output is up to {worst} V away from what it should be.");
    }

    [Theory]
    [InlineData(440, 0.0005)]
    [InlineData(4400, 0.001)]   // 1% of the tone: the treble gets through a delay too
    public async Task Fixed_delay_repeats_the_input_later(double hz, double tolerance)
    {
        var signal = new Signal([new FreqDef(hz, 0.1, 0)], 0.1);
        // ngspice remembers INTERP from a run like this one, and the treble test fails if it still applies.
        await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("boost", DemoCircuits.TransistorBoost(), signal), "out");
        var r = await Run(DelayOnly(0.0203), signal);

        Assert.Equal(SignalSynth.SampleCount(signal), r.Output.Length);
        Assert.Equal(r.Output.Length, r.Time.Length);
        Assert.True(r.Output.Take(970).Max(Math.Abs) < 1e-6, "The delay made a sound before its time.");
        AssertClose(r, t => 0.1 * Math.Sin(2 * Math.PI * hz * (t - 0.0203)), 0.021, tolerance);
    }

    [Fact]
    public async Task Lfo_sweeps_the_delay()
    {
        var r = await Run(DelayOnly(0.008, lfoHertz: 5), new Signal([new FreqDef(440, 0.1, 0)], 0.4));

        // The LFO's 1k and MOD's 1M lose a thousandth of its 3 V.
        double Seconds(double t) => 0.008 * (1 + 0.1 * 3 / 1.001 * Math.Sin(2 * Math.PI * 5 * t));
        AssertClose(r, t => 0.1 * Math.Sin(2 * Math.PI * 440 * (t - Seconds(t))), 0.02, 0.001);
        Assert.Equal(0.0056, r.DelayRanges["VDLY1"].Shortest, 4);
        Assert.Equal(0.0104, r.DelayRanges["VDLY1"].Longest, 4);
    }

    [Fact]
    public async Task Repeats_die_away_when_some_of_the_output_goes_back_to_the_input()
    {
        var c = new Circuit();
        var d = c.Add(new Delay("DLY1", 0.05));
        var rin = c.Add(new Resistor("R1", 10e3));
        var back = c.Add(new Resistor("R2", 10e3));
        var gnd = c.Add(new Ground());
        c.ConnectAll(rin.B, back.A, d.In);
        c.Connect(back.B, d.Out);
        c.Connect(d.Gnd, gnd.Pin);
        c.InputPin = rin.A;
        c.OutputPin = d.Out;
        // A short blip: 1000 per second is gone within 10 ms.
        var r = await Run(c, new Signal([new FreqDef(1000, 0.1, 1000)], 0.24));

        double Peak(double from) => r.Time.Zip(r.Output).Where(p => p.First >= from && p.First < from + 0.045).Max(p => Math.Abs(p.Second));
        double first = Peak(0.05), second = Peak(0.1), third = Peak(0.15);
        Assert.InRange(second / first, 0.3, 0.6);
        Assert.InRange(third / second, 0.3, 0.6);
    }

    [Fact]
    public async Task Delays_dont_leak_into_the_next_run()
    {
        var signal = new Signal([new FreqDef(440, 0.1, 0)], 0.05);
        var first = await Run(DelayOnly(0.01), signal);
        await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("boost", DemoCircuits.TransistorBoost(), signal), "out");
        var again = await Run(DelayOnly(0.01), signal);
        Assert.Equal(first.Output, again.Output);
    }

    [Fact]
    public async Task Chorus_demo_moves_with_depth_and_keeps_still_without()
    {
        // The level of a steady tone wobbles as the sweep moves the dips between dry and delayed sound.
        static async Task<double> Wobble(double depth)
        {
            var c = DemoCircuits.Chorus(depth);
            var netlist = Netlister.Build(c);
            Assert.True(netlist.IsValid, string.Join("; ", netlist.Problems));
            var r = await Run(c, new Signal([new FreqDef(440, 0.1, 0)], 1.5));
            var levels = Enumerable.Range(5, 25).Select(i => r.Output[(i * 2400)..((i + 1) * 2400)].Max(Math.Abs)).ToList();
            return levels.Max() / levels.Min();
        }

        Assert.InRange(await Wobble(0), 1, 1.1);
        Assert.True(await Wobble(1) > 2);
    }

    [Fact]
    public void Mod_may_be_left_unwired_but_in_may_not()
    {
        Assert.True(Netlister.Build(DelayOnly(0.01)).IsValid);

        var c = DelayOnly(0.01);
        c.InputPin = c.OutputPin;
        Assert.Contains(Netlister.Build(c).Problems, p => p.Message == "Pin IN of DLY1 isn't connected to anything.");
    }

    [Theory]
    [InlineData(0.0001)]
    [InlineData(5)]
    [InlineData(double.NaN)]
    public void Delay_time_has_limits(double seconds) =>
        Assert.Contains("needs a delay from", Assert.Single(new Delay("DLY1", seconds).Validate()));

    [Theory]
    [InlineData(0)]
    [InlineData(440)]
    public void Lfo_rate_has_limits(double hertz) =>
        Assert.Contains("needs a rate from", Assert.Single(new Lfo("LFO1", hertz).Validate()));

    [Fact]
    public void Times_and_rates_are_saved()
    {
        var opened = DesignFile.FromJson(DesignFile.ToJson(DelayOnly(0.3, 1.7), SignalPresets.LowEString())).Circuit;
        Assert.Equal(0.3, opened.Components.OfType<Delay>().Single().Seconds);
        Assert.Equal(1.7, opened.Components.OfType<Lfo>().Single().Hertz);
    }

    [Fact]
    public async Task Described_chorus_reports_its_sweep()
    {
        var described = CircuitDescription.Parse("""
            {"parts":[{"name":"D1","kind":"Delay","value":"8ms"},{"name":"L1","kind":"LFO","value":"1Hz"},
              {"name":"DEPTH","kind":"Pot","value":"10k","turn":1},{"name":"R1","kind":"Resistor","value":"10k"},{"name":"R2","kind":"Resistor","value":"10k"}],
             "nets":[["D1.IN","R1.1"],["D1.OUT","R2.1"],["R1.2","R2.2"],["L1.OUT","DEPTH.3"],["DEPTH.W","D1.MOD"]],
             "ground":["D1.GND","L1.GND","DEPTH.1"],"input":"D1.IN","output":"R1.2"}
            """);
        Assert.Empty(described.Problems);
        var report = await CircuitTester.TestAsync(described.Circuit!, NgSpiceEngine.Instance);

        var sweep = Assert.Single(report.Delays);
        Assert.Equal("D1", sweep.Name);
        Assert.InRange(sweep.ShortestSec, 0.0055, 0.0062);
        Assert.InRange(sweep.LongestSec, 0.0098, 0.0105);
        Assert.Contains("D1 sweeps between", report.Describe());
    }
}
