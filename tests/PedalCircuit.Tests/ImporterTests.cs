using PedalCircuit.Core;
using PedalCircuit.Spice;

namespace PedalCircuit.Tests;

/// <summary>Reading SPICE model files, written the ways vendors and simulators write them.</summary>
public class SpiceModelParserTests
{
    [Fact]
    public void A_pspice_style_model_with_a_comment_header_and_continuation_lines_is_read()
    {
        var text = """
            **************************************
            * Some vendor's header
            **************************************
            .MODEL Q2N9999 npn
            +IS=1.2e-14 BF=300 NF=1 VAF=100
            * a comment in the middle of the parameters
            +CJE=4p CJC=3p   ; trailing comment
            """;
        var m = Assert.Single(SpiceModelParser.Parse(text).Models);
        Assert.Equal("Q2N9999", m.Name);
        Assert.Equal(ModelKind.Npn, m.Kind);
        Assert.Equal("IS=1.2e-14 BF=300 NF=1 VAF=100 CJE=4p CJC=3p", m.Parameters);
        Assert.True(m.CanImport);
    }

    [Fact]
    public void Ltspice_part_picker_parameters_are_left_out()
    {
        var m = Assert.Single(SpiceModelParser.Parse(
            ".model 1N9999 D(Is=2.5n Rs=.5 N=1.7 Cjo=4p Iave=200m Vpk=75 mfg=Somebody type=silicon)").Models);
        Assert.Equal(ModelKind.Diode, m.Kind);
        Assert.Equal("Is=2.5n Rs=.5 N=1.7 Cjo=4p", m.Parameters);
    }

    [Fact]
    public void Spaces_around_equals_signs_are_joined()
    {
        var m = Assert.Single(SpiceModelParser.Parse(".model JX NJF (VTO = -2 BETA = 1m)").Models);
        Assert.Equal(ModelKind.Njf, m.Kind);
        Assert.Equal("VTO=-2 BETA=1m", m.Parameters);
    }

    [Fact]
    public void Every_model_in_a_file_is_found_and_unsupported_ones_say_why()
    {
        var r = SpiceModelParser.Parse("""
            .model DA D(IS=1n)
            .model QB PNP(IS=1f BF=100)
            .model MC NMOS(VTO=2)
            .model JD PJF(VTO=-1.5)
            """);
        Assert.Equal(["DA", "QB", "MC", "JD"], r.Models.Select(m => m.Name));
        Assert.Equal([ModelKind.Diode, ModelKind.Pnp, (ModelKind?)null, ModelKind.Pjf], r.Models.Select(m => m.Kind));
        Assert.Contains("NMOS", r.Models[2].Problem);
    }

    [Fact]
    public void An_op_amp_subcircuit_keeps_its_pins_and_body()
    {
        var r = SpiceModelParser.Parse("""
            * connections: non-inverting input, inverting input, V+, V-, output
            .SUBCKT AMP1 1 2 3 4 5
            R1 1 2 1Meg
            E1 5 0 1 2 1e5
            .model DX D(IS=1f)
            .ENDS
            """);
        var m = Assert.Single(r.Models.Where(x => x.IsSubcircuit));
        Assert.Equal("AMP1", m.Name);
        Assert.Equal(ModelKind.OpAmp, m.Kind);
        Assert.Equal(["1", "2", "3", "4", "5"], m.SubcircuitPins);
        Assert.Equal(3, m.SubcircuitBody.Count);
    }

    [Fact]
    public void A_subcircuit_carries_the_models_it_uses_from_elsewhere_in_the_file()
    {
        var r = SpiceModelParser.Parse("""
            .model QIN NPN(IS=1f BF=200)
            .subckt AMP2 1 2 3 4 5
            Q1 6 1 7 QIN
            R1 5 0 1k
            .ends
            """);
        var m = r.Models.Single(x => x.IsSubcircuit);
        Assert.Equal(".model QIN NPN(IS=1f BF=200)", m.SubcircuitBody[0]);
    }

    [Theory]
    [InlineData(".subckt D1N9 1 2\nD1 1 2 DX\n.model DX D\n.ends", "2 pins")]
    [InlineData(".subckt AMP 1 2 3 4 5 PARAMS: GAIN=10\nR1 1 2 1k\n.ends", "parameters")]
    [InlineData(".subckt AMP 1 2 3 4 5\nR1 1 2 1k\n", ".ends")]
    public void Subcircuits_the_app_cant_use_say_why(string text, string expected)
    {
        var m = Assert.Single(SpiceModelParser.Parse(text).Models);
        Assert.False(m.CanImport);
        Assert.Contains(expected, m.Problem);
    }

    [Fact]
    public void Include_lines_are_reported_not_followed()
    {
        var r = SpiceModelParser.Parse(".include other.lib\n.model DA D(IS=1n)");
        Assert.Contains(r.Notes, n => n.Contains("other.lib"));
        Assert.Single(r.Models);
    }

    [Fact]
    public void A_file_with_no_models_says_so()
    {
        var r = SpiceModelParser.Parse("* just a comment\nR1 1 0 1k");
        Assert.Empty(r.Models);
        Assert.Contains(r.Notes, n => n.Contains("No .model"));
    }

    [Theory]
    [InlineData("1 2 3 4 5", new[] { 0, 1, 2, 3, 4 })]
    [InlineData("OUT IN- IN+ VEE VCC", new[] { 2, 1, 4, 3, 0 })]
    [InlineData("+IN -IN V+ V- OUT NULL1 NULL2", new[] { 0, 1, 2, 3, 4 })]
    [InlineData("INP INN VDD VSS VOUT", new[] { 0, 1, 2, 3, 4 })]
    public void Op_amp_pins_are_guessed_from_their_names(string pins, int[] expected) =>
        Assert.Equal(expected, SpiceModelParser.GuessOpAmpPins(pins.Split(' ')));

