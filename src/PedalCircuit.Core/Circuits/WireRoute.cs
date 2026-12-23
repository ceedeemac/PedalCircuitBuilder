namespace PedalCircuit.Core;

/// <summary>
/// The path a wire takes on the grid. The canvas draws wires with it, and <see cref="AutoLayout"/>
/// uses it to place as few bends as it can.
/// </summary>
public static class WireRoute
{
    /// <summary>True when the pin's lead runs across the page, so a wire leaves it sideways.</summary>
    public static bool IsHorizontal(Pin pin)
    {
        var o = pin.Owner.PinOffset(pin);
        return Math.Abs(o.X) > Math.Abs(o.Y);
    }

    /// <summary>
    /// Every corner the wire passes through: pin, corners and bends, pin. The wire leaves the
    /// first pin the way it faces, arrives at the last the way it faces, and goes across first
    /// between bends. There are always two stretches between one stop and the next, and either
    /// can have no length.
    /// </summary>
    public static IReadOnlyList<GridPoint> Points(
        GridPoint from, bool leaveAcross, GridPoint to, bool arriveAcross, IReadOnlyList<GridPoint> bends)
    {
        var stops = new List<GridPoint>(bends.Count + 2) { from };
        stops.AddRange(bends);
        stops.Add(to);

        var points = new List<GridPoint> { from };
        for (int i = 0; i < stops.Count - 1; i++)
        {
            var (a, b) = (stops[i], stops[i + 1]);
            bool acrossFirst = i == 0 ? leaveAcross : i == stops.Count - 2 ? !arriveAcross : true;
            points.Add(acrossFirst ? new(b.X, a.Y) : new(a.X, b.Y));
            points.Add(b);
        }
        return points;
    }

    /// <summary>The path of a wire in a circuit.</summary>
    public static IReadOnlyList<GridPoint> Points(Wire wire) => Points(
        wire.From.Owner.PinLocation(wire.From), IsHorizontal(wire.From),
        wire.To.Owner.PinLocation(wire.To), IsHorizontal(wire.To), wire.Bends);

    /// <summary>
    /// True for a wire with no bends whose pins are in line, with neither facing away from the other:
    /// it can be a plain straight line.
    /// </summary>
    public static bool IsStraight(Wire wire)
    {
        var (a, b) = (wire.From.Owner.PinLocation(wire.From), wire.To.Owner.PinLocation(wire.To));
        if (wire.Bends.Count > 0 || a == b || (a.X != b.X && a.Y != b.Y)) return false;
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var (out1, out2) = (wire.From.Owner.PinOffset(wire.From), wire.To.Owner.PinOffset(wire.To));
        // Only the way a pin's lead runs matters: (2, -2) is a lead going up.
        int Ahead(GridPoint o) => Math.Abs(o.X) > Math.Abs(o.Y) ? o.X * dx : o.Y * dy;
        return Ahead(out1) >= 0 && Ahead(out2) <= 0;
    }

    /// <summary>The path with repeated points and points along a straight stretch left out.</summary>
    public static List<GridPoint> Corners(IEnumerable<GridPoint> path)
    {
        var result = new List<GridPoint>();
        foreach (var p in path)
        {
            if (result.Count > 0 && result[^1] == p) continue;
            if (result.Count > 1 && IsBetween(result[^2], result[^1], p)) result[^1] = p;
            else result.Add(p);
        }
        return result;
    }

    static bool IsBetween(GridPoint a, GridPoint b, GridPoint c) =>
        (a.X == b.X && b.X == c.X && (b.Y - a.Y) * (c.Y - b.Y) > 0) ||
        (a.Y == b.Y && b.Y == c.Y && (b.X - a.X) * (c.X - b.X) > 0);
}
