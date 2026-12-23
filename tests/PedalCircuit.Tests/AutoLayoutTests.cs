using PedalCircuit.Core;

namespace PedalCircuit.Tests;

public class AutoLayoutTests
{
    static readonly Signal Note = new([new FreqDef(220, 0.1, 0, 0, 0)], 0.1);

    public static TheoryData<string> Circuits => ["boost", "distortion", "rc", "fuzz", "overdrive", "block"];

    static Circuit Make(string name) => name switch
    {
        "boost" => DemoCircuits.TransistorBoost(),
        "distortion" => DemoCircuits.OpAmpDistortion(),
        "rc" => DemoCircuits.RcLowPass(),
        "fuzz" => CircuitDescription.Parse(DescribedCircuits.Fuzz).Circuit!,
        "overdrive" => CircuitDescription.Parse(DescribedCircuits.Overdrive).Circuit!,
        _ => BoostWithBlock(),
    };

    /// <summary>The boost demo with its transistor stage gathered into a block.</summary>
    static Circuit BoostWithBlock()
    {
        var c = DemoCircuits.TransistorBoost();
        var plan = BlockMaker.Plan(c, c.Components.Where(p => p.RefDes is "R1" or "R2" or "Q1" or "RC" or "RE").ToList());
        var block = BlockMaker.Build("Stage", "", c, plan);
        var outer = new Circuit();
        var bat = outer.Add(new Battery());
        var c1 = outer.Add(new Capacitor("C1", 1e-7));
        var b = outer.Add(block.CopyAs("B1"));
        var c2 = outer.Add(new Capacitor("C2", 1e-6));
        var rl = outer.Add(new Resistor("RL", 1e5));
        var gnd = outer.Add(new Ground());
        // Whatever the ports are called, wire them to something: this is about the drawing.
        var ends = new[] { bat.Plus, c1.B, c2.A };
        for (int i = 0; i < b.Pins.Count; i++) outer.Connect(b.Pins[i], ends[i % ends.Length]);
        outer.Connect(c2.B, rl.A);
        outer.ConnectAll(gnd.Pin, bat.Minus, rl.B);
        outer.InputPin = c1.A;
        outer.OutputPin = c2.B;
        return outer;
    }

    [Theory]
    [MemberData(nameof(Circuits))]
    public void Arranging_does_not_change_the_circuit(string name)
    {
        var before = Make(name);
        var after = AutoLayout.Arrange(before);
        Assert.Equal(DeckWriter.Build("t", before, Note), DeckWriter.Build("t", after, Note));
    }

    [Theory]
    [MemberData(nameof(Circuits))]
    public void Parts_do_not_sit_on_each_other(string name)
    {
        var parts = AutoLayout.Arrange(Make(name)).Components;
        var pins = parts.SelectMany(p => p.Pins).Select(p => (Pin: p, At: p.Owner.PinLocation(p))).ToList();
        foreach (var part in parts)
            foreach (var other in parts.Where(o => o != part))
            {
                Assert.NotEqual(part.Position, other.Position);
                Assert.DoesNotContain(pins, p => p.Pin.Owner == other && p.At == part.Position);
            }
    }

    /// <summary>Two nets may only cross squarely: never share a stretch, a corner or an end, or they'd look joined.</summary>
    [Theory]
    [MemberData(nameof(Circuits))]
    public void Different_nets_never_look_joined(string name)
    {
        var circuit = AutoLayout.Arrange(Make(name));
        var netOf = Netlister.Build(circuit).NetOf;
        // Ground symbols are one net but separate drawings, so tell those apart by symbol.
        string NetOf(Wire w) => w.From.Owner is Ground g ? "gnd" + g.Position : w.To.Owner is Ground h ? "gnd" + h.Position : netOf[w.From];

        var stretches = new Dictionary<(GridPoint, GridPoint), string>();
        var corners = new Dictionary<GridPoint, string>();
        var passes = new List<(GridPoint At, string Net)>();
        foreach (var wire in circuit.Wires)
        {
            var net = NetOf(wire);
            var path = WireRoute.Corners(WireRoute.Points(wire));
            foreach (var p in path) { Assert.Equal(net, corners.GetValueOrDefault(p, net)); corners[p] = net; }
            for (int i = 1; i < path.Count; i++)
            {
                var step = new GridPoint(Math.Sign(path[i].X - path[i - 1].X), Math.Sign(path[i].Y - path[i - 1].Y));
                for (var p = path[i - 1]; p != path[i]; p += step)
                {
                    var q = p + step;
                    var key = (p.X, p.Y).CompareTo((q.X, q.Y)) < 0 ? (p, q) : (q, p);
                    Assert.Equal(net, stretches.GetValueOrDefault(key, net));
                    stretches[key] = net;
                    passes.Add((p, net));
                }
            }
        }
        foreach (var (at, net) in passes) Assert.Equal(net, corners.GetValueOrDefault(at, net));
        foreach (var pin in circuit.Components.SelectMany(c => c.Pins))
            Assert.DoesNotContain(passes, p => p.At == pin.Owner.PinLocation(pin)
                && !circuit.Wires.Any(w => NetOf(w) == p.Net && (w.From == pin || w.To == pin)));
    }

    [Fact]
    public void The_same_circuit_always_gives_the_same_drawing() =>
        Assert.Equal(DesignFile.ToJson(AutoLayout.Arrange(Make("fuzz")), Note), DesignFile.ToJson(AutoLayout.Arrange(Make("fuzz")), Note));

    [Fact]
    public void Signal_runs_left_to_right_and_the_battery_rail_is_on_top()
    {
        var c = AutoLayout.Arrange(DemoCircuits.TransistorBoost());
        Assert.True(c.InputPin!.Owner.PinLocation(c.InputPin).X < c.OutputPin!.Owner.PinLocation(c.OutputPin).X);
        var q1 = c.Components.Single(p => p.RefDes == "Q1");
        Assert.True(c.Components.Single(p => p.RefDes == "RC").Position.Y < q1.Position.Y);
        Assert.True(c.Components.Single(p => p.RefDes == "RE").Position.Y > q1.Position.Y);
    }

    [Fact]
    public void Unfinished_circuits_can_be_arranged_too()
    {
        Assert.Empty(AutoLayout.Arrange(new Circuit()).Components);

        var loose = new Circuit();
        loose.Add(new Resistor("R1", 1e3));
        loose.Add(new Ground());
        loose.Add(new OpAmp("U1"));
        var arranged = AutoLayout.Arrange(loose);
        Assert.Equal(3, arranged.Components.Count);
        Assert.Empty(arranged.Wires);

        var onlyGround = new Circuit();
        onlyGround.Add(new Ground());
        Assert.Single(AutoLayout.Arrange(onlyGround).Components);
    }

    [Fact]
    public void A_wire_is_straight_only_when_its_pins_are_in_line_and_neither_faces_away()
    {
        var c = new Circuit();
        var a = c.Add(new Resistor("R1", 1e3));
        var b = c.Add(new Resistor("R2", 1e3) { Position = new(8, 0) });
        Assert.True(WireRoute.IsStraight(c.Connect(a.B, b.A)));
        Assert.False(WireRoute.IsStraight(c.Connect(a.A, b.B)));   // would run through both resistors
        b.Position = new(8, 3);
        Assert.False(WireRoute.IsStraight(c.Connect(a.B, b.A)));
    }
}
