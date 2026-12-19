using PedalCircuit.Core;
using PedalCircuit.Spice;

namespace PedalCircuit.Tests;

/// <summary>Build plan step 8: saving and opening designs, undo, standard values and the part library.</summary>
public class DesignFileTests
{
    static readonly Signal Note = new([new FreqDef(82.41, 0.1, 1.5), new FreqDef(164.8, 0.05, 2, 30, 0.01)], 1.5);

    [Fact]
    public void A_saved_and_reopened_design_writes_exactly_the_same_deck()
    {
        var circuit = DemoCircuits.TransistorBoost();
        var before = DeckWriter.Build("t", circuit, Note);

        var reopened = DesignFile.FromJson(DesignFile.ToJson(circuit, Note));

        Assert.Equal(before, DeckWriter.Build("t", reopened.Circuit, reopened.Signal));
    }

    [Fact]
    public void Moved_labels_survive_a_round_trip_and_unmoved_ones_stay_default()
    {
        var circuit = DemoCircuits.TransistorBoost();
        circuit.Components[0].LabelOffset = new GridPoint(-3, 2);

        var json = DesignFile.ToJson(circuit, Note);
        var back = DesignFile.FromJson(json).Circuit;

        Assert.Equal(new GridPoint(-3, 2), back.Components[0].LabelOffset);
        Assert.All(back.Components.Skip(1), c => Assert.Null(c.LabelOffset));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"label\""));
    }

    [Fact]
    public void Positions_rotations_bends_and_marks_survive_a_round_trip()
    {
        var circuit = DemoCircuits.TransistorBoost();
        circuit.Wires[2].Bends.AddRange([new GridPoint(5, 6), new GridPoint(5, 9)]);

        var back = DesignFile.FromJson(DesignFile.ToJson(circuit, Note)).Circuit;

        Assert.Equal(circuit.Components.Select(c => (c.RefDes, c.Position, c.Rotation)),
                     back.Components.Select(c => (c.RefDes, c.Position, c.Rotation)));
        Assert.Equal([new GridPoint(5, 6), new GridPoint(5, 9)], back.Wires[2].Bends);
        Assert.Equal(circuit.InputPin!.ToString(), back.InputPin!.ToString());
        Assert.Equal(circuit.OutputPin!.ToString(), back.OutputPin!.ToString());
    }

    [Fact]
    public void The_note_survives_a_round_trip()
    {
        var back = DesignFile.FromJson(DesignFile.ToJson(new Circuit(), Note)).Signal;
        Assert.Equal(Note.NoteLengthSec, back.NoteLengthSec);
        Assert.Equal(Note.Partials, back.Partials);
    }

    [Fact]
    public void Every_palette_part_and_its_settings_survive_a_round_trip()
    {
        var c = new Circuit();
        foreach (var kind in PartCatalog.All) kind.AddTo(c, new GridPoint(1, 2));
        ((Potentiometer)c.Components.Single(p => p is Potentiometer)).WiperPosition = 0.2;
        ((OpAmp)c.Components.Single(p => p is OpAmp)).PartNumber = "JRC4558";

        var back = DesignFile.FromJson(DesignFile.ToJson(c, Note)).Circuit;

        Assert.Equal(c.Components.Select(p => p.GetType()), back.Components.Select(p => p.GetType()));
        Assert.Equal(c.Components.Select(p => p.ToSpiceLines(pin => pin.Name)).SelectMany(l => l),
                     back.Components.Select(p => p.ToSpiceLines(pin => pin.Name)).SelectMany(l => l));
    }

    [Fact]
    public void A_file_from_a_newer_version_is_refused_with_a_reason()
    {
        var json = DesignFile.ToJson(new Circuit(), Note).Replace("\"format\": 1", "\"format\": 99");
        var ex = Assert.Throws<DesignFileException>(() => DesignFile.FromJson(json));
        Assert.Contains("newer version", ex.Message);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("{\"format\":1}")]
    public void Something_that_isnt_a_design_is_refused_with_a_reason(string json) =>
        Assert.Throws<DesignFileException>(() => DesignFile.FromJson(json));

    [Fact]
    public void A_wire_to_a_pin_that_doesnt_exist_is_refused()
    {
        var json = DesignFile.ToJson(DemoCircuits.RcLowPass(), Note).Replace("\"pin\": \"gnd\"", "\"pin\": \"nope\"");
        var ex = Assert.Throws<DesignFileException>(() => DesignFile.FromJson(json));
        Assert.Contains("nope", ex.Message);
    }

    [Fact]
    public void Save_and_load_use_a_real_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pbb-test-{Guid.NewGuid():N}{DesignFile.Extension}");
        try
        {
            DesignFile.Save(path, DemoCircuits.RcLowPass(), Note);
            var back = DesignFile.Load(path);
            Assert.Equal(3, back.Circuit.Components.Count);
        }
        finally { File.Delete(path); }
    }
}

