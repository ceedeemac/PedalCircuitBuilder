namespace PedalCircuit.Core;

/// <summary>
/// One outside pin of a block that is being made from selected parts, before it is saved.
/// The user can rename it and move it to another side.
/// </summary>
public sealed class PortDraft
{
    public required string Name { get; set; }
    public required PortSide Side { get; set; }

    /// <summary>The selected part's pin this port stands for.</summary>
    public required Pin InnerPin { get; init; }

    /// <summary>The pins outside the selection it is wired to. They get wired to the block when it replaces the selection.</summary>
    public List<Pin> Outside { get; } = [];

    /// <summary>True when the IN or OUT mark is on this port's net inside the selection. The mark moves to the block.</summary>
    public bool IsInput { get; set; }
    public bool IsOutput { get; set; }

    /// <summary>"R1 pin 2, wired to C3 pin 1": what the port is, for the Save as block dialog.</summary>
    public string Connects
    {
        get
        {
            var to = Outside.Select(p => $"{p.Owner.RefDes} pin {p.Name}").ToList();
            if (IsInput) to.Add("the IN mark");
            if (IsOutput) to.Add("the OUT mark");
            return $"{InnerPin.Owner.RefDes} pin {InnerPin.Name}" + (to.Count == 0 ? "" : ", wired to " + string.Join(", ", to));
        }
    }
}

/// <summary>What a block made from the selected parts would have: its outside pins, and the pins inside that need their own ground.</summary>
public sealed record BlockPlan(
    IReadOnlyList<Component> Parts, IReadOnlyList<PortDraft> Ports, IReadOnlyList<Pin> GroundPins, GridPoint Centre);

/// <summary>
/// Makes reusable blocks from parts on the canvas, puts a block in their place, and opens a block
/// back up into parts. Every wire that crosses out of the selection becomes one of the block's
/// outside pins, one pin per net. A wire to ground doesn't: the block gets a ground of its own,
/// as ground is the same everywhere.
/// </summary>
public static class BlockMaker
{
    /// <summary>Works out the outside pins a block made from <paramref name="selection"/> would need.</summary>
    public static BlockPlan Plan(Circuit circuit, IEnumerable<Component> selection)
    {
        var chosen = circuit.Components.Where(selection.Contains).ToList();
        var inside = chosen.ToHashSet();

        // Nets of the whole drawing, to tell which outside pins are ground or a battery's +.
        var all = new PinSets(circuit.Components.SelectMany(c => c.Pins));
        foreach (var w in circuit.Wires) all.Union(w.From, w.To);
        var grounds = circuit.Components.OfType<Ground>().ToList();
        foreach (var g in grounds.Skip(1)) all.Union(grounds[0].Pin, g.Pin);
        Pin? groundRoot = grounds.Count > 0 ? all.Find(grounds[0].Pin) : null;
        var supplyRoots = circuit.Components.OfType<Battery>().Select(b => all.Find(b.Plus)).ToHashSet();

        // Nets inside the selection, through the wires that stay inside it.
        var own = new PinSets(chosen.SelectMany(c => c.Pins));
        foreach (var w in circuit.Wires.Where(w => inside.Contains(w.From.Owner) && inside.Contains(w.To.Owner)))
            own.Union(w.From, w.To);
        var ownGrounds = chosen.OfType<Ground>().ToList();
        foreach (var g in ownGrounds.Skip(1)) own.Union(ownGrounds[0].Pin, g.Pin);
        Pin? ownGroundRoot = ownGrounds.Count > 0 ? own.Find(ownGrounds[0].Pin) : null;

        var drafts = new Dictionary<Pin, PortDraft>();   // by inside net
        var order = new List<PortDraft>();
        var groundPins = new Dictionary<Pin, Pin>();     // inside net -> a pin on it
        var supplies = new HashSet<PortDraft>();

        PortDraft DraftFor(Pin innerPin)
        {
            var root = own.Find(innerPin);
            if (!drafts.TryGetValue(root, out var d))
            {
                d = new PortDraft { Name = "", Side = PortSide.Left, InnerPin = innerPin };
                drafts[root] = d;
                order.Add(d);
            }
            return d;
        }

        foreach (var w in circuit.Wires)
        {
            bool fromIn = inside.Contains(w.From.Owner), toIn = inside.Contains(w.To.Owner);
            if (fromIn == toIn) continue;
            var (inner, outer) = fromIn ? (w.From, w.To) : (w.To, w.From);
            var root = own.Find(inner);
            if (groundRoot is not null && all.Find(outer) == groundRoot)
            {
                if (root != ownGroundRoot) groundPins.TryAdd(root, inner);
                continue;
            }
            var draft = DraftFor(inner);
            if (!draft.Outside.Contains(outer)) draft.Outside.Add(outer);
            if (supplyRoots.Contains(all.Find(outer))) supplies.Add(draft);
        }
        if (circuit.InputPin is { } input && inside.Contains(input.Owner)) DraftFor(input).IsInput = true;
        if (circuit.OutputPin is { } output && inside.Contains(output.Owner)) DraftFor(output).IsOutput = true;

        var centre = chosen.Count == 0 ? default : new GridPoint(
            (int)Math.Round(chosen.Average(c => c.Position.X)),
            (int)Math.Round(chosen.Average(c => c.Position.Y)));

        // Names and sides: IN on the left, OUT on the right, the supply on top, the rest by where they are.
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string Unique(string name)
        {
            string n = name;
            for (int i = 2; !taken.Add(n); i++) n = name + i;
            return n;
        }
        int next = 1;
        foreach (var d in order)
        {
            if (d.IsInput) { d.Name = Unique("IN"); d.Side = PortSide.Left; }
            else if (d.IsOutput) { d.Name = Unique("OUT"); d.Side = PortSide.Right; }
            else if (supplies.Contains(d)) { d.Name = Unique("V+"); d.Side = PortSide.Top; }
            else
            {
                while (taken.Contains("P" + next)) next++;
                d.Name = Unique("P" + next);
                d.Side = d.InnerPin.Owner.PinLocation(d.InnerPin).X < centre.X ? PortSide.Left : PortSide.Right;
            }
        }

        return new BlockPlan(chosen, order, groundPins.Values.ToList(), centre);
    }

