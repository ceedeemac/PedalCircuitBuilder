namespace PedalCircuit.Core;

// The parts (build plan steps 4 and 8). Pin offsets put each part's pins
// on the grid, where the canvas draws them. Part numbers come from the JSON part library.

/// <summary>A part with two interchangeable pins and one value: resistor, capacitor, inductor.</summary>
public abstract class TwoTerminal : Component
{
    protected TwoTerminal(string refDes, double value) : base(refDes)
    {
        Value = value;
        A = AddPin("1", -2, 0);
        B = AddPin("2", 2, 0);
    }

    public Pin A { get; }
    public Pin B { get; }

    /// <summary>In ohms, farads or henries.</summary>
    public double Value { get; set; }

    protected abstract string Unit { get; }

    public override IEnumerable<string> ToSpiceLines(Func<Pin, string> netOf) =>
        [$"{SpiceName} {netOf(A)} {netOf(B)} {SpiceValue.Format(Value)}"];

    public override IEnumerable<string> Validate()
    {
        if (!double.IsFinite(Value) || Value <= 0)
            yield return $"{RefDes} needs a value above zero, not {Value} {Unit}.";
    }
}

public sealed class Resistor(string refDes, double ohms) : TwoTerminal(refDes, ohms)
{
    public override string SpicePrefix => "R";
    protected override string Unit => "ohms";
    public override IEnumerable<(Pin A, Pin B)> DcPaths => [(A, B)];
}

public sealed class Capacitor(string refDes, double farads) : TwoTerminal(refDes, farads)
{
    public override string SpicePrefix => "C";
    protected override string Unit => "F";
    // No DC path: that is what a capacitor is for.
}

public sealed class Inductor(string refDes, double henries) : TwoTerminal(refDes, henries)
{
    public override string SpicePrefix => "L";
    protected override string Unit => "H";
    public override IEnumerable<(Pin A, Pin B)> DcPaths => [(A, B)];
}

/// <summary>
/// A pot: lug 1, wiper, lug 3. Written as two resistors that meet at the wiper.
/// <see cref="WiperPosition"/> 0 puts the wiper at lug 1, 1 puts it at lug 3.
/// </summary>
public sealed class Potentiometer : Component
{
    /// <summary>Each half keeps at least this much, so a pot turned fully to one end never becomes a 0-ohm resistor.</summary>
    public const double MinSegmentOhms = 1e-3;

    public Potentiometer(string refDes, double ohms, double wiperPosition = 0.5) : base(refDes)
    {
        Value = ohms;
        WiperPosition = wiperPosition;
        Lug1 = AddPin("1", -2, 0);
        Wiper = AddPin("W", 0, -2);
        Lug3 = AddPin("3", 2, 0);
    }

    public Pin Lug1 { get; }
    public Pin Wiper { get; }
    public Pin Lug3 { get; }

    /// <summary>Total resistance between the lugs, in ohms.</summary>
    public double Value { get; set; }

    /// <summary>Wiper position from 0 (at lug 1) to 1 (at lug 3).</summary>
    public double WiperPosition { get; set; }

    public override string SpicePrefix => "R";

    public override IEnumerable<string> ToSpiceLines(Func<Pin, string> netOf)
    {
        double toLug1 = Math.Max(Value * WiperPosition, MinSegmentOhms);
        double toLug3 = Math.Max(Value * (1 - WiperPosition), MinSegmentOhms);
        yield return $"{SpiceName}a {netOf(Lug1)} {netOf(Wiper)} {SpiceValue.Format(toLug1)}";
        yield return $"{SpiceName}b {netOf(Wiper)} {netOf(Lug3)} {SpiceValue.Format(toLug3)}";
    }

    public override IEnumerable<(Pin A, Pin B)> DcPaths => [(Lug1, Wiper), (Wiper, Lug3)];

    public override IEnumerable<string> Validate()
    {
        if (!double.IsFinite(Value) || Value <= 0)
            yield return $"{RefDes} needs a value above zero, not {Value} ohms.";
        if (!(WiperPosition is >= 0 and <= 1))
            yield return $"{RefDes} wiper position must be between 0 and 1, not {WiperPosition}.";
    }
}

