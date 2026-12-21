using PedalCircuit.Core;
using PedalCircuit.Spice;

namespace PedalCircuit.Tests;

/// <summary>Real ngspice runs of netlisted circuits (build plan step 4).</summary>
[Collection("ngspice")]   // ngspice is one per process: never run these in parallel
public class NetlistSimulationTests
{
    [Fact]
    public async Task Netlisted_boost_sounds_the_same_as_the_hand_written_deck()
    {
        var signal = new Signal([new FreqDef(440, 0.05, 0)], 0.05);

        var byHand = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("by hand", ReferenceDecks.TransistorBoost(), signal), "out");
        var netlisted = await NgSpiceEngine.Instance.RunAsync(DeckWriter.Build("netlisted", DemoCircuits.TransistorBoost(), signal), "out");

        Assert.Equal(byHand.Output.Length, netlisted.Output.Length);
        double worst = byHand.Output.Zip(netlisted.Output, (a, b) => Math.Abs(a - b)).Max();
        Assert.True(worst < 1e-9, $"Outputs differ by up to {worst} V.");
    }

    public static TheoryData<string> AllModels() => [.. ModelLibrary.All.Select(m => m.PartNumber)];

    /// <summary>Every model in the library loads and simulates, so a typo in its parameters can't ship.</summary>
    [Theory]
    [MemberData(nameof(AllModels))]
    public async Task Every_library_model_simulates(string partNumber)
    {
        var c = new Circuit();
        var gnd = c.Add(new Ground());
        var r1 = c.Add(new Resistor("R1", 10e3));
        c.InputPin = r1.A;

        switch (ModelLibrary.Get(partNumber).Kind)
        {
            case ModelKind.Diode:
                var d = c.Add(new Diode("D1", partNumber));
                c.Connect(r1.B, d.Anode);
                c.Connect(d.Cathode, gnd.Pin);
                c.OutputPin = r1.B;
                break;

            case ModelKind.Npn:
            {
                var bat = c.Add(new Battery());
                var q = c.Add(new NpnTransistor("Q1", partNumber));
                var rc = c.Add(new Resistor("RC", 10e3));
                c.Connect(r1.B, q.Base);
                c.ConnectAll(bat.Plus, rc.A);
                c.Connect(rc.B, q.Collector);
                c.ConnectAll(gnd.Pin, q.Emitter, bat.Minus);
                c.OutputPin = q.Collector;
                break;
            }

            case ModelKind.Pnp:
            {
                var bat = c.Add(new Battery());
                var q = c.Add(new PnpTransistor("Q1", partNumber));
                var rc = c.Add(new Resistor("RC", 10e3));
                c.Connect(r1.B, q.Base);
                c.Connect(bat.Plus, q.Emitter);
                c.Connect(q.Collector, rc.A);
                c.ConnectAll(gnd.Pin, rc.B, bat.Minus);
                c.OutputPin = q.Collector;
                break;
            }

            case ModelKind.Njf:
            {
                var bat = c.Add(new Battery());
                var j = c.Add(new Jfet("Q1", partNumber));
                var rd = c.Add(new Resistor("RD", 10e3));
                var rs = c.Add(new Resistor("RS", 1e3));
                var rg = c.Add(new Resistor("RG", 1e6));
                c.ConnectAll(r1.B, j.Gate, rg.A);
                c.Connect(bat.Plus, rd.A);
                c.Connect(rd.B, j.Drain);
                c.Connect(j.Source, rs.A);
                c.ConnectAll(gnd.Pin, rs.B, rg.B, bat.Minus);
                c.OutputPin = j.Drain;
                break;
            }

            case ModelKind.Pjf:
            {
                // Mirror of the N-channel stage: source at the top through RS, drain load to ground,
                // and the gate held at the battery through RG (a P-channel gate must not sit below
                // its source), so the input comes in through a capacitor.
                var bat = c.Add(new Battery());
                var j = c.Add(new PJfet("Q1", partNumber));
                var rd = c.Add(new Resistor("RD", 10e3));
                var rs = c.Add(new Resistor("RS", 1e3));
                var rg = c.Add(new Resistor("RG", 1e6));
                var cin = c.Add(new Capacitor("CIN", 100e-9));
                c.Connect(r1.B, cin.A);
                c.ConnectAll(cin.B, j.Gate, rg.A);
                c.ConnectAll(bat.Plus, rs.A, rg.B);
                c.Connect(rs.B, j.Source);
                c.Connect(j.Drain, rd.A);
                c.ConnectAll(gnd.Pin, rd.B, bat.Minus);
                c.OutputPin = j.Drain;
                break;
            }

            case ModelKind.OpAmp:
                OpAmpCircuits.NonInverting(c, r1, gnd, partNumber, gain: 11);
                break;
        }

        var deck = DeckWriter.Build(partNumber, c, new Signal([new FreqDef(440, 0.1, 0)], 0.01));
        var r = await NgSpiceEngine.Instance.RunAsync(deck, "out");

        Assert.NotEmpty(r.Output);
        Assert.All(r.Output, v => Assert.True(double.IsFinite(v)));
    }
}