    /// <summary>
    /// A block holding copies of the planned parts, laid out around the origin, with the plan's
    /// outside pins. Named "B" until it is placed.
    /// </summary>
    public static Block Build(string blockName, string description, Circuit circuit, BlockPlan plan)
    {
        var inner = new Circuit();
        var copyOf = new Dictionary<Component, Component>();
        foreach (var c in plan.Parts)
        {
            var copy = DesignFile.CopyPart(c, c.RefDes);
            copy.Position = Offset(c.Position, plan.Centre);
            copyOf[c] = inner.Add(copy);
        }
        Pin Copied(Pin p) => copyOf[p.Owner][p.Name];

        foreach (var w in circuit.Wires.Where(w => copyOf.ContainsKey(w.From.Owner) && copyOf.ContainsKey(w.To.Owner)))
        {
            var wire = inner.Connect(Copied(w.From), Copied(w.To));
            wire.Bends.AddRange(w.Bends.Select(b => Offset(b, plan.Centre)));
        }

        // Pins that were wired to ground outside get a ground symbol of their own, just below them.
        foreach (var pin in plan.GroundPins)
        {
            var gnd = inner.Add(new Ground());
            var at = Offset(pin.Owner.PinLocation(pin), plan.Centre);
            gnd.Position = new GridPoint(at.X, at.Y + 2);
            inner.Connect(Copied(pin), gnd.Pin);
        }

        var ports = plan.Ports.Select(d => new BlockPort(d.Name.Trim(), d.Side, Copied(d.InnerPin))).ToList();
        return new Block("B", blockName.Trim(), inner, ports, description.Trim());
    }

    /// <summary>
    /// Takes the planned parts off the canvas and puts a copy of <paramref name="block"/> where they
    /// were, wired to what they were wired to, with the IN and OUT marks moved onto it.
    /// The plan's ports must be the ones the block was built from, in the same order.
    /// </summary>
    public static Block Replace(Circuit circuit, BlockPlan plan, Block block)
    {
        foreach (var c in plan.Parts) circuit.Remove(c);
        var placed = block.CopyAs(circuit.NextRefDes("B"));
        placed.Position = plan.Centre;
        placed.Rotation = 0;
        circuit.Add(placed);
        for (int i = 0; i < plan.Ports.Count; i++)
        {
            var draft = plan.Ports[i];
            var pin = placed.PinOf(placed.Ports[i]);
            foreach (var outside in draft.Outside) circuit.Connect(pin, outside);
            if (draft.IsInput) circuit.InputPin = pin;
            if (draft.IsOutput) circuit.OutputPin = pin;
        }
        return placed;
    }

