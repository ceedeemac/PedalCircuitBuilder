using PedalCircuit.Core;
using PedalCircuit.Spice;

namespace PedalCircuit.Tests;

/// <summary>Reusable blocks: making one from selected parts, saving it, placing it, and opening it back up.</summary>
public class BlockTests
{
    static readonly Signal Note = new([new FreqDef(440, 0.1, 0)], 0.02);

    static Component Part(Circuit c, string refDes) => c.Components.Single(p => p.RefDes == refDes);

    /// <summary>The RC low-pass with R1 and C1 made into a block. Its ground stays outside.</summary>
    static (Circuit Circuit, Block Placed) RcAsBlock()
    {
        var c = DemoCircuits.RcLowPass();
        var plan = BlockMaker.Plan(c, [Part(c, "R1"), Part(c, "C1")]);
        var block = BlockMaker.Build("Low-pass", "4.7k and 100n", c, plan);
        return (c, BlockMaker.Replace(c, plan, block));
    }

    static IEnumerable<string> ElementLines(Netlist n) => n.Lines.Where(l => !l.StartsWith('*')).Order();

    [Fact]
    public void A_selection_gets_one_pin_per_net_that_leaves_it_and_ground_stays_inside()
    {
        var c = DemoCircuits.RcLowPass();
        var plan = BlockMaker.Plan(c, [Part(c, "R1"), Part(c, "C1")]);

        Assert.Equal(["IN", "OUT"], plan.Ports.Select(p => p.Name));
        Assert.Equal([PortSide.Left, PortSide.Right], plan.Ports.Select(p => p.Side));
        Assert.True(plan.Ports[0].IsInput);
        Assert.True(plan.Ports[1].IsOutput);
        // C1 went to the ground symbol, which isn't selected: the block gets its own ground instead of a pin.
        Assert.Single(plan.GroundPins);
        Assert.Equal("C1", plan.GroundPins[0].Owner.RefDes);
    }

    [Fact]
    public void A_pin_wired_to_the_battery_is_called_V_plus_and_sits_on_top()
    {
        var c = DemoCircuits.TransistorBoost();
        var plan = BlockMaker.Plan(c, new[] { "Q1", "RC", "RE" }.Select(n => Part(c, n)));

        var supply = Assert.Single(plan.Ports, p => p.Name == "V+");
        Assert.Equal(PortSide.Top, supply.Side);
        Assert.Contains(supply.Outside, p => p.Owner is Battery);
        Assert.Equal(3, plan.Ports.Count);   // V+, the base, the collector (RE's ground end needs no pin)
    }

    [Fact]
    public void Replacing_parts_with_their_block_writes_the_same_circuit()
    {
        var before = Netlister.Build(DemoCircuits.RcLowPass());
        var (after, placed) = RcAsBlock();

        var netlist = Netlister.Build(after);
        Assert.True(netlist.IsValid, string.Join("\n", netlist.Problems));
        Assert.Equal(["CB1_C1 out 0 100n", "RB1_R1 in out 4.7k"], ElementLines(netlist));
        Assert.Equal(["C1 out 0 100n", "R1 in out 4.7k"], ElementLines(before));
        Assert.Equal("IN", after.InputPin!.Name);
        Assert.Same(placed, after.InputPin.Owner);
        Assert.DoesNotContain(after.Components, p => p is Resistor or Capacitor);
    }

    [Fact]
    public void Unpacking_a_block_gives_back_the_parts_and_the_same_deck()
    {
        var original = DeckWriter.Build("t", DemoCircuits.RcLowPass(), Note);
        var (c, placed) = RcAsBlock();

        var parts = BlockMaker.Unpack(c, placed);

        Assert.DoesNotContain(placed, c.Components);
        Assert.Contains(parts, p => p.RefDes == "R1");
        Assert.Equal("R1", c.InputPin!.Owner.RefDes);
        Assert.Equal("C1", Part(c, "C1").RefDes);
        Assert.Equal(original, DeckWriter.Build("t", c, Note));
    }

    [Fact]
    public void Unpacking_renames_parts_whose_names_are_taken_and_follows_the_blocks_turn()
    {
        var (c, placed) = RcAsBlock();
        c.Add(new Resistor("R1", 1e3));   // now R1 is taken outside the block
        placed.Position = new GridPoint(20, 20);
        placed.Rotation = 90;
        var innerR1 = placed.Inner.Components.Single(p => p.RefDes == "R1");

        var parts = BlockMaker.Unpack(c, placed);

        var r = parts.Single(p => p is Resistor);
        Assert.Equal("R2", r.RefDes);
        Assert.Equal(new GridPoint(20, 20) + innerR1.Position.Rotate(90), r.Position);
        Assert.Equal((innerR1.Rotation + 90) % 360, r.Rotation);
    }

    [Fact]
    public void A_design_with_a_block_saves_and_reopens_to_the_same_deck()
    {
        var (c, _) = RcAsBlock();
        var deck = DeckWriter.Build("t", c, Note);

        var json = DesignFile.ToJson(c, Note);
        var back = DesignFile.FromJson(json);

        Assert.Contains("\"kind\": \"Block\"", json);
        Assert.Equal(deck, DeckWriter.Build("t", back.Circuit, back.Signal));
        var block = Assert.Single(back.Circuit.Components.OfType<Block>());
        Assert.Equal("Low-pass", block.BlockName);
        Assert.Equal("4.7k and 100n", block.Description);
    }

