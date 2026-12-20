namespace PedalCircuit.Core;

/// <summary>Which side of a block's box a port's pin sits on, before the block is turned.</summary>
public enum PortSide { Left, Right, Top, Bottom }

/// <summary>
/// One of a block's outside pins: its name (IN, OUT, V+...), which side it sits on, and the pin
/// inside the block it stands for.
/// </summary>
public sealed record BlockPort(string Name, PortSide Side, Pin Inner);

/// <summary>
/// A reusable block: a group of parts that do one job (a tone stack, a clipping stage, an input
/// buffer), placed on the canvas as a single box with a few outside pins. Each block on the
/// canvas holds its own copy of the parts inside, so one block's knob can be turned without
/// touching another's. The netlister opens blocks up into their parts, so the deck, the checks
/// and the bias check see the parts inside as if they were drawn.
/// </summary>
public sealed class Block : Component
{
    readonly Dictionary<Pin, BlockPort> _portOf = [];
    readonly Dictionary<BlockPort, Pin> _pinOf = [];

    /// <summary>The smallest half-width of the box, in grid units, so port names fit inside.</summary>
    public const int MinHalfWidth = 3;

    /// <summary>The smallest half-height of the box, in grid units.</summary>
    public const int MinHalfHeight = 2;

    /// <param name="refDes">This block's name on the canvas, such as B1.</param>
    /// <param name="blockName">What the block is, such as "Tone stack".</param>
    /// <param name="inner">The parts inside, laid out around the origin. Its IN and OUT marks are not used.</param>
    /// <param name="ports">The outside pins. Each names a pin of a part in <paramref name="inner"/>.</param>
    public Block(string refDes, string blockName, Circuit inner, IReadOnlyList<BlockPort> ports, string description = "")
        : base(refDes)
    {
        BlockName = blockName;
        Description = description;
        Inner = inner;
        Ports = ports;

        var bySide = ports.GroupBy(p => p.Side).ToDictionary(g => g.Key, g => g.ToList());
        int Count(PortSide s) => bySide.TryGetValue(s, out var l) ? l.Count : 0;
        HalfHeight = Math.Max(MinHalfHeight, Math.Max(Count(PortSide.Left), Count(PortSide.Right)));
        HalfWidth = Math.Max(MinHalfWidth, Math.Max(Count(PortSide.Top), Count(PortSide.Bottom)));

        foreach (var port in ports)
        {
            // Pins on one side are two grid units apart and centred, one unit outside the box.
            var side = bySide[port.Side];
            int along = -(side.Count - 1) + 2 * side.IndexOf(port);
            var (x, y) = port.Side switch
            {
                PortSide.Left => (-(HalfWidth + 1), along),
                PortSide.Right => (HalfWidth + 1, along),
                PortSide.Top => (along, -(HalfHeight + 1)),
                _ => (along, HalfHeight + 1),
            };
            var pin = AddPin(port.Name, x, y);
            _portOf[pin] = port;
            _pinOf[port] = pin;
        }
    }

    /// <summary>What the block is, such as "Tone stack". Shown under it on the canvas and in the palette.</summary>
    public string BlockName { get; }

    public string Description { get; }

    /// <summary>The parts inside and their wires, laid out around the origin.</summary>
    public Circuit Inner { get; }

    public IReadOnlyList<BlockPort> Ports { get; }

    /// <summary>Half the box's width and height in grid units. The pins sit one unit further out.</summary>
    public int HalfWidth { get; }
    public int HalfHeight { get; }

    /// <summary>The outside pin for a port.</summary>
    public Pin PinOf(BlockPort port) => _pinOf[port];

    /// <summary>The port an outside pin stands for.</summary>
    public BlockPort PortOf(Pin pin) => _portOf[pin];

    /// <summary>The pots inside: the block's knobs, which can be turned on each block separately.</summary>
    public IEnumerable<Potentiometer> Knobs => Inner.Components.OfType<Potentiometer>();

    // A block writes no element of its own: the netlister writes the parts inside in its place.
    public override string SpicePrefix => "";

    public override IEnumerable<string> ToSpiceLines(Func<Pin, string> netOf) => [$"* {RefDes}: {BlockName} block"];

    /// <summary>A new block with the same parts inside, copied, under a new name. Turning its knobs leaves this one alone.</summary>
    public Block CopyAs(string refDes) => (Block)DesignFile.CopyPart(this, refDes);

    public override IEnumerable<string> Validate()
    {
        if (Ports.Count == 0)
            yield return $"{RefDes} ({BlockName}) has no pins to wire it in.";
        foreach (var port in Ports.Where(p => !Inner.Components.Contains(p.Inner.Owner)))
            yield return $"{RefDes} pin {port.Name} goes to {port.Inner}, which isn't inside the block.";
    }
}
