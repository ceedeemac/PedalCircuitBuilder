namespace PedalBoard.Core;

/// <summary>Example circuits, laid out on the grid so the canvas can show them.</summary>
public static class DemoCircuits
{
    /// <summary>A low E string: fundamental plus two harmonics, 2 seconds.</summary>
    public static Signal LowEString() => new(
    [
        new FreqDef(82.41, 0.10, 1.5),
        new FreqDef(164.8, 0.05, 2.5),
        new FreqDef(247.2, 0.03, 3.5),
    ], NoteLengthSec: 2.0);

    /// <summary>RC low-pass, corner near 340 Hz (4.7k, 100n). Build plan step 2.</summary>
    public static Circuit RcLowPass()
    {
        var c = new Circuit();
        var r1 = c.Add(new Resistor("R1", 4.7e3));
        var c1 = c.Add(new Capacitor("C1", 100e-9));
        var gnd = c.Add(new Ground());

        r1.Position = new(4, 4);
        c1.Position = new(9, 7); c1.Rotation = 90;
        gnd.Position = new(9, 11);

        c.Connect(r1.B, c1.A);
        c.Connect(c1.B, gnd.Pin);

        c.InputPin = r1.A;
        c.OutputPin = r1.B;
        return c;
    }

    /// <summary>
    /// One-transistor boost on a 9 V battery, from the architecture doc. R1 and R2 put the
    /// base near 1 V, which sets the collector near 4.3 V, about half the supply.
    /// </summary>
    public static Circuit TransistorBoost()
    {
        var c = new Circuit();
        var bat = c.Add(new Battery("BAT", 9));
        var c1 = c.Add(new Capacitor("C1", 100e-9));
        var r1 = c.Add(new Resistor("R1", 390e3));
        var r2 = c.Add(new Resistor("R2", 47e3));
        var q1 = c.Add(new NpnTransistor("Q1", "2N3904"));
        var rc = c.Add(new Resistor("RC", 10e3));
        var re = c.Add(new Resistor("RE", 680));
        var c2 = c.Add(new Capacitor("C2", 1e-6));
        var rl = c.Add(new Resistor("RL", 100e3));
        var gnd = c.Add(new Ground());

        bat.Position = new(2, 12);
        c1.Position = new(8, 12);
        r1.Position = new(14, 7); r1.Rotation = 90;
        r2.Position = new(14, 17); r2.Rotation = 90;
        q1.Position = new(20, 12);
        rc.Position = new(22, 5); rc.Rotation = 90;
        re.Position = new(22, 19); re.Rotation = 90;
        c2.Position = new(28, 10);
        rl.Position = new(32, 15); rl.Rotation = 90;
        gnd.Position = new(14, 24);

        c.ConnectAll(bat.Plus, r1.A, rc.A);               // vcc
        c.ConnectAll(c1.B, r1.B, r2.A, q1.Base);          // base
        c.ConnectAll(q1.Collector, rc.B, c2.A);           // collector
        c.Connect(q1.Emitter, re.A);                      // emitter
        c.Connect(c2.B, rl.A);                            // output
        c.ConnectAll(gnd.Pin, bat.Minus, r2.B, re.B, rl.B);

        c.InputPin = c1.A;
        c.OutputPin = c2.B;
        return c;
    }
}
