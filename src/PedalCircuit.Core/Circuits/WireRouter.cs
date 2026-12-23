namespace PedalCircuit.Core;

/// <summary>
/// Wires a placed circuit one net at a time, along grid lines, around parts and across other nets
/// only at right angles. Each net grows as a tree: every new pin takes the cheapest path to it.
/// </summary>
sealed class WireRouter
{
    const double StepCost = 1, BendCost = 2, CrossingCost = 6, LabelCost = 2, FourWayCost = 8, FailedCost = 60;
    const int Margin = 5;

    static readonly GridPoint[] Ways = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];

    readonly Circuit _circuit;
    readonly GridPoint _origin;
    readonly int _width, _height;
    readonly bool[] _solid, _label;
    readonly Pin?[] _pinAt;
    readonly int[] _across, _down;      // the net running through a point sideways or up and down, 0 for none
    readonly int[] _corner;             // the net with a bend, a junction or an end at a point
    readonly int _railRow;
    int _net;

    /// <summary>How untidy the wires are so far: length, bends, crossings, and a lot for any that couldn't be routed.</summary>
    public double Cost { get; private set; }

    public WireRouter(Circuit circuit)
    {
        _circuit = circuit;
        var boxes = circuit.Components.Select(c => (Part: c, Body: GridBox.Body(c).At(c.Position), Label: GridBox.Label(c).At(c.Position))).ToList();
        var pins = circuit.Components.SelectMany(c => c.Pins).ToList();
        var all = boxes.Select(b => b.Body).Concat(pins.Select(Location).Select(p => new GridBox(p.X, p.Y, p.X, p.Y)))
            .DefaultIfEmpty(default).Aggregate((a, b) => a.Union(b));
        _railRow = (int)Math.Floor(all.Top) - 1;
        _origin = new((int)Math.Floor(all.Left) - Margin, (int)Math.Floor(all.Top) - Margin);
        _width = (int)Math.Ceiling(all.Right) + Margin - _origin.X + 1;
        _height = (int)Math.Ceiling(all.Bottom) + Margin - _origin.Y + 1;

        int size = _width * _height;
        _solid = new bool[size]; _label = new bool[size]; _pinAt = new Pin?[size];
        _across = new int[size]; _down = new int[size]; _corner = new int[size];
        foreach (var (part, body, label) in boxes)
            for (int i = 0; i < size; i++)
            {
                if (body.Holds(PointAt(i))) _solid[i] = true;
                if (part is not Ground && label.Holds(PointAt(i))) _label[i] = true;
            }
        foreach (var marked in new[] { circuit.InputPin, circuit.OutputPin }.OfType<Pin>())
        {
            var tag = GridBox.Tag(marked);
            for (int i = 0; i < size; i++) if (tag.Holds(PointAt(i))) _label[i] = true;
        }
        foreach (var p in pins) { _pinAt[IndexOf(Location(p))] = p; _solid[IndexOf(Location(p))] = false; }
    }

    static GridPoint Location(Pin p) => p.Owner.PinLocation(p);
    int IndexOf(GridPoint p) => (p.Y - _origin.Y) * _width + p.X - _origin.X;
    GridPoint PointAt(int i) => new(i % _width + _origin.X, i / _width + _origin.Y);
    bool Inside(GridPoint p) => p.X >= _origin.X && p.Y >= _origin.Y && p.X < _origin.X + _width && p.Y < _origin.Y + _height;

    /// <summary>Joins the supply pins, preferring to run along one row above the parts.</summary>
    public void JoinRail(IReadOnlyList<Pin> pins) => Join(pins.OrderBy(p => Location(p).X).ToList(), rail: true);

    /// <summary>Wires these pins into one net.</summary>
    public void Join(IReadOnlyList<Pin> pins) => Join(pins, rail: false);

    void Join(IReadOnlyList<Pin> pins, bool rail)
    {
        _net++;
        var links = new Dictionary<int, HashSet<int>> { [IndexOf(Location(pins[0]))] = [] };
        var done = new HashSet<Pin> { pins[0] };
        // Two pins on the same spot are already touching, but still need a wire to be joined.
        var waiting = pins.Skip(1).ToHashSet();
        while (waiting.Count > 0)
        {
            var path = FindPath(links, waiting, rail);
            if (path is null)
            {
                foreach (var p in pins.Where(waiting.Contains)) { _circuit.Connect(pins[0], p); Cost += FailedCost; }
                return;
            }
            var reached = _pinAt[path[^1]]!;
            var tail = FollowToPin(links, path[0], done);
            for (int i = 1; i < path.Count; i++)
            {
                links.TryAdd(path[i], []);
                links[path[i - 1]].Add(path[i]);
                links[path[i]].Add(path[i - 1]);
            }
            foreach (var i in path) Mark(i, links[i]);

            // From the pin it already reaches, along the tree, then out to the new pin.
            var from = _pinAt[tail[0]]!;
            AddWire(from, reached, WireRoute.Corners(tail.Concat(path.Skip(1)).Select(PointAt)));
            done.Add(reached);
            waiting.Remove(reached);
        }
    }

    /// <summary>Records what this net uses at a point, so later nets cross it squarely or go round.</summary>
    void Mark(int i, HashSet<int> links)
    {
        bool across = links.Any(l => Math.Abs(l - i) == 1), down = links.Any(l => Math.Abs(l - i) == _width);
        if (across) _across[i] = _net;
        if (down) _down[i] = _net;
        if ((across && down) || links.Count == 1) _corner[i] = _net;
    }

    /// <summary>The way back along the net's tree from a point to the nearest pin already on it, pin first.</summary>
    List<int> FollowToPin(Dictionary<int, HashSet<int>> links, int start, HashSet<Pin> done)
    {
        var cameFrom = new Dictionary<int, int> { [start] = -1 };
        var queue = new Queue<int>([start]);
        while (queue.TryDequeue(out var i))
        {
            if (_pinAt[i] is { } pin && done.Contains(pin))
            {
                var way = new List<int>();
                for (int k = i; k != -1; k = cameFrom[k]) way.Add(k);
                return way;
            }
            foreach (var next in links[i]) if (cameFrom.TryAdd(next, i)) queue.Enqueue(next);
        }
        throw new InvalidOperationException("A net's tree always holds one of its pins.");
    }

    /// <summary>The cheapest path from anywhere on the net's tree to any pin still waiting, or null.</summary>
    List<int>? FindPath(Dictionary<int, HashSet<int>> links, HashSet<Pin> waiting, bool rail)
    {
        // A state is a point and the way the wire was going when it got there.
        int states = _width * _height * 4;
        var cost = new double[states];
        Array.Fill(cost, double.MaxValue);
        var cameFrom = new int[states];
        var queue = new PriorityQueue<int, double>();

        foreach (var (i, used) in links)
            for (int way = 0; way < 4; way++)
            {
                var next = PointAt(i) + Ways[way];
                if (Inside(next) && used.Contains(IndexOf(next))) continue;
                // Count a pin's own lead: four lines meeting at a point look like a crossing.
                int lines = used.Count + (_pinAt[i] is null ? 0 : 1);
                double start = lines >= 3 ? FourWayCost : 0;
                // Turning off a wire is a bend, but carrying straight on from a pin isn't.
                if (_pinAt[i] is { } pin && used.Count == 0 && IsAcross(way) != WireRoute.IsHorizontal(pin)) start += BendCost;
                int s = i * 4 + way;
                cost[s] = start; cameFrom[s] = -1;
                queue.Enqueue(s, start);
            }

        while (queue.TryDequeue(out var s, out var soFar))
        {
            if (soFar > cost[s]) continue;
            int i = s / 4, way = s % 4;
            if (_pinAt[i] is { } here && waiting.Contains(here) && cameFrom[s] != -1)
            {
                Cost += soFar;
                var path = new List<int>();
                for (int k = s; k != -1; k = cameFrom[k]) if (path.Count == 0 || path[^1] != k / 4) path.Add(k / 4);
                path.Reverse();
                return path;
            }

            var p = PointAt(i) + Ways[way];
            if (!Inside(p)) continue;
            int next = IndexOf(p);
            if (_solid[next] || links.ContainsKey(next)) continue;
            bool target = _pinAt[next] is { } pinThere && waiting.Contains(pinThere);
            if (_pinAt[next] is not null && !target) continue;
            // Other nets: never along them or through their corners, only squarely across.
            int along = IsAcross(way) ? _across[next] : _down[next], over = IsAcross(way) ? _down[next] : _across[next];
            if (along != 0 || _corner[next] != 0) continue;

            double step = StepCost;
            if (rail) step = p.Y == _railRow ? 0.4 : IsAcross(way) ? 2 : 1;
            if (_label[next]) step += LabelCost;
            if (over != 0) step += CrossingCost;
            if (target && IsAcross(way) != WireRoute.IsHorizontal(_pinAt[next]!)) step += BendCost;

            for (int turn = 0; turn < 4; turn++)
            {
                if (turn == (way + 2) % 4) continue;
                if (turn != way && over != 0) continue;   // no bends on top of another net
                double total = soFar + step + (turn == way || target ? 0 : BendCost);
                int t = next * 4 + turn;
                if (total >= cost[t]) continue;
                cost[t] = total; cameFrom[t] = s;
                queue.Enqueue(t, total);
            }
        }
        return null;
    }

    static bool IsAcross(int way) => way % 2 == 0;

    /// <summary>Adds the wire with the fewest bends that still draws exactly this path.</summary>
    void AddWire(Pin from, Pin to, List<GridPoint> corners)
    {
        var wire = _circuit.Connect(from, to);
        if (corners.Count <= 2) return;   // in line: drawn as a straight line without any

        wire.Bends.AddRange(corners.Skip(1).Take(corners.Count - 2));
        for (int i = wire.Bends.Count - 1; i >= 0 && wire.Bends.Count > 1; i--)
        {
            var bend = wire.Bends[i];
            wire.Bends.RemoveAt(i);
            if (!WireRoute.Corners(WireRoute.Points(wire)).SequenceEqual(corners)) wire.Bends.Insert(i, bend);
        }
    }
}
