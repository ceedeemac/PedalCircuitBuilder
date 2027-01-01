namespace PedalCircuit.Core;

/// <summary>Example circuits, laid out on the grid so the canvas can show them.</summary>
public static class DemoCircuits
{
    /// <summary>A low E string: fundamental plus two harmonics, 2 seconds.</summary>
    public static Signal LowEString() => SignalPresets.LowEString();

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

    /// <summary>
    /// Op-amp distortion on a 9 V battery, with one knob: Drive (RV1). A TL072 stage biased
    /// at 4.5 V has RV1 in its feedback loop, so the gain is 1 + RV1/RG: about 1 with the
    /// wiper at 0 (clean) and about 100 with it at 1. CF rounds off the fizzy highs. Then
    /// two 1N4148s, back to back to ground, hard-clip the signal at about ±0.6 V.
    /// </summary>
    /// <param name="drive">Where the Drive knob sits, from 0 (clean) to 1 (most distortion).</param>
    public static Circuit OpAmpDistortion(double drive = 0.7)
    {
        var c = new Circuit();
        var bat = c.Add(new Battery("BAT", 9));
        var cin = c.Add(new Capacitor("CIN", 100e-9));
        var ra = c.Add(new Resistor("RA", 100e3));         // 9 V to 4.5 V divider
        var ra2 = c.Add(new Resistor("RA2", 100e3));
        var cref = c.Add(new Capacitor("CREF", 10e-6));    // keeps the 4.5 V point quiet
        var rb = c.Add(new Resistor("RB", 1e6));           // biases the + input at 4.5 V
        var u1 = c.Add(new OpAmp("U1", "TL072"));
        var rv1 = c.Add(new Potentiometer("RV1", 100e3, drive));   // Drive
        var cf = c.Add(new Capacitor("CF", 100e-12));
        var rg = c.Add(new Resistor("RG", 1e3));
        var cg = c.Add(new Capacitor("CG", 4.7e-6));       // keeps the DC gain at 1, so the bias stays at 4.5 V
        var cout = c.Add(new Capacitor("COUT", 1e-6));
        var rclip = c.Add(new Resistor("R1", 1e3));
        var d1 = c.Add(new Diode("D1", "1N4148"));
        var d2 = c.Add(new Diode("D2", "1N4148"));
        var rl = c.Add(new Resistor("RL", 100e3));
        var gnd = c.Add(new Ground());

        bat.Position = new(2, 14);
        cin.Position = new(8, 14);
        ra.Position = new(6, 4); ra.Rotation = 90;
        ra2.Position = new(6, 22); ra2.Rotation = 90;
        cref.Position = new(2, 22); cref.Rotation = 90;
        rb.Position = new(11, 19); rb.Rotation = 90;
        u1.Position = new(16, 13);
        rv1.Position = new(16, 8);
        cf.Position = new(16, 3);
        rg.Position = new(13, 23); rg.Rotation = 90;
        cg.Position = new(13, 28); cg.Rotation = 90;
        cout.Position = new(22, 13);
        rclip.Position = new(28, 13);
        d1.Position = new(32, 18); d1.Rotation = 90;
        d2.Position = new(36, 18); d2.Rotation = 270;
        rl.Position = new(40, 18); rl.Rotation = 90;
        gnd.Position = new(16, 33);

        c.ConnectAll(bat.Plus, ra.A, u1.SupplyPlus);                  // vcc
        c.ConnectAll(ra.B, ra2.A, cref.A, rb.B);                      // the 4.5 V point
        c.ConnectAll(cin.B, rb.A, u1.NonInverting);                   // + input
        c.ConnectAll(u1.Inverting, rv1.Lug1, cf.A, rg.A);             // - input
        c.ConnectAll(u1.Output, rv1.Wiper, rv1.Lug3, cf.B, cout.A);   // op-amp output
        c.Connect(rg.B, cg.A);
        c.Connect(cout.B, rclip.A);
        c.ConnectAll(rclip.B, d1.Anode, d2.Cathode, rl.A);            // clipped output
        c.ConnectAll(gnd.Pin, bat.Minus, u1.SupplyMinus, ra2.B, cref.B, cg.B, d1.Cathode, d2.Anode, rl.B);

        c.InputPin = cin.A;
        c.OutputPin = rclip.B;
        return c;
    }

    /// <summary>
    /// A chorus on a 9 V battery, with a DEPTH knob. An op-amp buffer feeds the dry sound and a
    /// delay of about 8 ms, and two equal resistors mix them. An LFO sweeps the delay, which bends the
    /// delayed copy's pitch a little up and down, like a second guitar that is never quite in tune.
    /// </summary>
    /// <param name="depth">Where the DEPTH knob sits, from 0 (no sweep) to 1 (about 2 ms each way).</param>
    public static Circuit Chorus(double depth = 0.5)
    {
        var c = new Circuit();
        var bat = c.Add(new Battery("BAT", 9));
        var cin = c.Add(new Capacitor("CIN", 100e-9));
        var ra = c.Add(new Resistor("RA", 100e3));         // 9 V to 4.5 V divider
        var ra2 = c.Add(new Resistor("RA2", 100e3));
        var cref = c.Add(new Capacitor("CREF", 10e-6));
        var rb = c.Add(new Resistor("RB", 1e6));           // biases the + input at 4.5 V
        var u1 = c.Add(new OpAmp("U1", "TL072"));          // buffer
        var cout = c.Add(new Capacitor("COUT", 1e-6));
        var dly = c.Add(new Delay("DLY1", 8e-3));
        var lfo = c.Add(new Lfo("LFO1", 0.8));
        var pot = c.Add(new Potentiometer("DEPTH", 10e3, depth));
        var dry = c.Add(new Resistor("RDRY", 10e3));
        var wet = c.Add(new Resistor("RWET", 10e3));
        var rl = c.Add(new Resistor("RL", 100e3));
        var gnd = c.Add(new Ground());

        c.ConnectAll(bat.Plus, ra.A, u1.SupplyPlus);                  // vcc
        c.ConnectAll(ra.B, ra2.A, cref.A, rb.B);                      // the 4.5 V point
        c.ConnectAll(cin.B, rb.A, u1.NonInverting);
        c.ConnectAll(u1.Output, u1.Inverting, cout.A);
        c.ConnectAll(cout.B, dry.A, dly.In);
        c.Connect(dly.Out, wet.A);
        c.Connect(lfo.Out, pot.Lug3);
        c.Connect(pot.Wiper, dly.Mod);
        c.ConnectAll(dry.B, wet.B, rl.A);                             // the mix
        c.ConnectAll(gnd.Pin, bat.Minus, u1.SupplyMinus, ra2.B, cref.B, dly.Gnd, lfo.Gnd, pot.Lug1, rl.B);

        c.InputPin = cin.A;
        c.OutputPin = rl.A;
        return AutoLayout.Arrange(c);
    }
}