    [Fact]
    public void Each_placed_block_has_its_own_knobs()
    {
        var c = new Circuit();
        var gnd = c.Add(new Ground());
        var pot = c.Add(new Potentiometer("RV1", 100e3, 0.5));
        c.Connect(pot.Lug3, gnd.Pin);
        c.InputPin = pot.Lug1;
        c.OutputPin = pot.Wiper;
        var template = BlockMaker.Build("Volume", "", c, BlockMaker.Plan(c, [pot]));

        var a = template.CopyAs("B1");
        var b = template.CopyAs("B2");
        a.Knobs.Single().WiperPosition = 0.1;

        Assert.Equal(0.1, a.Knobs.Single().WiperPosition);
        Assert.Equal(0.5, b.Knobs.Single().WiperPosition);
        Assert.Equal(0.5, template.Knobs.Single().WiperPosition);
    }

    [Fact]
    public void An_unwired_block_pin_is_reported_on_the_block()
    {
        var (c, placed) = RcAsBlock();
        c.InputPin = null;
        var r = c.Add(new Resistor("R9", 1e3));
        c.InputPin = r.A;
        c.Connect(r.B, placed["OUT"]);   // OUT is wired, IN is not

        var netlist = Netlister.Build(c);

        var problem = Assert.Single(netlist.Problems);
        Assert.Equal("Pin IN of B1 isn't connected to anything.", problem.Message);
        Assert.Same(placed, Assert.Single(problem.Components));
    }

    [Fact]
    public void A_problem_inside_a_block_turns_the_block_red()
    {
        var (c, placed) = RcAsBlock();
        ((Resistor)placed.Inner.Components.Single(p => p is Resistor)).Value = 0;

        var problem = Assert.Single(Netlister.Build(c).Problems);

        Assert.Contains("B1_R1", problem.Message);
        Assert.Same(placed, Assert.Single(problem.Components));
    }

    [Fact]
    public void Blocks_inside_blocks_open_up_too()
    {
        var (c, inner) = RcAsBlock();
        var plan = BlockMaker.Plan(c, [inner]);
        var outer = BlockMaker.Replace(c, plan, BlockMaker.Build("Wrapped", "", c, plan));

        var netlist = Netlister.Build(c);

        Assert.True(netlist.IsValid, string.Join("\n", netlist.Problems));
        Assert.Equal(["CB1_B1_C1 out 0 100n", "RB1_B1_R1 in out 4.7k"], ElementLines(netlist));
        Assert.Same(outer, netlist.TopOf(netlist.Flat.Components.Single(p => p is Resistor)));
    }

    [Fact]
    public void Block_files_save_and_load_from_a_folder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "pcb-blocks-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (_, placed) = RcAsBlock();
            var path = BlockLibrary.PathFor(folder, "Low/pass: 1");
            Assert.Equal("Low_pass_ 1.block", Path.GetFileName(path));
            BlockLibrary.Save(path, placed);
            File.WriteAllText(Path.Combine(folder, "broken.block"), "{ not json");

            var problems = new List<string>();
            var entry = Assert.Single(BlockLibrary.LoadFolder(folder, problems));

            Assert.Equal("Low-pass", entry.Block.BlockName);
            Assert.Equal(["IN", "OUT"], entry.Block.Ports.Select(p => p.Name));
            Assert.Single(problems);
            Assert.StartsWith("broken.block", problems[0]);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void Block_pins_sit_on_the_grid_around_the_box()
    {
        var (_, placed) = RcAsBlock();
        Assert.Equal(new GridPoint(-(Block.MinHalfWidth + 1), 0), placed.PinOffset(placed["IN"]));
        Assert.Equal(new GridPoint(Block.MinHalfWidth + 1, 0), placed.PinOffset(placed["OUT"]));
    }
}

/// <summary>A block sounds exactly like the parts it was made from.</summary>
[Collection("ngspice")]
public class BlockSimulationTests
{
    [Fact]
    public async Task The_boost_with_its_transistor_stage_as_a_block_sounds_the_same()
    {
        var signal = new Signal([new FreqDef(440, 0.05, 0)], 0.02);
        var c = DemoCircuits.TransistorBoost();
        var plain = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("plain", c, signal), "out");

        var stage = c.Components.Where(p => p.RefDes is "Q1" or "RC" or "RE" or "R1" or "R2").ToList();
        var plan = BlockMaker.Plan(c, stage);
        BlockMaker.Replace(c, plan, BlockMaker.Build("Gain stage", "", c, plan));
        var blocked = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("block", c, signal), "out");

        Assert.Equal(plain.Output.Length, blocked.Output.Length);
        double worst = plain.Output.Zip(blocked.Output, (a, b) => Math.Abs(a - b)).Max();
        Assert.True(worst < 1e-9, $"Outputs differ by up to {worst} V.");
    }
}
