namespace PedalCircuit.Core;

/// <summary>One entry in the parts palette: what it's called, how it's named, and a new part with sensible defaults.</summary>
public sealed record PartKind(string Name, string RefDesPrefix, Func<string, Component> Create)
{
    public override string ToString() => Name;
}

/// <summary>
/// The parts the canvas can place. Part numbers (2N3904, TL072...) live in the JSON part library;
/// the kinds of part live here, next to the classes that write their SPICE lines.
/// </summary>
public static class PartCatalog
{
    public static IReadOnlyList<PartKind> All { get; } =
    [
        new("Resistor", "R", name => new Resistor(name, 10e3)),
        new("Capacitor", "C", name => new Capacitor(name, 100e-9)),
        new("Inductor", "L", name => new Inductor(name, 100e-3)),
        new("Potentiometer", "RV", name => new Potentiometer(name, 100e3)),
        new("Diode", "D", name => new Diode(name, "1N4148")),
        new("NPN transistor", "Q", name => new NpnTransistor(name, "2N3904")),
        new("PNP transistor", "Q", name => new PnpTransistor(name, "2N3906")),
        new("N-channel JFET", "Q", name => new Jfet(name, "J201")),
        new("P-channel JFET", "Q", name => new PJfet(name, "2N5460")),
        new("Op-amp", "U", name => new OpAmp(name, "TL072")),
        new("Delay", "DLY", name => new Delay(name, 8e-3)),
        new("LFO", "LFO", name => new Lfo(name, 0.8)),
        new("9 V battery", "BAT", name => new Battery(name, 9)),
        new("Ground", "GND", name => new Ground(name)),
    ];

    /// <summary>Makes a part of this kind with the next free name (R1, R2...), adds it to the circuit and returns it.</summary>
    public static Component AddTo(this PartKind kind, Circuit circuit, GridPoint position)
    {
        var part = kind.Create(circuit.NextRefDes(kind.RefDesPrefix));
        part.Position = position;
        return circuit.Add(part);
    }
}
