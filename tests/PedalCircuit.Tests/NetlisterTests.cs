using PedalCircuit.Core;

namespace PedalCircuit.Tests;

public class NetlisterTests
{
    static string Q2N3904 => ModelLibrary.Get("2N3904").ModelLine;

    [Fact]
    public void Rc_low_pass_netlists_like_the_hand_written_deck()
    {
        var netlist = Netlister.Build(DemoCircuits.RcLowPass());

        Assert.True(netlist.IsValid, string.Join("\n", netlist.Problems));
        Assert.Equal(ReferenceDecks.RcLowPass(), netlist.Lines);
    }

    [Fact]
    public void Transistor_boost_names_nets_and_appends_its_model_once()
    {
        var netlist = Netlister.Build(DemoCircuits.TransistorBoost());

        Assert.True(netlist.IsValid, string.Join("\n", netlist.Problems));
        Assert.Equal(
        [
            "VBAT vcc 0 DC 9",
            "C1 in n1 100n",
            "R1 vcc n1 390k",
            "R2 n1 0 47k",
            "Q1 n2 n1 n3 Q2N3904",
            "RC vcc n2 10k",
            "RE n3 0 680",
            "C2 n2 out 1u",
            "RL out 0 100k",
            Q2N3904,
        ], netlist.Lines);
    }

    [Fact]
    public void Library_2N3904_matches_the_reference_deck_model()
    {
        Assert.Equal(ReferenceDecks.TransistorBoost().Last(), Q2N3904);
    }

    [Fact]
    public void Net_map_gives_every_pin_its_net()
    {
        var c = DemoCircuits.TransistorBoost();
        var netlist = Netlister.Build(c);
        var q1 = c.Components.OfType<NpnTransistor>().Single();
        var bat = c.Components.OfType<Battery>().Single();

        Assert.Equal("n1", netlist.NetOf[q1.Base]);
        Assert.Equal("vcc", netlist.NetOf[bat.Plus]);
        Assert.Equal("0", netlist.NetOf[bat.Minus]);
        Assert.Equal("in", netlist.NetOf[c.InputPin!]);
        Assert.Equal("out", netlist.NetOf[c.OutputPin!]);
    }

    [Fact]
    public void Deck_writer_builds_a_whole_deck_from_a_circuit()
    {
        var deck = DeckWriter.Build("RC", DemoCircuits.RcLowPass(), new Signal([new FreqDef(440, 0.1, 0)], 0.5));
        var lines = deck.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(
        [
            "* Pedal Circuit Builder: RC",
            "V1 in 0 SIN(0 0.1 440 0 0 0)",
            "R1 in out 4.7k",
            "C1 out 0 100n",
            ".options INTERP",
            ".tran 2.08333E-05 0.5",
            ".end",
        ], lines);
    }

    [Fact]
    public void Deck_writer_refuses_a_circuit_with_problems()
    {
        var c = DemoCircuits.RcLowPass();
        c.OutputPin = null;

        var ex = Assert.Throws<NetlistException>(() => DeckWriter.Build("RC", c, new Signal([new FreqDef(440, 0.1, 0)])));
        Assert.Contains("output", Assert.Single(ex.Problems).Message);
    }

    [Fact]
    public void Potentiometer_writes_two_resistors_split_at_the_wiper()
    {
        var c = new Circuit();
        var pot = c.Add(new Potentiometer("VOL", 100e3, 0.25));
        var gnd = c.Add(new Ground());
        c.Connect(pot.Lug3, gnd.Pin);
        c.InputPin = pot.Lug1;
        c.OutputPin = pot.Wiper;

        var netlist = Netlister.Build(c);

        Assert.True(netlist.IsValid, string.Join("\n", netlist.Problems));
        Assert.Equal(["RVOLa in out 25k", "RVOLb out 0 75k"], netlist.Lines);
    }

    [Fact]
    public void Potentiometer_turned_to_the_end_keeps_a_tiny_resistance()
    {
        var pot = new Potentiometer("RV1", 10e3, 0);
        var lines = pot.ToSpiceLines(p => p.Name).ToArray();
        Assert.Equal("RV1a 1 W 1m", lines[0]);
        Assert.Equal("RV1b W 3 10k", lines[1]);
    }

