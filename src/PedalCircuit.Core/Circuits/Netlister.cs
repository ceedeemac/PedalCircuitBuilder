namespace PedalCircuit.Core;

/// <summary>Something wrong with a drawing, in words a user can act on, plus the parts to highlight.</summary>
public sealed record NetlistProblem(string Message, IReadOnlyList<Component> Components)
{
    public NetlistProblem(string message, params Component[] components)
        : this(message, (IReadOnlyList<Component>)components) { }

    public override string ToString() => Message;
}

/// <summary>The netlister's result: the circuit lines, which net each pin is on, and any problems.</summary>
public sealed class Netlist(
    IReadOnlyList<string> lines,
    IReadOnlyDictionary<Pin, string> netOf,
    IReadOnlyList<NetlistProblem> problems,
    Circuit? flat = null,
    IReadOnlyDictionary<Component, Component>? topOf = null)
{
    /// <summary>
    /// The circuit with every block opened up: the canvas's parts plus a copy of each part inside
    /// each block (named B1_R1 for R1 inside block B1). The bias check reads this.
    /// </summary>
    public Circuit Flat { get; } = flat ?? new Circuit();

    /// <summary>The part on the canvas that a part of <see cref="Flat"/> belongs to: itself, or the block it is inside.</summary>
    public Component TopOf(Component part) => topOf is not null && topOf.TryGetValue(part, out var top) ? top : part;

    /// <summary>Element lines followed by the .model lines and op-amp subcircuits they need. Not a whole deck: see <see cref="DeckWriter"/>.</summary>
    public IReadOnlyList<string> Lines { get; } = lines;

    /// <summary>The net name of every connected pin. Used later for the DC bias overlay.</summary>
    public IReadOnlyDictionary<Pin, string> NetOf { get; } = netOf;

    public IReadOnlyList<NetlistProblem> Problems { get; } = problems;

    /// <summary>True when there are no problems and the lines are safe to hand to ngspice.</summary>
    public bool IsValid => Problems.Count == 0;
}

/// <summary>Thrown when a circuit with problems is turned into a deck.</summary>
public sealed class NetlistException(IReadOnlyList<NetlistProblem> problems)
    : Exception("The circuit can't be simulated yet:" + Environment.NewLine +
                string.Join(Environment.NewLine, problems.Select(p => "- " + p.Message)))
{
    public IReadOnlyList<NetlistProblem> Problems { get; } = problems;
}

/// <summary>
/// Turns a <see cref="Circuit"/> into SPICE lines in three passes: find the nets, check them,
/// then print one line per part. Net names: ground is 0, the input net is "in", the output
/// net is "out", a battery's + net is "vcc", and the rest are n1, n2 and so on.
/// </summary>
public static class Netlister
{
    public const string GroundNet = "0";
    public const string InputNet = "in";
    public const string OutputNet = "out";
    public const string SupplyNet = "vcc";

    public static Netlist Build(Circuit drawn)
    {
        var problems = new List<NetlistProblem>();
        // Blocks are opened up into their parts first, so everything below sees plain parts.
        var (circuit, topOf) = Flatten(drawn);
        var components = circuit.Components;

        if (components.Count == 0)
            return new Netlist([], new Dictionary<Pin, string>(), [new NetlistProblem("The circuit is empty.")]);

        CheckRefDes(components, problems);
        foreach (var c in components)
            foreach (var message in c.Validate())
                problems.Add(new NetlistProblem(message, c));

        // Pass 1: nets. Union-find over every pin, merging each pair a wire joins.
        var pins = components.SelectMany(c => c.Pins).ToList();
        var uf = new UnionFind<Pin>(pins);
        foreach (var wire in circuit.Wires)
        {
            if (!uf.Contains(wire.From) || !uf.Contains(wire.To))
            {
                var outside = new[] { wire.From, wire.To }.Where(p => !uf.Contains(p)).Select(p => p.Owner).Distinct().ToArray();
                problems.Add(new NetlistProblem(
                    $"A wire goes to {string.Join(" and ", outside.Select(o => o.RefDes))}, which isn't in the circuit.", outside));
                continue;
            }
            uf.Union(wire.From, wire.To);
        }

        var grounds = components.OfType<Ground>().ToList();
        for (int i = 1; i < grounds.Count; i++) uf.Union(grounds[0].Pin, grounds[i].Pin);

        var names = NameNets(circuit, pins, uf, grounds, problems);
        var netOf = pins.ToDictionary(p => p, p => names[uf.Find(p)]);

        // Pass 2: checks before SPICE sees it.
        var membersByNet = pins.GroupBy(p => netOf[p]).ToDictionary(g => g.Key, g => g.ToList());
        CheckGround(grounds, membersByNet, problems);
        var reported = CheckLonePins(circuit, membersByNet, problems);
        if (grounds.Count > 0)
            CheckDcPaths(circuit, netOf, membersByNet, reported, problems);

        // Pass 3: print. Each part writes its own line; models follow, once each.
        var lines = new List<string>();
        foreach (var c in components) lines.AddRange(c.ToSpiceLines(p => netOf[p]));
        foreach (var partNumber in components.Select(c => c.ModelPartNumber).OfType<string>()
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (ModelLibrary.TryGet(partNumber, out var model)) lines.AddRange(model.ModelLines);
        }

        // Problems name the parts on the canvas, so a problem inside a block turns the block red.
        var shown = problems
            .Select(p => p with { Components = p.Components.Select(c => topOf.GetValueOrDefault(c, c)).Distinct().ToList() })
            .ToList();
        return new Netlist(lines, netOf, shown, circuit, topOf);
    }

