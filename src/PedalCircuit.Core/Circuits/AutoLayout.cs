namespace PedalCircuit.Core;

/// <summary>
/// Draws a circuit from its connections alone: signal left to right, supply along the top, and a
/// ground symbol under each part that needs one. Used for circuits that come without a drawing.
/// </summary>
/// <remarks>
/// Places the parts by simulated annealing: many small random moves, scored by <see cref="Placement.Cost"/>,
/// from several starting points. Then <see cref="WireRouter"/> wires each result, and the one with the
/// tidiest wires wins. The random numbers are seeded, so the same circuit always gives the same drawing.
/// </remarks>
public static class AutoLayout
{
    const int Starts = 12;

    /// <summary>
    /// A copy of the circuit, laid out and wired afresh. Parts keep their names, settings and order, so
    /// it simulates exactly as before. Moved labels, bends and ground symbols are replaced.
    /// </summary>
    public static Circuit Arrange(Circuit source)
    {
        var problem = new Placement(source);
        if (problem.Parts.Count == 0) return problem.Build([], [], out _);

        var results = new (double Score, Circuit Circuit)[Starts];
        Parallel.For(0, Starts, i =>
        {
            var (at, turn) = problem.Anneal(new Random(1000 + i));
            var circuit = problem.Build(at, turn, out var wiring);
            results[i] = (problem.Cost(at, turn) + 1.5 * wiring, circuit);
        });
        return results.MinBy(r => r.Score).Circuit;
    }
}

/// <summary>A rectangle on the grid, edges included.</summary>
readonly record struct GridBox(double Left, double Top, double Right, double Bottom)
{
    public GridBox Union(GridBox o) => new(Math.Min(Left, o.Left), Math.Min(Top, o.Top), Math.Max(Right, o.Right), Math.Max(Bottom, o.Bottom));

    public GridBox At(GridPoint p) => new(Left + p.X, Top + p.Y, Right + p.X, Bottom + p.Y);

    public bool Holds(GridPoint p) => p.X >= Left && p.X <= Right && p.Y >= Top && p.Y <= Bottom;

    /// <summary>Turned clockwise about the origin.</summary>
    public GridBox Rotate(int degrees) => degrees switch
    {
        90 => new(-Bottom, Left, -Top, Right),
        180 => new(-Right, -Bottom, -Left, -Top),
        270 => new(Top, -Right, Bottom, -Left),
        _ => this,
    };

    /// <summary>The space each kind of part's symbol fills, not counting its leads. No wire may cross it.</summary>
    public static GridBox Body(Component c) => (c switch
    {
        Bjt or JfetBase => new GridBox(-1, -1, 2, 1),
        OpAmp => new GridBox(-2, -1, 1, 1),
        Delay => new GridBox(-1.4, -1.1, 1.4, 1.1),
        Lfo => new GridBox(-1, -1, 1, 1),
        Battery => new GridBox(-1, -1, 1, 1),
        Ground => new GridBox(-1, 0, 1, 1),
        Block b => new GridBox(-b.HalfWidth, -b.HalfHeight, b.HalfWidth, b.HalfHeight),
        Potentiometer => new GridBox(-1, -1, 1, 0.7),   // and the arrow of its wiper
        _ => new GridBox(-1, -0.7, 1, 0.7),
    }).Rotate(c.Rotation);

    /// <summary>Roughly where the canvas puts the IN or OUT tag of a marked pin: just past it, the way it faces.</summary>
    public static GridBox Tag(Pin pin)
    {
        var o = pin.Owner.PinOffset(pin);
        var p = pin.Owner.Position + o;
        return Math.Abs(o.X) > Math.Abs(o.Y)
            ? (o.X < 0 ? new(p.X - 1.8, p.Y - 0.4, p.X, p.Y + 0.4) : new(p.X, p.Y - 0.4, p.X + 1.8, p.Y + 0.4))
            : (o.Y < 0 ? new(p.X - 0.8, p.Y - 1, p.X + 0.8, p.Y) : new(p.X - 0.8, p.Y, p.X + 0.8, p.Y + 1));
    }

    /// <summary>Roughly where the canvas puts the part's name and value when its label hasn't been moved.</summary>
    public static GridBox Label(Component c)
    {
        var box = c switch
        {
            Bjt or JfetBase => new GridBox(-3, -2.3, 0, -0.8),
            OpAmp => new GridBox(0, 0.9, 3, 2.3),
            Delay or Lfo => new GridBox(0.1, 1.1, 1.9, 2.6),
            Battery => new GridBox(-3.9, -0.7, -0.7, 0.7),
            Block b => new GridBox(-1.6, b.HalfHeight, 1.6, b.HalfHeight + 1.7),
            _ => new GridBox(-1.6, 0.7, 1.6, 2.1),
        };
        // The text stays upright, so beside a vertical part it is wider than it is tall.
        return c is TwoTerminal or Potentiometer or Diode ? c.Rotation switch
        {
            90 => new(-3.9, -0.7, -0.7, 0.7),
            270 => new(0.7, -0.7, 3.9, 0.7),
            180 => new(-1.6, -2.1, 1.6, -0.7),
            _ => box,
        } : box.Rotate(c.Rotation);
    }
}

