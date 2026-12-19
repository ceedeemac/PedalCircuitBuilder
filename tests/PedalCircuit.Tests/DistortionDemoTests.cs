using PedalCircuit.Core;
using PedalCircuit.Spice;

namespace PedalCircuit.Tests;

/// <summary>The op-amp distortion demo, netlisted and run in ngspice.</summary>
[Collection("ngspice")]   // ngspice is one per process: never run these in parallel
public class DistortionDemoTests
{
    static readonly Signal Note = new([new FreqDef(220, 0.1, 0)], 0.05);

    static async Task<SimResult> Run(double drive)
    {
        var c = DemoCircuits.OpAmpDistortion(drive);
        var netlist = Netlister.Build(c);
        Assert.True(netlist.IsValid, string.Join("; ", netlist.Problems));
        return await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("distortion", c, Note), "out");
    }

    /// <summary>Peak over RMS of the second half of the output: about 1.41 for a sine, nearer 1 for a clipped wave.</summary>
    static double CrestFactor(double[] v)
    {
        var tail = v[(v.Length / 2)..];
        double mean = tail.Average();
        double rms = Math.Sqrt(tail.Average(x => (x - mean) * (x - mean)));
        double peak = tail.Max(x => Math.Abs(x - mean));
        return peak / rms;
    }

    [Fact]
    public async Task Op_amp_sits_at_half_the_supply()
    {
        var c = DemoCircuits.OpAmpDistortion();
        var netlist = Netlister.Build(c);
        var r = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("distortion", c, Note), "out");
        var u1 = c.Components.OfType<OpAmp>().Single();

        Assert.InRange(r.DcVoltages[netlist.NetOf[u1.Output]], 4.0, 5.0);
    }

    [Fact]
    public async Task More_drive_clips_harder()
    {
        var clean = await Run(0.0);
        var full = await Run(1.0);

        double cleanPeak = clean.Output[(clean.Output.Length / 2)..].Max(Math.Abs);
        double fullPeak = full.Output[(full.Output.Length / 2)..].Max(Math.Abs);

        Assert.True(CrestFactor(clean.Output) > 1.35, $"Drive 0 should stay near a sine, crest {CrestFactor(clean.Output):F2}.");
        Assert.True(CrestFactor(full.Output) < 1.2, $"Drive 1 should clip to a near square, crest {CrestFactor(full.Output):F2}.");
        Assert.InRange(fullPeak, 0.4, 0.9);   // the diodes hold it near ±0.6 V
        Assert.True(fullPeak > cleanPeak);
    }
}
