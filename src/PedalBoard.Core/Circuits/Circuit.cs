namespace PedalBoard.Core;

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
}
