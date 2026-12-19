using PedalCircuit.Core;

namespace PedalCircuit.Tests;

/// <summary>Op-amp test circuits, built the way a pedal does it: one 9 V battery and a 4.5 V bias point.</summary>
static class OpAmpCircuits
{
    /// <summary>
    /// A non-inverting amplifier with the given gain (1 + Rf/Rg), biased at half the battery.
    /// <paramref name="source"/>'s B pin feeds the + input through a coupling capacitor.
    /// The output is the op-amp's output pin (with its 4.5 V bias).
    /// </summary>
    public static OpAmp NonInverting(Circuit c, Resistor source, Ground gnd, string partNumber, double gain)
    {
        var bat = c.Add(new Battery());
        var u = c.Add(new OpAmp("U1", partNumber));
        var cin = c.Add(new Capacitor("CIN", 1e-6));
        var rb = c.Add(new Resistor("RB", 1e6));          // bias resistor from + to the 4.5 V point
        var ra = c.Add(new Resistor("RA", 10e3));         // 9 V to 4.5 V divider
        var rb2 = c.Add(new Resistor("RA2", 10e3));
        var cref = c.Add(new Capacitor("CREF", 10e-6));
        var rf = c.Add(new Resistor("RF", 10e3 * (gain - 1)));
        var rg = c.Add(new Resistor("RG", 10e3));
        var cg = c.Add(new Capacitor("CG", 100e-6));      // keeps the DC gain at 1, so the bias stays at 4.5 V

        c.Connect(source.B, cin.A);
        c.ConnectAll(cin.B, u.NonInverting, rb.A);
        c.ConnectAll(bat.Plus, u.SupplyPlus, ra.A);
        c.ConnectAll(ra.B, rb2.A, cref.A, rb.B);           // the 4.5 V point
        c.ConnectAll(u.Output, rf.A);
        c.ConnectAll(u.Inverting, rf.B, rg.A);
        c.Connect(rg.B, cg.A);
        c.ConnectAll(gnd.Pin, bat.Minus, u.SupplyMinus, rb2.B, cref.B, cg.B);
        c.OutputPin = u.Output;
        return u;
    }
}