public class UndoHistoryTests
{
    [Fact]
    public void Undo_and_redo_walk_the_steps()
    {
        var h = new UndoHistory();
        h.Reset("a");
        h.Record("b");
        h.Record("c");

        Assert.Equal("b", h.Undo());
        Assert.Equal("a", h.Undo());
        Assert.Null(h.Undo());
        Assert.Equal("b", h.Redo());
        Assert.Equal("c", h.Redo());
        Assert.Null(h.Redo());
    }

    [Fact]
    public void A_new_edit_after_undo_drops_the_redo_steps()
    {
        var h = new UndoHistory();
        h.Reset("a");
        h.Record("b");
        h.Undo();
        h.Record("x");

        Assert.False(h.CanRedo);
        Assert.Equal("a", h.Undo());
    }

    [Fact]
    public void Recording_the_same_state_twice_is_one_step()
    {
        var h = new UndoHistory();
        h.Reset("a");
        Assert.True(h.Record("b"));
        Assert.False(h.Record("b"));
        Assert.Equal("a", h.Undo());
        Assert.False(h.CanUndo);
    }

    [Fact]
    public void The_oldest_steps_go_past_the_limit()
    {
        var h = new UndoHistory(limit: 3);
        h.Reset("1");
        foreach (var s in new[] { "2", "3", "4", "5" }) h.Record(s);
        Assert.Equal("4", h.Undo());
        Assert.Equal("3", h.Undo());
        Assert.False(h.CanUndo);
    }
}

public class PreferredValuesTests
{
    [Fact]
    public void A_sweep_around_10k_runs_from_1k_to_100k_in_E12_steps()
    {
        var sweep = PreferredValues.SweepAround(10e3);
        Assert.Equal(1e3, sweep[0]);
        Assert.Equal(100e3, sweep[^1]);
        Assert.Equal(25, sweep.Count);   // 12 per decade, two decades, plus the end
        Assert.Contains(4.7e3, sweep);
        Assert.Contains(47e3, sweep);
    }

    [Fact]
    public void A_value_that_isnt_standard_is_kept_in_the_sweep_so_the_slider_starts_there()
    {
        var sweep = PreferredValues.SweepAround(4.3e3);
        Assert.Contains(4.3e3, sweep);
        Assert.Equal(4.3e3, sweep[PreferredValues.IndexOf(sweep, 4.3e3)]);
        Assert.Equal(sweep.Order(), sweep);
    }

    [Fact]
    public void Small_capacitor_values_come_out_exact()
    {
        var sweep = PreferredValues.SweepAround(100e-9);
        Assert.Contains(47e-9, sweep);
        Assert.Contains(220e-9, sweep);
    }
}