    [Fact]
    public void The_wrapper_nests_the_vendor_subcircuit_and_ties_off_spare_pins()
    {
        var m = SpiceModelParser.Parse(".subckt AMP +IN -IN V+ V- OUT COMP\nR1 +IN -IN 1Meg\n.ends").Models.Single();
        var lines = SpiceModelParser.OpAmpWrapper(m, [0, 1, 2, 3, 4]);
        Assert.Equal(".subckt VENDOR +IN -IN V+ V- OUT COMP", lines[0]);
        Assert.Contains("RNC6 nc6 0 1G", lines);
        Assert.Equal("XVENDOR 1 2 3 4 5 nc6 VENDOR", lines[^1]);
    }
}

/// <summary>Imported parts saved to a folder, read back, and run in ngspice.</summary>
[Collection("ngspice")]
public class ModelImporterTests
{
    /// <summary>The library NE5532 as a vendor might publish it: named pins in another order.</summary>
    static string Ne5532AsVendorFile()
    {
        var body = ModelLibrary.Get("NE5532").Subcircuit!;
        // Library pins are 1=in+ 2=in- 3=V+ 4=V- 5=out; publish them as OUT V- IN+ IN- V+.
        return string.Join("\n", ["* vendor file", ".SUBCKT NE5532_V 5 4 1 2 3", .. body, ".ENDS"]);
    }

    [Fact]
    public async Task An_imported_op_amp_with_its_pins_mapped_sounds_like_the_original()
    {
        var found = SpiceModelParser.Parse(Ne5532AsVendorFile()).Models.Single();
        // Pins are named 5 4 1 2 3, so the guess falls back on position: map them by hand.
        int[] map = [2, 3, 4, 1, 0];
        var def = ModelImporter.ToDefinition(found, "NE5532-test", "", "ne5532.lib", map);
        var signal = new Signal([new FreqDef(440, 0.05, 0)], 0.05);

        var imported = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("imported", ModelImporter.TestDeck(def), signal), "out");
        var original = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("original", ModelImporter.TestDeck(ModelLibrary.Get("NE5532")), signal), "out");

        double worst = imported.Output.Zip(original.Output).Max(p => Math.Abs(p.First - p.Second));
        Assert.True(worst < 1e-6, $"Imported and built-in NE5532 differ by up to {worst} V. Log:\n{imported.Log}");
    }

    [Theory]
    [InlineData(".model D1N9 D(IS=2.5n N=1.75 RS=0.5)")]
    [InlineData(".model Q9 NPN(IS=10f BF=300 VAF=100)")]
    [InlineData(".model Q10 PNP(IS=10f BF=150 VAF=60)")]
    [InlineData(".model J9 NJF(VTO=-1.5 BETA=1m)")]
    [InlineData(".model J10 PJF(VTO=-1.8 BETA=0.5m)")]
    public async Task Every_kind_of_imported_model_runs_in_its_test_circuit(string text)
    {
        var def = ModelImporter.ToDefinition(SpiceModelParser.Parse(text).Models.Single(), "X-test", "", "x.lib");
        var r = await NgSpiceEngine.Instance.RunAsync(
            DeckWriter.Build("test", ModelImporter.TestDeck(def), new Signal([new FreqDef(440, 0.1, 0)], 0.01)), "out");
        Assert.All(r.Output, v => Assert.True(double.IsFinite(v)));
    }

    [Fact]
    public void A_saved_part_loads_from_the_user_folder_and_a_built_in_number_is_refused()
    {
        var folder = Path.Combine(Path.GetTempPath(), "pcb-parts-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.NotNull(ModelImporter.CheckPartNumber("2N3904"));
            Assert.NotNull(ModelImporter.CheckPartNumber("  "));

            var def = ModelImporter.ToDefinition(
                SpiceModelParser.Parse(".model QZ NPN(IS=10f BF=321)").Models.Single(), "BC9999", "My transistor", "my.lib");
            ModelImporter.Save(def, folder);

            ModelLibrary.UserFolder = folder;
            var back = ModelLibrary.Get("BC9999");
            Assert.Equal("IS=10f BF=321", back.Parameters);
            Assert.Equal("My transistor", back.Description);
            Assert.Contains("my.lib", back.Source);
            Assert.True(ModelLibrary.IsUserPart("BC9999"));
            Assert.False(ModelLibrary.IsUserPart("2N3904"));
            Assert.Null(ModelImporter.CheckPartNumber("BC9999"));   // an imported part may be replaced
        }
        finally
        {
            ModelLibrary.UserFolder = null;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void A_broken_file_in_the_user_folder_is_reported_not_fatal()
    {
        var folder = Path.Combine(Path.GetTempPath(), "pcb-parts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "bad.json"), "{ not json");
            File.WriteAllText(Path.Combine(folder, "dup.json"), """{"partNumber":"2N3904","kind":"Npn","model":"IS=1f"}""");
            ModelLibrary.UserFolder = folder;
            Assert.True(ModelLibrary.TryGet("2N3904", out var q));
            Assert.DoesNotContain("IS=1f", q.Parameters);
            Assert.Equal(2, ModelLibrary.UserProblems.Count);
        }
        finally
        {
            ModelLibrary.UserFolder = null;
            Directory.Delete(folder, true);
        }
    }
}