/// <summary>A part that needs a SPICE model from the <see cref="ModelLibrary"/>.</summary>
public abstract class Semiconductor(string refDes, string partNumber) : Component(refDes)
{
    /// <summary>Part number such as 1N4148 or 2N3904.</summary>
    public string PartNumber { get; set; } = partNumber;

    protected abstract ModelKind Kind { get; }

    public override string? ModelPartNumber => PartNumber;

    protected string ModelName =>
        ModelLibrary.TryGet(PartNumber, out var m) ? m.SpiceName : PartNumber;

    public override IEnumerable<string> Validate()
    {
        if (!ModelLibrary.TryGet(PartNumber, out var model))
            yield return $"{RefDes} uses {PartNumber}, which isn't in the part library.";
        else if (model.Kind != Kind)
            yield return $"{RefDes} needs a {Describe(Kind)} model, but {PartNumber} is a {Describe(model.Kind)}.";
    }

    static string Describe(ModelKind k) => k switch
    {
        ModelKind.Diode => "diode",
        ModelKind.Npn => "NPN transistor",
        ModelKind.Pnp => "PNP transistor",
        ModelKind.Njf => "N-channel JFET",
        ModelKind.Pjf => "P-channel JFET",
        _ => "op-amp",
    };
}

public sealed class Diode : Semiconductor
{
    public Diode(string refDes, string partNumber = "1N4148") : base(refDes, partNumber)
    {
        Anode = AddPin("A", -2, 0);
        Cathode = AddPin("K", 2, 0);
    }

    public Pin Anode { get; }
    public Pin Cathode { get; }

    public override string SpicePrefix => "D";
    protected override ModelKind Kind => ModelKind.Diode;

    public override IEnumerable<string> ToSpiceLines(Func<Pin, string> netOf) =>
        [$"{SpiceName} {netOf(Anode)} {netOf(Cathode)} {ModelName}"];

    public override IEnumerable<(Pin A, Pin B)> DcPaths => [(Anode, Cathode)];
}

/// <summary>A bipolar transistor. SPICE pin order is collector, base, emitter.</summary>
public abstract class Bjt : Semiconductor
{
    protected Bjt(string refDes, string partNumber) : base(refDes, partNumber)
    {
        Collector = AddPin("C", 2, -2);
        Base = AddPin("B", -2, 0);
        Emitter = AddPin("E", 2, 2);
    }

    public Pin Collector { get; }
    public Pin Base { get; }
    public Pin Emitter { get; }

    public override string SpicePrefix => "Q";

    public override IEnumerable<string> ToSpiceLines(Func<Pin, string> netOf) =>
        [$"{SpiceName} {netOf(Collector)} {netOf(Base)} {netOf(Emitter)} {ModelName}"];

    // Both junctions conduct a little at DC, which ties all three pins together.
    public override IEnumerable<(Pin A, Pin B)> DcPaths => [(Base, Emitter), (Base, Collector)];
}

public sealed class NpnTransistor(string refDes, string partNumber = "2N3904") : Bjt(refDes, partNumber)
{
    protected override ModelKind Kind => ModelKind.Npn;
}

public sealed class PnpTransistor(string refDes, string partNumber = "2N3906") : Bjt(refDes, partNumber)
{
    protected override ModelKind Kind => ModelKind.Pnp;
}

/// <summary>A JFET. Pins sit where a BJT's do: drain top right, gate left, source bottom right.</summary>
public abstract class JfetBase : Semiconductor
{
    protected JfetBase(string refDes, string partNumber) : base(refDes, partNumber)
    {
        Drain = AddPin("D", 2, -2);
        Gate = AddPin("G", -2, 0);
        Source = AddPin("S", 2, 2);
    }

    public Pin Drain { get; }
    public Pin Gate { get; }
    public Pin Source { get; }

    public override string SpicePrefix => "J";