    /// <summary>
    /// Opens a block on the canvas back up into its parts, placed and turned as the block is,
    /// with its outside wires and marks moved to the pins inside. Parts get new names if theirs
    /// are taken. Returns the new parts.
    /// </summary>
    public static IReadOnlyList<Component> Unpack(Circuit circuit, Block block)
    {
        var outsideWires = circuit.Wires.Where(w => w.From.Owner == block || w.To.Owner == block).ToList();
        var input = circuit.InputPin?.Owner == block ? circuit.InputPin : null;
        var output = circuit.OutputPin?.Owner == block ? circuit.OutputPin : null;
        circuit.Remove(block);

        GridPoint Place(GridPoint p) => block.Position + p.Rotate(block.Rotation);

        var copyOf = new Dictionary<Component, Component>();
        foreach (var c in block.Inner.Components)
        {
            string name = c is Ground || circuit.Components.All(o => !string.Equals(o.RefDes, c.RefDes, StringComparison.OrdinalIgnoreCase))
                ? c.RefDes
                : circuit.NextRefDes(PrefixOf(c.RefDes));
            var copy = DesignFile.CopyPart(c, name);
            copy.Position = Place(c.Position);
            copy.Rotation = (c.Rotation + block.Rotation) % 360;
            copyOf[c] = circuit.Add(copy);
        }
        Pin Copied(Pin p) => copyOf[p.Owner][p.Name];

        foreach (var w in block.Inner.Wires)
        {
            var wire = circuit.Connect(Copied(w.From), Copied(w.To));
            wire.Bends.AddRange(w.Bends.Select(Place));
        }

        Pin Inside(Pin blockPin) => Copied(block.PortOf(blockPin).Inner);
        foreach (var w in outsideWires)
        {
            var wire = circuit.Connect(w.From.Owner == block ? Inside(w.From) : w.From, w.To.Owner == block ? Inside(w.To) : w.To);
            wire.Bends.AddRange(w.Bends);
        }
        if (input is not null) circuit.InputPin = Inside(input);
        if (output is not null) circuit.OutputPin = Inside(output);
        return copyOf.Values.ToList();
    }

    /// <summary>R12 -> R, BAT -> BAT, Q1a -> Q1a: the letters a name's number is added to.</summary>
    static string PrefixOf(string refDes)
    {
        var prefix = refDes.TrimEnd("0123456789".ToCharArray());
        return prefix.Length == 0 ? "X" : prefix;
    }

    static GridPoint Offset(GridPoint p, GridPoint centre) => new(p.X - centre.X, p.Y - centre.Y);

    /// <summary>Union-find over pins, for working out nets.</summary>
    sealed class PinSets(IEnumerable<Pin> pins)
    {
        readonly Dictionary<Pin, Pin> _parent = pins.ToDictionary(p => p, p => p);

        public Pin Find(Pin p)
        {
            if (!_parent.TryGetValue(p, out var parent)) return p;
            while (parent != p) { p = parent; parent = _parent[p]; }
            return p;
        }

        public void Union(Pin a, Pin b)
        {
            if (!_parent.ContainsKey(a) || !_parent.ContainsKey(b)) return;
            var ra = Find(a); var rb = Find(b);
            if (ra != rb) _parent[rb] = ra;
        }
    }
}

/// <summary>A block saved for the palette, and the file it lives in.</summary>
public sealed record BlockEntry(Block Block, string Path);

/// <summary>
/// The user's saved blocks: one .block file each, in Documents\Pedal Circuit Builder\Blocks,
/// where they can be copied to another computer or shared.
/// </summary>
public static class BlockLibrary
{
    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Pedal Circuit Builder", "Blocks");

    /// <summary>Every block in the folder, sorted by name. A file that can't be read is skipped and named in <paramref name="problems"/>.</summary>
    public static IReadOnlyList<BlockEntry> LoadFolder(string folder, ICollection<string>? problems = null)
    {
        if (!Directory.Exists(folder)) return [];
        var entries = new List<BlockEntry>();
        foreach (var path in Directory.EnumerateFiles(folder, "*" + DesignFile.BlockExtension))
        {
            try { entries.Add(new BlockEntry(DesignFile.BlockFromJson(File.ReadAllText(path)), path)); }
            catch (Exception ex) when (ex is DesignFileException or IOException or UnauthorizedAccessException)
            {
                problems?.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }
        return entries.OrderBy(e => e.Block.BlockName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The file a block of this name is saved in: its name, with characters Windows won't allow replaced.</summary>
    public static string PathFor(string folder, string blockName)
    {
        var bad = Path.GetInvalidFileNameChars();
        var safe = new string(blockName.Trim().Select(ch => bad.Contains(ch) ? '_' : ch).ToArray());
        return Path.Combine(folder, (safe.Length == 0 ? "Block" : safe) + DesignFile.BlockExtension);
    }

    public static void Save(string path, Block block)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, DesignFile.BlockToJson(block));
    }
}
