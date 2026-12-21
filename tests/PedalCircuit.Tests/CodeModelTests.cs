using PedalCircuit.Core;
using PedalCircuit.Spice;

namespace PedalCircuit.Tests;

/// <summary>
/// The engine loads ngspice's XSPICE code models itself, so op-amp models with POLY sources
/// (the form most vendor macromodels use) run with no hand edits.
/// </summary>
[Collection("ngspice")]
public class CodeModelTests
{
    /// <summary>
    /// The library TL072 with its two B sources written back as the POLY sources vendor
    /// macromodels use: the same circuit, but one that needs the spice2poly code model.
    /// </summary>
    static IEnumerable<string> Tl072WithPoly()
    {
        var lines = ModelLibrary.Get("TL072").ModelLines.ToList();
        lines[0] = ".subckt TL072_POLY 1 2 3 4 5";
        int g = lines.FindIndex(l => l.StartsWith("BGND"));
        lines[g] = "EGND 99 0 POLY(2) (3,0) (4,0) 0 .5 .5";
        int f = lines.FindIndex(l => l.StartsWith("BFB"));
        var k = System.Text.RegularExpressions.Regex.Match(lines[f], @"I=([^*]+)\*I\(VB\)").Groups[1].Value;
        lines[f] = $"FB 7 99 POLY(5) VB VC VE VLP VLN 0 {k} -10E6 10E6 10E6 -10E6";
        return lines;
    }

    /// <summary>A gain-of-11 non-inverting stage on a 9 V battery, biased at 4.5 V, using the named subcircuit.</summary>
    static IEnumerable<string> GainStage(string subckt, IEnumerable<string> model) =>
    [
        "VBAT vcc 0 DC 9",
        "RA vcc ref 10k",
        "RA2 ref 0 10k",
        "CREF ref 0 10u",
        "CIN in p 1u",
        "RB p ref 1Meg",
        $"XU1 p n vcc 0 out {subckt}",
        "RF out n 100k",
        "RG n g 10k",
        "CG g 0 100u",
        .. model,
    ];

    [Fact]
    public void Spice2poly_and_analog_code_models_load()
    {
        var engine = NgSpiceEngine.Instance;
        Assert.True(engine.LoadedCodeModels.SequenceEqual(NgSpiceEngine.CodeModels),
            $"Loaded: {string.Join(", ", engine.LoadedCodeModels)}. Log:\n{engine.StartupLog}");
    }

    [Fact]
    public async Task A_model_with_poly_sources_runs_and_matches_its_b_source_version()
    {
        var signal = new Signal([new FreqDef(440, 0.05, 0)], 0.1);
        var poly = await NgSpiceEngine.Instance.RunAsync(
            DeckWriter.Build("TL072 POLY", GainStage("TL072_POLY", Tl072WithPoly()), signal), "out");
        var lib = await NgSpiceEngine.Instance.RunAsync(
            DeckWriter.Build("TL072 library", GainStage("OA_TL072", ModelLibrary.Get("TL072").ModelLines), signal), "out");

        Assert.Equal(lib.Output.Length, poly.Output.Length);
        // Past the first 20 ms the two models agree to within a millivolt.
        double worst = poly.Output.Zip(lib.Output).Skip(960).Max(p => Math.Abs(p.First - p.Second));
        Assert.True(worst < 1e-3, $"POLY and B-source TL072 differ by up to {worst * 1e3:F2} mV. Log:\n{poly.Log}");

        // And it really amplifies: about 11 times the 50 mV input.
        double swing = poly.Output.Skip(960).Max() - poly.Output.Skip(960).Min();
        Assert.InRange(swing, 0.9, 1.3);
    }
}