public class PartLibraryTests
{
    [Fact]
    public void The_library_folder_holds_every_part_number()
    {
        var numbers = ModelLibrary.All.Select(m => m.PartNumber).ToHashSet();
        foreach (var n in new[] { "1N4148", "1N914", "1N34A", "Red LED", "2N3904", "2N5088", "2N2222", "2N3906", "J201", "TL072", "JRC4558" })
            Assert.Contains(n, numbers);
    }

    [Fact]
    public void Deck_names_have_no_spaces_or_leading_digits()
    {
        Assert.Equal("DRed_LED", ModelLibrary.Get("Red LED").SpiceName);
        Assert.Equal("Q2N3904", ModelLibrary.Get("2N3904").SpiceName);
        Assert.Equal("OA_TL072", ModelLibrary.Get("TL072").SpiceName);
    }

    [Fact]
    public void An_op_amp_writes_a_whole_subcircuit()
    {
        var lines = ModelLibrary.Get("TL072").ModelLines.ToList();
        Assert.Equal(".subckt OA_TL072 1 2 3 4 5", lines[0]);
        Assert.Equal(".ends", lines[^1]);
    }

    [Theory]
    [InlineData("{\"kind\":\"Npn\",\"model\":\"IS=1f\"}", "partNumber")]
    [InlineData("{\"partNumber\":\"X1\",\"model\":\"IS=1f\"}", "kind")]
    [InlineData("{\"partNumber\":\"X1\",\"kind\":\"Npn\"}", "model")]
    [InlineData("{\"partNumber\":\"X1\",\"kind\":\"OpAmp\"}", "subcircuit")]
    [InlineData("{ not json", "x.json")]
    public void A_broken_part_file_says_which_file_and_what_is_missing(string json, string expected)
    {
        var ex = Assert.Throws<InvalidDataException>(() => ModelLibrary.Parse(json, "x.json"));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void An_op_amp_input_with_only_a_capacitor_has_no_DC_path()
    {
        var c = new Circuit();
        var gnd = c.Add(new Ground());
        var r1 = c.Add(new Resistor("R1", 1e3));
        var u = OpAmpCircuits.NonInverting(c, r1, gnd, "TL072", gain: 2);
        c.InputPin = r1.A;
        c.Remove(c.Components.Single(p => p.RefDes == "RB"));   // the + input's bias resistor

        var netlist = Netlister.Build(c);

        Assert.Contains(netlist.Problems, p => p.Message.Contains("no DC path") && p.Components.Contains(u));
    }

    [Fact]
    public void An_op_amp_writes_its_pins_in_subcircuit_order()
    {
        var u = new OpAmp("U1", "TL072");
        var line = u.ToSpiceLines(p => p.Name switch { "+" => "p", "-" => "m", "V+" => "vcc", "V-" => "0", _ => "o" }).Single();
        Assert.Equal("XU1 p m vcc 0 o OA_TL072", line);
    }
}

[Collection("ngspice")]
public class OpAmpSimulationTests
{
    /// <summary>A gain-of-11 stage really amplifies 11 times, so the subcircuit and its pin order are right.</summary>
    [Theory]
    [InlineData("TL072")]
    [InlineData("JRC4558")]
    public async Task A_non_inverting_stage_has_the_gain_its_resistors_set(string partNumber)
    {
        var c = new Circuit();
        var gnd = c.Add(new Ground());
        var r1 = c.Add(new Resistor("R1", 100));
        c.InputPin = r1.A;
        OpAmpCircuits.NonInverting(c, r1, gnd, partNumber, gain: 11);

        var signal = new Signal([new FreqDef(1000, 0.1, 0)], 0.05);
        var r = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build(partNumber, c, signal), "out");

        // The last 20 ms, after the coupling capacitors have settled.
        var tail = r.Output[^960..];
        double mean = tail.Average();
        double peak = tail.Max(v => Math.Abs(v - mean));
        Assert.InRange(mean, 4.0, 5.0);           // biased near half the battery
        Assert.InRange(peak / 0.1, 10.0, 11.5);    // gain of 11, less a little for R1 and the input capacitor
    }
}