    /// <summary>
    /// The drawn circuit with each block opened up. A block stays in the list, so its outside pins
    /// are on nets, and a copy of each part inside it follows it, named after the block (B1_R1),
    /// wired as inside the block, with each outside pin wired to the pin inside it stands for.
    /// Blocks inside blocks open up the same way.
    /// </summary>
    static (Circuit Flat, Dictionary<Component, Component> TopOf) Flatten(Circuit drawn)
    {
        var flat = new Circuit { InputPin = drawn.InputPin, OutputPin = drawn.OutputPin };
        var topOf = new Dictionary<Component, Component>();
        flat.Wires.AddRange(drawn.Wires);

        void Add(Component part, Component top)
        {
            flat.Components.Add(part);
            topOf[part] = top;
            if (part is not Block block) return;

            var copyOf = new Dictionary<Component, Component>();
            foreach (var inner in block.Inner.Components)
            {
                var copy = DesignFile.CopyPart(inner, $"{block.RefDes}_{inner.RefDes}");
                copyOf[inner] = copy;
                Add(copy, top);
            }
            Pin Copied(Pin p) => copyOf.TryGetValue(p.Owner, out var c) ? c[p.Name] : p;
            foreach (var w in block.Inner.Wires) flat.Wires.Add(new Wire(Copied(w.From), Copied(w.To)));
            foreach (var port in block.Ports.Where(p => copyOf.ContainsKey(p.Inner.Owner)))
                flat.Wires.Add(new Wire(block.PinOf(port), Copied(port.Inner)));
        }

        foreach (var c in drawn.Components) Add(c, c);
        return (flat, topOf);
    }

    static void CheckRefDes(List<Component> components, List<NetlistProblem> problems)
    {
        foreach (var c in components.Where(c => string.IsNullOrWhiteSpace(c.RefDes) || c.RefDes.Any(char.IsWhiteSpace)))
            problems.Add(new NetlistProblem($"A {c.GetType().Name} needs a name with no spaces, such as R1 (it has '{c.RefDes}').", c));

        // Ground parts may share a name: they are all the same net and write no line.
        foreach (var dup in components.Where(c => c is not Ground && !string.IsNullOrWhiteSpace(c.RefDes))
                     .GroupBy(c => c.SpiceName, StringComparer.OrdinalIgnoreCase)
                     .Where(g => g.Count() > 1))
        {
            problems.Add(new NetlistProblem(
                $"{dup.Count()} parts are named {dup.First().RefDes}. Each part needs its own name.", dup.ToArray()));
        }
    }

    static Dictionary<Pin, string> NameNets(
        Circuit circuit, List<Pin> pins, UnionFind<Pin> uf, List<Ground> grounds, List<NetlistProblem> problems)
    {
        var names = new Dictionary<Pin, string>();   // keyed by union-find root

        if (grounds.Count > 0) names[uf.Find(grounds[0].Pin)] = GroundNet;

        if (circuit.InputPin is null)
            problems.Add(new NetlistProblem("Mark a pin as the input, where the guitar signal goes in."));
        else if (!uf.Contains(circuit.InputPin))
            problems.Add(new NetlistProblem($"The input is marked on {circuit.InputPin}, but {circuit.InputPin.Owner.RefDes} isn't in the circuit."));
        else if (names.ContainsKey(uf.Find(circuit.InputPin)))
            problems.Add(new NetlistProblem("The input is wired straight to ground, so the signal would be shorted out.", circuit.InputPin.Owner));
        else
            names[uf.Find(circuit.InputPin)] = InputNet;

        if (circuit.OutputPin is null)
            problems.Add(new NetlistProblem("Mark a pin as the output, the point you want to hear."));
        else if (!uf.Contains(circuit.OutputPin))
            problems.Add(new NetlistProblem($"The output is marked on {circuit.OutputPin}, but {circuit.OutputPin.Owner.RefDes} isn't in the circuit."));
        else if (names.TryGetValue(uf.Find(circuit.OutputPin), out var outputClash))
            problems.Add(new NetlistProblem(outputClash == InputNet
                ? "The input and output are on the same net, so the signal would skip the circuit."
                : "The output is wired to ground, so it would be silent.", circuit.OutputPin.Owner));
        else
            names[uf.Find(circuit.OutputPin)] = OutputNet;

        int supplies = 0;
        foreach (var bat in circuit.Components.OfType<Battery>())
        {
            var plus = uf.Find(bat.Plus);
            if (plus == uf.Find(bat.Minus))
            {
                problems.Add(new NetlistProblem($"{bat.RefDes} is shorted: its + and - are wired together.", bat));
                continue;
            }
            if (names.TryGetValue(plus, out var existing))
            {
                if (existing == InputNet)
                    problems.Add(new NetlistProblem($"The input is wired to the + of {bat.RefDes}. Feed it through a capacitor instead.", bat));
                else if (existing == OutputNet)
                    problems.Add(new NetlistProblem($"The output is wired to the + of {bat.RefDes}, so it would be silent.", bat));
                continue;   // ground (a negative supply) or a second battery on the same rail keeps its name
            }
            names[plus] = ++supplies == 1 ? SupplyNet : $"{SupplyNet}{supplies}";
        }

        int next = 1;
        foreach (var p in pins)
        {
            var root = uf.Find(p);
            if (!names.ContainsKey(root)) names[root] = $"n{next++}";
        }
        return names;
    }

