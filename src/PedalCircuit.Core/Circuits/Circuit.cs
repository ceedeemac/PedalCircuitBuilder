namespace PedalCircuit.Core;

/// <summary>
/// A drawn circuit: parts, the wires between their pins, and the two pins the user marks
/// as input (where the guitar signal goes in) and output (what gets played).
/// </summary>
public sealed class Circuit
{
    public List<Component> Components { get; } = [];
    public List<Wire> Wires { get; } = [];

    /// <summary>The pin the input note drives. Its net is named "in" in the deck.</summary>
    public Pin? InputPin { get; set; }

    /// <summary>The pin whose voltage is the result. Its net is named "out" in the deck.</summary>
    public Pin? OutputPin { get; set; }

    /// <summary>Adds a part and returns it, so it can be wired straight away.</summary>
    public T Add<T>(T component) where T : Component
    {
        Components.Add(component);
        return component;
    }

    public Wire Connect(Pin from, Pin to)
    {
        var wire = new Wire(from, to);
        Wires.Add(wire);
        return wire;
    }

    /// <summary>Wires the first pin to each of the others, so they all end up on one net.</summary>
    public void ConnectAll(Pin first, params Pin[] others)
    {
        foreach (var p in others) Connect(first, p);
    }

    /// <summary>Removes a wire. Returns false if it wasn't in the circuit.</summary>
    public bool Disconnect(Wire wire) => Wires.Remove(wire);

    /// <summary>
    /// Removes a part, every wire on its pins, and the input or output mark if it was on one of them.
    /// Returns the wires it removed.
    /// </summary>
    public IReadOnlyList<Wire> Remove(Component component)
    {
        Components.Remove(component);
        var wires = Wires.Where(w => w.From.Owner == component || w.To.Owner == component).ToList();
        foreach (var w in wires) Wires.Remove(w);
        if (InputPin?.Owner == component) InputPin = null;
        if (OutputPin?.Owner == component) OutputPin = null;
        return wires;
    }

    /// <summary>
    /// The first free reference designator for a prefix: R1 if there are no resistors,
    /// R3 if R1 and R2 are taken, R2 if only R1 and R3 are.
    /// </summary>
    public string NextRefDes(string prefix)
    {
        var taken = Components.Select(c => c.RefDes).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int n = 1;
        while (taken.Contains(prefix + n)) n++;
        return prefix + n;
    }
}