    public override IEnumerable<string> ToSpiceLines(Func<Pin, string> netOf) =>
        [$"{SpiceName} {netOf(Drain)} {netOf(Gate)} {netOf(Source)} {ModelName}"];

    // The channel conducts at DC. The gate junction leaks a little, as a BJT's base does,
    // and in a pedal the gate always has a resistor to ground anyway.
    public override IEnumerable<(Pin A, Pin B)> DcPaths => [(Drain, Source), (Gate, Source)];
}

/// <summary>An N-channel JFET, such as the J201.</summary>
public sealed class Jfet(string refDes, string partNumber = "J201") : JfetBase(refDes, partNumber)
{
    protected override ModelKind Kind => ModelKind.Njf;
}

/// <summary>A P-channel JFET, such as the 2N5460: the source sits at the positive end.</summary>
public sealed class PJfet(string refDes, string partNumber = "2N5460") : JfetBase(refDes, partNumber)
{
    protected override ModelKind Kind => ModelKind.Pjf;
}

/// <summary>
/// One op-amp (half of a dual chip such as the TL072), written as a subcircuit.
/// Inputs on the left (- above +), output on the right, supply pins top and bottom.
/// The supply pins are wired like any other: V+ to the battery, V- to ground.
/// </summary>
public sealed class OpAmp : Semiconductor
{
    public OpAmp(string refDes, string partNumber = "TL072") : base(refDes, partNumber)
    {
        Inverting = AddPin("-", -2, -1);
        NonInverting = AddPin("+", -2, 1);
        Output = AddPin("OUT", 2, 0);
        SupplyPlus = AddPin("V+", 0, -2);
        SupplyMinus = AddPin("V-", 0, 2);
    }

    public Pin Inverting { get; }
    public Pin NonInverting { get; }
    public Pin Output { get; }
    public Pin SupplyPlus { get; }
    public Pin SupplyMinus { get; }

    public override string SpicePrefix => "X";
    protected override ModelKind Kind => ModelKind.OpAmp;

    // Subcircuit pin order: in+, in-, V+, V-, out.
    public override IEnumerable<string> ToSpiceLines(Func<Pin, string> netOf) =>
        [$"{SpiceName} {netOf(NonInverting)} {netOf(Inverting)} {netOf(SupplyPlus)} {netOf(SupplyMinus)} {netOf(Output)} {ModelName}"];

    // The output and supplies are tied together inside. The inputs are not: like a real
    // op-amp's, each input needs its own DC path (a bias resistor), or the netlister says so.
    public override IEnumerable<(Pin A, Pin B)> DcPaths => [(SupplyPlus, SupplyMinus), (Output, SupplyMinus)];
}

/// <summary>The pedal's power: a DC source, 9 V unless set otherwise. Its + net is named vcc.</summary>
public sealed class Battery : Component
{
    public Battery(string refDes = "BAT", double volts = 9) : base(refDes)
    {
        Volts = volts;
        Plus = AddPin("+", 0, -2);
        Minus = AddPin("-", 0, 2);
    }

    public Pin Plus { get; }
    public Pin Minus { get; }
    public double Volts { get; set; }

    public override string SpicePrefix => "V";

    public override IEnumerable<string> ToSpiceLines(Func<Pin, string> netOf) =>
        [$"{SpiceName} {netOf(Plus)} {netOf(Minus)} DC {SpiceValue.Format(Volts)}"];

    public override IEnumerable<(Pin A, Pin B)> DcPaths => [(Plus, Minus)];

    public override IEnumerable<string> Validate()
    {
        if (!double.IsFinite(Volts) || Volts == 0)
            yield return $"{RefDes} needs a voltage, not {Volts} V.";
    }
}

/// <summary>The 0 V reference. Every ground part is the same net, named 0 in the deck.</summary>
public sealed class Ground : Component
{
    public Ground(string refDes = "GND") : base(refDes) => Pin = AddPin("gnd", 0, -1);

    public Pin Pin { get; }

    public override string SpicePrefix => "";

    public override IEnumerable<string> ToSpiceLines(Func<Pin, string> netOf) => [];
}