/// <summary>The parts to place, what joins them, and how good a placement is.</summary>
sealed class Placement
{
    const int Free = -1, Earth = -2;

    /// <summary>One way of turning a part: where its pins go and the room it needs, around its centre.</summary>
    sealed class Pose
    {
        public required int Degrees;
        public required GridPoint[] Pins;
        public required GridBox Room;
        public required double Awkwardness;
    }

    readonly record struct End(int Part, int Pin);

    readonly Circuit _source;
    readonly Pose[][] _poses;
    readonly End[][] _nets;          // signal nets with two or more pins
    readonly End[] _supply;          // pins on the battery's + net, drawn as a rail along the top
    readonly int[][] _netOf;         // by part and pin: a net, Free or Earth
    readonly int[] _depth;           // by net: how many parts away from the input it is
    readonly End? _in, _out;
    readonly int _supplyNet = -3;
    readonly bool _hasGround;

    public List<Component> Parts { get; }

    public Placement(Circuit source)
    {
        _source = source;
        Parts = source.Components.Where(c => c is not Ground).ToList();
        _hasGround = Parts.Count != source.Components.Count;
        var partIndex = Parts.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i);

        // Nets, as the wires join them. Every ground symbol is one net.
        var all = source.Components.SelectMany(c => c.Pins).ToList();
        var joined = new Netlister.UnionFind<Pin>(all);
        foreach (var w in source.Wires.Where(w => joined.Contains(w.From) && joined.Contains(w.To))) joined.Union(w.From, w.To);
        var grounds = source.Components.OfType<Ground>().ToList();
        foreach (var g in grounds.Skip(1)) joined.Union(grounds[0].Pin, g.Pin);
        var earth = grounds.Count > 0 ? joined.Find(grounds[0].Pin) : null;

        End EndOf(Pin p) => new(partIndex[p.Owner], p.Owner.Pins.ToList().IndexOf(p));
        var supplyRoot = Parts.OfType<Battery>().Select(b => joined.Find(b.Plus)).FirstOrDefault(r => r != earth);

        _netOf = Parts.Select(p => Enumerable.Repeat(Free, p.Pins.Count).ToArray()).ToArray();
        var nets = new List<End[]>();
        _supply = [];
        foreach (var group in all.GroupBy(joined.Find))
        {
            var ends = group.Where(p => p.Owner is not Ground).Select(EndOf).ToArray();
            int id = Free;
            if (group.Key == earth) id = Earth;
            else if (group.Key == supplyRoot && ends.Length > 1) { id = _supplyNet; _supply = ends; }
            else if (ends.Length > 1) { id = nets.Count; nets.Add(ends); }
            foreach (var e in ends) _netOf[e.Part][e.Pin] = id;
        }
        _nets = [.. nets];
        if (source.InputPin is { } i && partIndex.ContainsKey(i.Owner)) _in = EndOf(i);
        if (source.OutputPin is { } o && partIndex.ContainsKey(o.Owner)) _out = EndOf(o);

