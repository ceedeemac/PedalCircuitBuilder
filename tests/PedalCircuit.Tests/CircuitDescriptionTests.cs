using PedalCircuit.Core;
using PedalCircuit.Spice;

namespace PedalCircuit.Tests;

public class CircuitDescriptionTests
{
    static readonly Signal Note = new([new FreqDef(220, 0.1, 0, 0, 0)], 0.1);

    static Circuit Read(string json)
    {
        var result = CircuitDescription.Parse(json);
        Assert.True(result.IsValid, string.Join("\n", result.Problems));
        return result.Circuit!;
    }

    static string OneProblem(string json) => Assert.Single(CircuitDescription.Parse(json).Problems);

    [Theory]
    [InlineData(DescribedCircuits.Fuzz)]
    [InlineData(DescribedCircuits.Overdrive)]
    public async Task A_described_pedal_simulates(string json)
    {
        var circuit = Read(json);
        Assert.Empty(Netlister.Build(circuit).Problems);
        var result = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("t", circuit, Note), "out");
        Assert.True(result.Output.Max() - result.Output.Min() > 0.05);
    }

    [Fact]
    public void Values_part_numbers_and_knobs_are_read()
    {
        var circuit = Read(DescribedCircuits.Fuzz);
        Component Part(string name) => circuit.Components.Single(c => c.RefDes == name);
        Assert.Equal(8200, ((Resistor)Part("R3")).Value, 6);
        Assert.Equal(470, ((Resistor)Part("R2")).Value);
        Assert.Equal("BC548C", ((NpnTransistor)Part("Q1")).PartNumber);
        Assert.Equal(0.8, ((Potentiometer)Part("VOL")).WiperPosition);
        Assert.Equal("VOL.W", circuit.OutputPin!.ToString());
    }

    public static TheoryData<string> Demos => ["boost", "distortion", "rc"];

    static Circuit Demo(string name) => name switch
    {
        "boost" => DemoCircuits.TransistorBoost(),
        "distortion" => DemoCircuits.OpAmpDistortion(),
        _ => DemoCircuits.RcLowPass(),
    };

    [Theory]
    [MemberData(nameof(Demos))]
    public void Describing_a_demo_and_reading_it_back_gives_the_same_deck(string name)
    {
        var demo = Demo(name);
        var back = Read(CircuitDescription.ToJson(demo));
        Assert.Equal(DeckWriter.Build("t", demo, Note), DeckWriter.Build("t", back, Note));
    }

    [Fact]
    public void Blocks_are_described_as_the_parts_inside_and_marks_on_them_move_to_those_parts()
    {
        var inner = new Circuit();
        var r = inner.Add(new Resistor("R1", 1e3));
        var c = inner.Add(new Capacitor("C1", 1e-7));
        var g = inner.Add(new Ground());
        inner.Connect(r.B, c.A);
        inner.Connect(c.B, g.Pin);
        var circuit = new Circuit();
        var block = circuit.Add(new Block("B1", "Filter", inner,
            [new BlockPort("IN", PortSide.Left, r.A), new BlockPort("OUT", PortSide.Right, r.B)]));
        circuit.InputPin = block["IN"];
        circuit.OutputPin = block["OUT"];

        var back = Read(CircuitDescription.ToJson(circuit));
        Assert.Equal(["B1_R1", "B1_C1", "GND"], back.Components.Select(p => p.RefDes));
        Assert.Equal("B1_R1.1", back.InputPin!.ToString());
        Assert.Equal("B1_R1.2", back.OutputPin!.ToString());
        Assert.Empty(Netlister.Build(back).Problems);
    }

    [Theory]
    [InlineData("""{"parts":[{"name":"X","kind":"Tube"}]}""", "X is a 'Tube'")]
    [InlineData("""{"parts":[{"name":"R1","kind":"Resistor"}]}""", "R1 needs a value")]
    [InlineData("""{"parts":[{"name":"R1","kind":"Resistor","value":"lots"}]}""", "'lots' isn't a value")]
    [InlineData("""{"parts":[{"name":"R1","kind":"Resistor","value":0}]}""", "above zero")]
    [InlineData("""{"parts":[{"name":"Q1","kind":"Npn"}]}""", "Q1 needs a partNumber")]
    [InlineData("""{"parts":[{"name":"Q1","kind":"Npn","partNumber":"AC128"}]}""", "AC128, which isn't in the part library")]
    [InlineData("""{"parts":[{"name":"Q1","kind":"Npn","partNumber":"2N3906"}]}""", "is a PNP transistor")]
    [InlineData("""{"parts":[{"name":"P","kind":"Pot","value":"1k","turn":2}]}""", "between 0 and 1")]
    [InlineData("""{"parts":[{"name":"GND","kind":"Ground"}]}""", "under \"ground\"")]
    [InlineData("""{"parts":[{"name":"R 1","kind":"Resistor","value":1}]}""", "no spaces or dots")]
    [InlineData("""{"parts":[{"name":"R1","kind":"Resistor","value":1},{"name":"r1","kind":"Resistor","value":1}]}""", "Two parts are named r1")]
    [InlineData("""{"parts":[{"name":"R1","kind":"Resistor","value":1}],"nets":[["R1.1","R2.1"]]}""", "no part named R2")]
    [InlineData("""{"parts":[{"name":"R1","kind":"Resistor","value":1}],"nets":[["R1.3"]]}""", "Its pins are 1, 2")]
    [InlineData("""{"parts":[{"name":"R1","kind":"Resistor","value":1}],"nets":[["R1"]]}""", "isn't a pin")]
    [InlineData("""{"parts":[{"name":"R1","kind":"Resistor","value":1}],"nets":[["R1.1"]],"ground":["R1.1"]}""", "both net 1 and ground")]
    [InlineData("""{"parts":[{"name":"R1","kind":"Resistor","value":1}],"input":"R9.1"}""", "no part named R9")]
    [InlineData("""{"parts":[]}""", "no parts")]
    [InlineData("null", "no parts")]
    [InlineData("""{"parts":[null]}""", "Part 1 needs a name")]
    [InlineData("fuzz please", "isn't valid JSON")]
    public void Each_mistake_is_explained(string json, string expected) => Assert.Contains(expected, OneProblem(json));

    [Fact]
    public void Every_mistake_is_reported_at_once_and_a_bad_part_is_blamed_only_once()
    {
        var result = CircuitDescription.Parse("""
            {"parts":[{"name":"Q1","kind":"Npn"},{"name":"R1","kind":"Resistor"}],"nets":[["Q1.B","R1.1"],["Q1.C","R1.2"]]}
            """);
        Assert.False(result.IsValid);
        Assert.Equal(2, result.Problems.Count);
    }

    [Fact]
    public void Op_amp_pins_stay_readable()
    {
        Assert.Contains("\"U1.V+\"", CircuitDescription.ToJson(DemoCircuits.OpAmpDistortion()));
    }
}