    static void CheckGround(List<Ground> grounds, Dictionary<string, List<Pin>> membersByNet, List<NetlistProblem> problems)
    {
        if (grounds.Count == 0)
            problems.Add(new NetlistProblem("Add a ground part and wire it in. Every circuit needs a 0 V reference."));
        else if (membersByNet[GroundNet].All(p => p.Owner is Ground))
            problems.Add(new NetlistProblem("Nothing is wired to ground.", grounds.ToArray()));
    }

    /// <summary>A pin alone on its net is almost always a wire that was never drawn.</summary>
    static HashSet<string> CheckLonePins(Circuit circuit, Dictionary<string, List<Pin>> membersByNet, List<NetlistProblem> problems)
    {
        var reported = new HashSet<string>();
        foreach (var (net, members) in membersByNet)
        {
            // A block's outside pin only leads to a pin inside it, so it doesn't count as a connection.
            var real = members.Where(p => p.Owner is not Block).ToList();
            if (real.Count != 1) continue;
            var pin = real[0];
            // The input net also holds the signal source, and an output may be marked on a lone pin.
            if (members.Any(p => p == circuit.InputPin || p == circuit.OutputPin) || pin.Owner is Ground) continue;
            if (pin.Owner.IsOptional(pin)) continue;
            // An unwired outside pin of a block is reported as the block's pin, not the part inside.
            var port = members.LastOrDefault(p => p.Owner is Block);
            problems.Add(port is not null
                ? new NetlistProblem($"Pin {port.Name} of {port.Owner.RefDes} isn't connected to anything.", port.Owner)
                : new NetlistProblem($"Pin {pin.Name} of {pin.Owner.RefDes} isn't connected to anything.", pin.Owner));
            reported.Add(net);
        }
        return reported;
    }

    /// <summary>
    /// Every net needs a DC path to ground, or ngspice can't solve the operating point and
    /// fails with "singular matrix". The usual cause is a node joined only by capacitors.
    /// </summary>
    static void CheckDcPaths(
        Circuit circuit, Dictionary<Pin, string> netOf, Dictionary<string, List<Pin>> membersByNet,
        HashSet<string> reported, List<NetlistProblem> problems)
    {
        var uf = new UnionFind<string>(membersByNet.Keys.Append(InputNet).Append(GroundNet).Distinct());
        uf.Union(InputNet, GroundNet);   // the input sources are a DC path from in to ground

        foreach (var c in circuit.Components)
            foreach (var (a, b) in c.DcPaths)
                uf.Union(netOf[a], netOf[b]);

        var ground = uf.Find(GroundNet);
        // A floating group that holds an unconnected pin is that pin's fault: report the pin, not the group.
        var causedByLonePin = reported.Select(uf.Find).ToHashSet();
        foreach (var (net, members) in membersByNet)
        {
            var root = uf.Find(net);
            if (root == ground || causedByLonePin.Contains(root)) continue;
            var parts = members.Select(p => p.Owner).Where(o => o is not Block).Distinct().ToArray();
            var where = net == OutputNet ? "The output" : $"The node joining {string.Join(", ", parts.Select(p => p.RefDes))}";
            problems.Add(new NetlistProblem(
                $"{where} has no DC path to ground: only capacitors connect it. Add a resistor from it to ground or to the supply.",
                parts));
        }
    }

    internal sealed class UnionFind<T> where T : notnull
    {
        readonly Dictionary<T, T> _parent;

        public UnionFind(IEnumerable<T> items) => _parent = items.ToDictionary(x => x, x => x);

        public bool Contains(T item) => _parent.ContainsKey(item);

        public T Find(T item)
        {
            var root = item;
            while (!EqualityComparer<T>.Default.Equals(_parent[root], root)) root = _parent[root];
            while (!EqualityComparer<T>.Default.Equals(_parent[item], root))
            {
                var next = _parent[item];
                _parent[item] = root;
                item = next;
            }
            return root;
        }

        public void Union(T a, T b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (!EqualityComparer<T>.Default.Equals(ra, rb)) _parent[rb] = ra;
        }
    }
}