    [Fact]
    public void Diode_and_pnp_use_their_library_models()
    {
        var c = new Circuit();
        var bat = c.Add(new Battery());
        var r1 = c.Add(new Resistor("R1", 1e3));
        var d1 = c.Add(new Diode("D1", "1N34A"));
        var d2 = c.Add(new Diode("D2", "1n34a"));    // same model, different case: written once
        var q1 = c.Add(new PnpTransistor("Q1"));
        var gnd = c.Add(new Ground());
        c.ConnectAll(r1.B, d1.Anode, d2.Anode, q1.Base);
        c.ConnectAll(gnd.Pin, d1.Cathode, d2.Cathode, q1.Collector, bat.Minus);
        c.Connect(q1.Emitter, bat.Plus);
        c.InputPin = r1.A;
        c.OutputPin = r1.B;

        var netlist = Netlister.Build(c);

        Assert.True(netlist.IsValid, string.Join("\n", netlist.Problems));
        Assert.Contains("D1 out 0 D1N34A", netlist.Lines);
        Assert.Contains("Q1 0 out vcc Q2N3906", netlist.Lines);
        Assert.Single(netlist.Lines, l => l.StartsWith(".model D1N34A D("));
        Assert.Single(netlist.Lines, l => l.StartsWith(".model Q2N3906 PNP("));
    }

    // ----- Problems the netlister catches before ngspice sees the deck -----

    static IReadOnlyList<NetlistProblem> ProblemsOf(Circuit c) => Netlister.Build(c).Problems;

    [Fact]
    public void Empty_circuit()
    {
        Assert.Contains("empty", Assert.Single(ProblemsOf(new Circuit())).Message);
    }

    [Fact]
    public void Missing_ground()
    {
        var c = DemoCircuits.RcLowPass();
        c.Components.RemoveAll(x => x is Ground);
        c.Wires.RemoveAll(w => w.To.Owner is Ground);

        var problems = ProblemsOf(c);
        Assert.Contains(problems, p => p.Message.StartsWith("Add a ground part"));
    }

    [Fact]
    public void Ground_part_with_nothing_wired_to_it()
    {
        var c = DemoCircuits.RcLowPass();
        c.Wires.RemoveAll(w => w.To.Owner is Ground);

        var problems = ProblemsOf(c);
        Assert.Contains(problems, p => p.Message == "Nothing is wired to ground.");
        Assert.Contains(problems, p => p.Message == "Pin 2 of C1 isn't connected to anything.");
    }

    [Fact]
    public void Input_and_output_not_marked()
    {
        var c = DemoCircuits.RcLowPass();
        c.InputPin = null;
        c.OutputPin = null;

        var problems = ProblemsOf(c);
        Assert.Contains(problems, p => p.Message.StartsWith("Mark a pin as the input"));
        Assert.Contains(problems, p => p.Message.StartsWith("Mark a pin as the output"));
    }

    [Fact]
    public void Input_wired_to_ground()
    {
        var c = DemoCircuits.RcLowPass();
        var gnd = c.Components.OfType<Ground>().Single();
        c.Connect(c.InputPin!, gnd.Pin);

        Assert.Contains(ProblemsOf(c), p => p.Message.StartsWith("The input is wired straight to ground"));
    }

    [Fact]
    public void Input_and_output_on_the_same_net()
    {
        var c = DemoCircuits.RcLowPass();
        c.Connect(c.InputPin!, c.OutputPin!);

        Assert.Contains(ProblemsOf(c), p => p.Message.StartsWith("The input and output are on the same net"));
    }

    [Fact]
    public void Two_parts_with_the_same_name()
    {
        var c = DemoCircuits.TransistorBoost();
        c.Components.OfType<Resistor>().First(r => r.RefDes == "R2").RefDes = "r1";

        var problem = Assert.Single(ProblemsOf(c));
        Assert.StartsWith("2 parts are named", problem.Message);
        Assert.Equal(2, problem.Components.Count);
    }