        _depth = Depths();
        _poses = Parts.Select((p, n) => PosesOf(p, n)).ToArray();
    }

    /// <summary>How many parts the signal passes through to reach each net, not counting supply and ground.</summary>
    int[] Depths()
    {
        var depth = Enumerable.Repeat(int.MaxValue, _nets.Length).ToArray();
        var queue = new Queue<int>();
        void Reach(int net, int d)
        {
            if (net < 0 || depth[net] <= d) return;
            depth[net] = d;
            queue.Enqueue(net);
        }
        void Through(int part, int d) { foreach (var n in _netOf[part]) Reach(n, d); }

        if (_in is { } start)
        {
            Reach(_netOf[start.Part][start.Pin], 0);
            Through(start.Part, 1);
        }
        while (queue.TryDequeue(out var net))
            foreach (var e in _nets[net]) Through(e.Part, depth[net] + 1);
        return depth;
    }

    Pose[] PosesOf(Component part, int index)
    {
        int[] turns = part switch
        {
            OpAmp or Delay or Lfo or Block => [0],
            Battery or Bjt or JfetBase => [0, 180],
            _ => [0, 90, 180, 270],
        };
        return turns.Select(degrees =>
        {
            var copy = DesignFile.CopyPart(part, part.RefDes);
            copy.Rotation = degrees;
            copy.LabelOffset = null;
            copy.Position = default;
            var pins = copy.Pins.Select(copy.PinOffset).ToArray();
            var room = GridBox.Body(copy).Union(GridBox.Label(copy));
            double awkward = 0;
            for (int i = 0; i < pins.Length; i++)
            {
                var way = Facing(copy, i);
                room = room.Union(new(pins[i].X, pins[i].Y, pins[i].X, pins[i].Y));
                int net = _netOf[index][i];
                if (new End(index, i) == _in || new End(index, i) == _out)
                {
                    room = room.Union(GridBox.Tag(copy.Pins[i]));
                    if (way.Y != 0) awkward += 4;   // IN and OUT tags read best beside the circuit
                }
                if (net == Earth)
                {
                    var g = GroundOffset(pins[i], way);
                    room = room.Union(new(g.X - 1, g.Y - 1, g.X + 1, g.Y + 1));
                    awkward += way.Y > 0 ? 0 : way.Y < 0 ? 12 : 4;
                }
                else if (net == _supplyNet) awkward += way.Y < 0 ? 0 : way.Y > 0 ? 12 : 4;
                else if (part is TwoTerminal or Diode && way.Y != 0) awkward += 0.6;
            }
            // Read left to right: a transistor's base or gate on the left, a part's first net on the left.
            if (part is Bjt or JfetBase && degrees == 180) awkward += 5;
            if (part is TwoTerminal or Diode && degrees is 0 or 180)
            {
                var (first, last) = degrees == 0 ? (0, 1) : (1, 0);
                int a = _netOf[index][first], b = _netOf[index][last];
                if (a >= 0 && b >= 0 && _depth[a] > _depth[b]) awkward += 3;
            }
            if (part is Potentiometer && degrees is 180) awkward += 1;
            return new Pose { Degrees = degrees, Pins = pins, Room = room, Awkwardness = awkward };
        }).ToArray();
    }

    /// <summary>The direction a pin's lead points, as a unit step.</summary>
    static GridPoint Facing(Component part, int pin)
    {
        var o = part.PinOffset(part.Pins[pin]);
        return Math.Abs(o.X) > Math.Abs(o.Y) ? new(Math.Sign(o.X), 0) : new(0, Math.Sign(o.Y));
    }

    /// <summary>Where the centre of a pin's ground symbol goes: just under the pin, or beside and under it if the pin faces sideways.</summary>
    static GridPoint GroundOffset(GridPoint pin, GridPoint facing) => facing.Y != 0
        ? pin + new GridPoint(facing.Y > 0 ? 0 : 2, 2)
        : pin + new GridPoint(facing.X, 2);

    // ----- Scoring -----

    /// <summary>How untidy a placement is. Lower is better; the unit is roughly one grid step of wire.</summary>
    public double Cost(GridPoint[] at, int[] turn)
    {
        double cost = 0;
        int n = at.Length;
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        Span<GridBox> rooms = n <= 128 ? stackalloc GridBox[n] : new GridBox[n];
        for (int i = 0; i < n; i++)
        {
            var pose = _poses[i][turn[i]];
            cost += pose.Awkwardness;
            var r = rooms[i] = pose.Room.At(at[i]);
            left = Math.Min(left, r.Left); top = Math.Min(top, r.Top);
            right = Math.Max(right, r.Right); bottom = Math.Max(bottom, r.Bottom);
        }

        // Parts keep a clear grid line between them for wires.
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            {
                double w = Math.Min(rooms[i].Right, rooms[j].Right) - Math.Max(rooms[i].Left, rooms[j].Left) + 0.9;
                if (w <= 0) continue;
                double h = Math.Min(rooms[i].Bottom, rooms[j].Bottom) - Math.Max(rooms[i].Top, rooms[j].Top) + 0.9;
                if (h > 0) cost += 6 + 5 * Math.Min(w, h) + w * h;
            }

        GridPoint Where(End e) => at[e.Part] + _poses[e.Part][turn[e.Part]].Pins[e.Pin];

        foreach (var net in _nets)
        {
            int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
            foreach (var e in net)
            {
                var p = Where(e);
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
            }
            cost += maxX - minX + 1.2 * (maxY - minY);
            foreach (var e in net)
            {
                var p = Where(e);
                var pins = _poses[e.Part][turn[e.Part]].Pins[e.Pin];
                bool lined = false;
                double toOthersX = 0, toOthersY = 0;
                foreach (var f in net)
                {
                    if (f == e) continue;
                    var q = Where(f);
                    lined |= q.X == p.X || q.Y == p.Y;
                    toOthersX += q.X - p.X; toOthersY += q.Y - p.Y;
                }
                if (!lined) cost += 1.5;
                // A pin that faces away from everything it joins needs a wire that doubles back.
                double ahead = Math.Abs(pins.X) > Math.Abs(pins.Y) ? Math.Sign(pins.X) * toOthersX : Math.Sign(pins.Y) * toOthersY;
                if (ahead < 0) cost += 2.5;
            }
        }

        // Supply pins reach up to the rail, so other parts are best kept out from above them.
        foreach (var e in _supply)
        {
            var p = Where(e);
            cost += 0.35 * (p.Y - top);
            for (int j = 0; j < n; j++)
                if (j != e.Part && rooms[j].Left <= p.X && rooms[j].Right >= p.X && rooms[j].Top < p.Y) cost += 3;
        }
        for (int i = 0; i < n; i++)
            if (Parts[i] is Battery) cost += 0.6 * (rooms[i].Left - left);

        if (_in is { } a) cost += 0.7 * (Where(a).X - left);
        if (_out is { } z) cost += 0.7 * (right - Where(z).X);
        return cost + 0.15 * (right - left) + 0.3 * (bottom - top);
    }

    // ----- Placing -----

    public (GridPoint[] At, int[] Turn) Anneal(Random random)
    {
        int n = Parts.Count;
        var at = new GridPoint[n];
        var turn = new int[n];
        // Start in signal order, spread up and down.
        for (int i = 0; i < n; i++)
        {
            var depths = _netOf[i].Where(x => x >= 0).Select(x => _depth[x]).Where(d => d < int.MaxValue).ToList();
            at[i] = new((depths.Count == 0 ? 0 : (int)(depths.Average() * 6)) + random.Next(-2, 3), random.Next(-8, 9));
            for (int t = 1; t < _poses[i].Length; t++)
                if (_poses[i][t].Awkwardness < _poses[i][turn[i]].Awkwardness) turn[i] = t;
        }

        var (bestAt, bestTurn) = ((GridPoint[])at.Clone(), (int[])turn.Clone());
        double cost = Cost(at, turn), best = cost;
        // Bigger circuits need more moves, but each costs more: cap it so the longest stays bearable.
        int steps = Math.Min(20_000 + 2_500 * n, 120_000);
        var (oldAt, oldTurn) = (new GridPoint[n], new int[n]);
        for (int step = 0; step < steps; step++)
        {
            double done = (double)step / steps, heat = 14 * Math.Pow(0.012, done);
            at.CopyTo(oldAt, 0);
            turn.CopyTo(oldTurn, 0);
            Move(random, at, turn, done);
            double next = Cost(at, turn);
            if (next <= cost || random.NextDouble() < Math.Exp((cost - next) / heat))
            {
                cost = next;
                if (cost < best - 1e-9) { best = cost; at.CopyTo(bestAt, 0); turn.CopyTo(bestTurn, 0); }
            }
            else { oldAt.CopyTo(at, 0); oldTurn.CopyTo(turn, 0); }
        }
        return (bestAt, bestTurn);
    }

    void Move(Random random, GridPoint[] at, int[] turn, double done)
    {
        int n = at.Length, i = random.Next(n);
        int reach = done < 0.5 ? 6 : 2;
        int Step() => random.Next(-reach, reach + 1);
        switch (random.Next(10))
        {
            case 0 or 1 or 2:
                at[i] += new GridPoint(Step(), Step());
                break;
            case 3 or 4 or 5 when _nets.Length > 0:
                // Line one end of a net up with another.
                var net = _nets[random.Next(_nets.Length)];
                var a = net[random.Next(net.Length)];
                var b = net[random.Next(net.Length)];
                if (a.Part == b.Part) break;
                var target = at[b.Part] + _poses[b.Part][turn[b.Part]].Pins[b.Pin];
                var pin = _poses[a.Part][turn[a.Part]].Pins[a.Pin];
                var (x, y) = (at[a.Part].X, at[a.Part].Y);
                at[a.Part] = random.Next(2) == 0 ? new(target.X - pin.X, y + (random.Next(2) == 0 ? 0 : Step()))
                                                : new(x + (random.Next(2) == 0 ? 0 : Step()), target.Y - pin.Y);
                break;
            case 6:
                turn[i] = random.Next(_poses[i].Length);
                break;
            case 7:
                int j = random.Next(n);
                (at[i], at[j]) = (at[j], at[i]);
                break;
            default:
                // Open or close a gap: shift everything on one side of a line.
                int by = random.Next(2) == 0 ? 1 : -1;
                bool across = random.Next(2) == 0;
                int line = across ? at[i].X : at[i].Y;
                for (int k = 0; k < n; k++)
                    if ((across ? at[k].X : at[k].Y) >= line)
                        at[k] += across ? new GridPoint(by, 0) : new GridPoint(0, by);
                break;
        }
    }

    // ----- Drawing -----

    /// <summary>The circuit with its parts where the placement says, ground symbols added and wires routed.</summary>
    public Circuit Build(GridPoint[] at, int[] turn, out double wiringCost)
    {
        wiringCost = 0;
        var circuit = new Circuit();
        for (int i = 0; i < at.Length; i++)
        {
            var part = circuit.Add(DesignFile.CopyPart(Parts[i], Parts[i].RefDes));
            part.Rotation = _poses[i][turn[i]].Degrees;
            part.LabelOffset = null;
            part.Position = at[i];
        }
        Pin PinAt(End e) => circuit.Components[e.Part].Pins[e.Pin];
        if (_in is { } a) circuit.InputPin = PinAt(a);
        if (_out is { } z) circuit.OutputPin = PinAt(z);

        var earthed = circuit.Components.SelectMany((c, i) => c.Pins.Where((_, p) => _netOf[i][p] == Earth)).ToList();
        foreach (var pin in earthed)
        {
            var ground = circuit.Add(new Ground());
            var facing = Facing(pin.Owner, pin.Owner.Pins.ToList().IndexOf(pin));
            ground.Position = pin.Owner.Position + GroundOffset(pin.Owner.PinOffset(pin), facing);
        }
        // Keep a ground that nothing was wired to, so Run still reports it.
        if (earthed.Count == 0 && _hasGround) circuit.Add(new Ground());

        // Top left of the drawing at (4, 4), like the demos, with room above for the rail.
        if (circuit.Components.Count > 0)
        {
            var rooms = circuit.Components.Select(c => GridBox.Body(c).Union(GridBox.Label(c)).At(c.Position)).ToList();
            var shift = new GridPoint(4 - (int)Math.Floor(rooms.Min(r => r.Left)), 6 - (int)Math.Floor(rooms.Min(r => r.Top)));
            foreach (var c in circuit.Components) c.Position += shift;
        }

        var router = new WireRouter(circuit);
        var symbols = circuit.Components.OfType<Ground>().ToList();
        for (int i = 0; i < earthed.Count; i++) router.Join([earthed[i], symbols[i].Pin]);
        foreach (var net in _nets.OrderBy(Span)) router.Join(net.Select(PinAt).ToList());
        if (_supply.Length > 0) router.JoinRail(_supply.Select(PinAt).ToList());
        wiringCost = router.Cost;
        return circuit;

        int Span(End[] net)
        {
            var ends = net.Select(e => PinAt(e).Owner.PinLocation(PinAt(e))).ToList();
            return ends.Max(p => p.X) - ends.Min(p => p.X) + ends.Max(p => p.Y) - ends.Min(p => p.Y);
        }
    }
}
