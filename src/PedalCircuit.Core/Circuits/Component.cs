namespace PedalCircuit.Core;

/// <summary>A point on the canvas grid, in grid units (not pixels).</summary>
public readonly record struct GridPoint(int X, int Y)
{
    public static GridPoint operator +(GridPoint a, GridPoint b) => new(a.X + b.X, a.Y + b.Y);

    /// <summary>
    /// Turns the point clockwise about the origin by 0, 90, 180 or 270 degrees.
    /// Clockwise as seen on screen, where Y grows downwards.
    /// </summary>
    public GridPoint Rotate(int degrees) => degrees switch
    {
        0 => this,
        90 => new(-Y, X),
        180 => new(-X, -Y),
        270 => new(Y, -X),
        _ => throw new ArgumentOutOfRangeException(nameof(degrees), degrees, "Rotation must be 0, 90, 180 or 270."),
    };
}

/// <summary>One terminal of a part. Wires join pins; the netlister turns joined pins into nets.</summary>
public sealed class Pin
{
    internal Pin(Component owner, string name, GridPoint offset)
    {
        Owner = owner;
        Name = name;
        Offset = offset;
    }

    public Component Owner { get; }
    public string Name { get; }

    /// <summary>Where the pin sits relative to the part's position, before rotation.</summary>
    public GridPoint Offset { get; }

    public override string ToString() => $"{Owner.RefDes}.{Name}";
}

/// <summary>A connection between two pins. Bends are only for drawing; they don't change the netlist.</summary>
public sealed class Wire(Pin from, Pin to)
{
    public Pin From { get; } = from;
    public Pin To { get; } = to;
    public List<GridPoint> Bends { get; } = [];
}

/// <summary>
/// A part on the board. Each part knows its pins and writes its own SPICE line(s)
/// once the netlister tells it which net each pin is on.
/// </summary>
public abstract class Component
{
    readonly List<Pin> _pins = [];
    int _rotation;

    protected Component(string refDes) => RefDes = refDes;

    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>Reference designator, such as R1, C3, D2 or Q1.</summary>
    public string RefDes { get; set; }

    public GridPoint Position { get; set; }

    /// <summary>0, 90, 180 or 270 degrees.</summary>
    public int Rotation
    {
        get => _rotation;
        set => _rotation = value is 0 or 90 or 180 or 270
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "Rotation must be 0, 90, 180 or 270.");
    }

    /// <summary>
    /// Where the user dragged the part's name and value label: the label's centre relative to the
    /// part's position, in grid units, before rotation, so it turns with the part.
    /// Null puts the label in its default spot. Only for drawing; it doesn't change the netlist.
    /// </summary>
    public GridPoint? LabelOffset { get; set; }

    /// <summary>Turns the part a quarter turn clockwise.</summary>
    public void RotateClockwise() => Rotation = (Rotation + 90) % 360;

    /// <summary>Where a pin sits relative to the part's position, after rotation.</summary>
    public GridPoint PinOffset(Pin pin) => OwnPin(pin).Offset.Rotate(Rotation);

    /// <summary>Where a pin sits on the grid, after rotation.</summary>
    public GridPoint PinLocation(Pin pin) => Position + PinOffset(pin);

    Pin OwnPin(Pin pin) => pin.Owner == this
        ? pin
        : throw new ArgumentException($"Pin {pin} belongs to {pin.Owner.RefDes}, not {RefDes}.", nameof(pin));

    public IReadOnlyList<Pin> Pins => _pins;

    /// <summary>Looks up a pin by name, such as "B" on a transistor.</summary>
    public Pin this[string pinName] =>
        _pins.FirstOrDefault(p => p.Name == pinName)
        ?? throw new KeyNotFoundException($"{RefDes} has no pin named '{pinName}'.");

    /// <summary>The SPICE element letter: "R", "C", "D", "Q", "V"... Empty for parts that write nothing.</summary>
    public abstract string SpicePrefix { get; }

    /// <summary>The element name in the deck. SPICE needs it to start with the prefix, so BAT becomes VBAT.</summary>
    public string SpiceName =>
        RefDes.StartsWith(SpicePrefix, StringComparison.OrdinalIgnoreCase) ? RefDes : SpicePrefix + RefDes;

    /// <summary>The part's SPICE line(s). Most parts write one; a potentiometer writes two.</summary>
    public abstract IEnumerable<string> ToSpiceLines(Func<Pin, string> netOf);

    /// <summary>Part number of the SPICE model this part needs (such as 2N3904), or null.</summary>
    public virtual string? ModelPartNumber => null;

    /// <summary>
    /// Pairs of pins that conduct at DC. The netlister uses these to find nodes with
    /// no DC path to ground, which make ngspice fail with "singular matrix".
    /// </summary>
    public virtual IEnumerable<(Pin A, Pin B)> DcPaths => [];

    /// <summary>True for a pin that may be left without a wire, such as a delay's MOD.</summary>
    public virtual bool IsOptional(Pin pin) => false;

    /// <summary>Problems with the part's own settings, such as a zero resistance.</summary>
    public virtual IEnumerable<string> Validate() => [];

    protected Pin AddPin(string name, int x, int y)
    {
        var pin = new Pin(this, name, new GridPoint(x, y));
        _pins.Add(pin);
        return pin;
    }

    public override string ToString() => RefDes;
}