    [Fact]
    public void Several_ground_parts_are_one_net_and_may_share_a_name()
    {
        var c = DemoCircuits.RcLowPass();
        var r2 = c.Add(new Resistor("R2", 1e3));
        var gnd2 = c.Add(new Ground());
        c.Connect(c.OutputPin!, r2.A);
        c.Connect(r2.B, gnd2.Pin);

        var netlist = Netlister.Build(c);
        Assert.True(netlist.IsValid, string.Join("\n", netlist.Problems));
        Assert.Contains("R2 out 0 1k", netlist.Lines);
    }

    [Fact]
    public void Unconnected_pin()
    {
        var c = DemoCircuits.TransistorBoost();
        c.Wires.RemoveAll(w => w.To == c.Components.OfType<Resistor>().Single(r => r.RefDes == "RL").B);

        var problem = Assert.Single(ProblemsOf(c));
        Assert.Equal("Pin 2 of RL isn't connected to anything.", problem.Message);
    }

    [Fact]
    public void Node_joined_only_by_capacitors_has_no_dc_path()
    {
        // Input -> C1 -> C2 -> ground: the node between the caps floats at DC.
        var c = new Circuit();
        var c1 = c.Add(new Capacitor("C1", 100e-9));
        var c2 = c.Add(new Capacitor("C2", 100e-9));
        var gnd = c.Add(new Ground());
        c.Connect(c1.B, c2.A);
        c.Connect(c2.B, gnd.Pin);
        c.InputPin = c1.A;
        c.OutputPin = c1.B;

        var problem = Assert.Single(ProblemsOf(c));
        Assert.StartsWith("The output has no DC path to ground", problem.Message);
        Assert.Equal(["C1", "C2"], problem.Components.Select(x => x.RefDes));
    }

    [Fact]
    public void Output_on_a_lone_capacitor_pin_has_no_dc_path()
    {
        var c = DemoCircuits.TransistorBoost();
        var rl = c.Components.OfType<Resistor>().Single(r => r.RefDes == "RL");
        c.Components.Remove(rl);
        c.Wires.RemoveAll(w => w.From.Owner == rl || w.To.Owner == rl);

        Assert.StartsWith("The output has no DC path to ground", Assert.Single(ProblemsOf(c)).Message);
    }

    [Fact]
    public void Shorted_battery()
    {
        var c = DemoCircuits.TransistorBoost();
        var bat = c.Components.OfType<Battery>().Single();
        c.Connect(bat.Plus, bat.Minus);

        Assert.Contains(ProblemsOf(c), p => p.Message.StartsWith("BAT is shorted"));
    }

    [Fact]
    public void Input_wired_to_the_battery()
    {
        var c = DemoCircuits.TransistorBoost();
        c.Connect(c.InputPin!, c.Components.OfType<Battery>().Single().Plus);

        Assert.Contains(ProblemsOf(c), p => p.Message.StartsWith("The input is wired to the + of BAT"));
    }

    [Fact]
    public void Zero_value_and_unknown_or_wrong_models()
    {
        var c = DemoCircuits.TransistorBoost();
        c.Components.OfType<Resistor>().First().Value = 0;
        var q1 = c.Components.OfType<NpnTransistor>().Single();

        q1.PartNumber = "BC549";
        Assert.Contains(ProblemsOf(c), p => p.Message == "Q1 uses BC549, which isn't in the part library.");

        q1.PartNumber = "2N3906";
        var problems = ProblemsOf(c);
        Assert.Contains(problems, p => p.Message == "Q1 needs a NPN transistor model, but 2N3906 is a PNP transistor.");
        Assert.Contains(problems, p => p.Message.StartsWith("R1 needs a value above zero"));
    }

    [Fact]
    public void Wire_to_a_part_that_is_not_in_the_circuit()
    {
        var c = DemoCircuits.RcLowPass();
        var stray = new Resistor("R9", 1e3);
        c.Connect(c.OutputPin!, stray.A);

        var problem = Assert.Single(ProblemsOf(c));
        Assert.Equal("A wire goes to R9, which isn't in the circuit.", problem.Message);
    }

    [Fact]
    public void Rotation_must_be_a_right_angle()
    {
        var r = new Resistor("R1", 1e3) { Rotation = 270 };
        Assert.Equal(270, r.Rotation);
        Assert.Throws<ArgumentOutOfRangeException>(() => r.Rotation = 45);
    }
}
