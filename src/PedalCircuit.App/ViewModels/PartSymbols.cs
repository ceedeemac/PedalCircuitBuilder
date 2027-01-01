using System.Windows;
using System.Windows.Media;
using PedalCircuit.Core;

namespace PedalCircuit.App.ViewModels;

/// <summary>
/// Schematic symbols for each part, drawn around the part's centre with one grid unit = 20 px,
/// so the pin offsets from Core (such as -2, 0) land on the ends of the leads (-40, 0).
/// Each symbol has stroked lines and an optional filled shape (a diode's triangle, a transistor's arrow).
/// </summary>
public static class PartSymbols
{
    public const double Unit = 20;

    public static (string Lines, string Fill) For(Component part) => part switch
    {
        Resistor => (ResistorLines, ""),
        Capacitor => ("M-40,0 L-5,0 M-5,-14 L-5,14 M5,-14 L5,14 M5,0 L40,0", ""),
        Inductor => ("M-40,0 L-24,0 A6,6 0 0 1 -12,0 A6,6 0 0 1 0,0 A6,6 0 0 1 12,0 A6,6 0 0 1 24,0 L40,0", ""),
        Potentiometer => (ResistorLines + " M0,-40 L0,-17", "M0,-9 L-5,-19 L5,-19 Z"),
        Diode => ("M-40,0 L-10,0 M10,0 L40,0 M10,-12 L10,12", "M-10,-12 L-10,12 L10,0 Z"),
        NpnTransistor => (BjtLines, "M25,30.4 L14.97,29.34 L19.83,21.76 Z"),          // arrow out of the emitter
        PnpTransistor => (BjtLines, "M5,17.6 L10.17,26.24 L15.03,18.66 Z"),           // arrow into the emitter
        Jfet => (JfetLines, "M-4,0 L-14,-5 L-14,5 Z"),   // arrow into the channel: N-channel
        PJfet => (JfetLines, "M-14,0 L-4,-5 L-4,5 Z"),   // arrow out of the channel: P-channel
        OpAmp => (OpAmpLines, ""),
        Delay => (DelayLines, ""),
        Lfo => (LfoLines, ""),
        Battery => ("M0,-40 L0,-6 M-16,-6 L16,-6 M-8,6 L8,6 M0,6 L0,40 M18,-18 L26,-18 M22,-22 L22,-14", ""),
        Ground => ("M0,-20 L0,0 M-14,0 L14,0 M-9,6 L9,6 M-4,12 L4,12", ""),
        Block b => (BlockLines(b), ""),
        _ =>("M-40,0 L40,0 M-20,-14 L20,-14 L20,14 L-20,14 Z", ""),
    };

    /// <summary>
    /// The area that grabs the part: just the body, so the rest of the 120 x 120 box lets clicks
    /// through to wires that pass near it.
    /// </summary>
    public static string HitArea(Component part) => part switch
    {
        Block b => BlockBody(b),
        Potentiometer => "M-28,-14 L28,-14 L28,14 L-28,14 Z M-8,-28 L8,-28 L8,-14 L-8,-14 Z",
        Bjt or JfetBase => "M-18,-24 L24,-24 L24,24 L-18,24 Z",
        OpAmp => "M-26,-36 L30,0 L-26,36 Z",
        Delay => "M-28,-22 L28,-22 L28,22 L-28,22 Z",
        Lfo => "M-20,-20 L20,-20 L20,20 L-20,20 Z",
        Battery => "M-20,-14 L20,-14 L20,14 L-20,14 Z",
        Ground => "M-16,-6 L16,-6 L16,16 L-16,16 Z",
        _ => "M-28,-14 L28,-14 L28,14 L-28,14 Z",
    };

    const string ResistorLines = "M-40,0 L-24,0 L-20,-8 L-12,8 L-4,-8 L4,8 L12,-8 L20,8 L24,0 L40,0";
    const string JfetLines = "M-4,-22 L-4,22 M-4,-14 L40,-14 L40,-40 M-4,14 L40,14 L40,40 M-40,0 L-4,0";
    const string BjtLines = "M-40,0 L-10,0 M-10,-16 L-10,16 M-10,-8 L40,-40 M-10,8 L40,40";

    // Triangle with - above +, output on the right, V+ above and V- below. Leads stop at the triangle's edges.
    const string OpAmpLines = "M-26,-36 L-26,36 L30,0 Z M-40,-20 L-26,-20 M-40,20 L-26,20 M30,0 L40,0 M0,-40 L0,-19 M0,40 L0,19 " +
                              "M-21,-20 L-13,-20 M-21,20 L-13,20 M-17,16 L-17,24";

    // A box with a tall pulse and, after it, a smaller copy.
    const string DelayLines = "M-28,-22 L28,-22 L28,22 L-28,22 Z M-40,0 L-28,0 M28,0 L40,0 M0,-40 L0,-22 M0,22 L0,40 " +
                              "M-22,12 L-14,12 L-14,-12 L-6,-12 L-6,12 L6,12 L6,0 L14,0 L14,12 L22,12";

    // A circle with one wave of a sine in it.
    const string LfoLines = "M-20,0 A20,20 0 0 1 20,0 A20,20 0 0 1 -20,0 M20,0 L40,0 M0,20 L0,40 " +
                            "M-12,0 C-8,-14 -4,-14 0,0 C4,14 8,14 12,0";

    /// <summary>
    /// Where the name and value go, relative to the centre, before rotation:
    /// below a horizontal part, left of a battery, top left of a transistor. Null for none.
    /// </summary>
    public static Vector? LabelAnchor(Component part) => part switch
    {
        Ground => null,
        Block b => new Vector(0, b.HalfHeight * Unit + 18),
        Battery => new Vector(-30, 0),
        Bjt or JfetBase => new Vector(-30, -30),
        OpAmp => new Vector(30, 32),
        Delay or Lfo => new Vector(20, 37),
        _ => new Vector(0, 28),
    };

    static string N(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A block's box, sized to its pins.</summary>
    static string BlockBody(Block b)
    {
        double x = b.HalfWidth * Unit, y = b.HalfHeight * Unit;
        return $"M{N(-x)},{N(-y)} L{N(x)},{N(-y)} L{N(x)},{N(y)} L{N(-x)},{N(y)} Z";
    }

    /// <summary>A block: its box, with a short lead from the box out to each pin.</summary>
    static string BlockLines(Block b)
    {
        var sb = new System.Text.StringBuilder(BlockBody(b));
        double w = b.HalfWidth * Unit, h = b.HalfHeight * Unit;
        foreach (var pin in b.Pins)
        {
            double px = pin.Offset.X * Unit, py = pin.Offset.Y * Unit;
            // The lead runs from the pin straight in to the nearest edge of the box.
            var (ex, ey) = Math.Abs(pin.Offset.X) > b.HalfWidth ? (Math.Sign(px) * w, py) : (px, Math.Sign(py) * h);
            sb.Append($" M{N(px)},{N(py)} L{N(ex)},{N(ey)}");
        }
        return sb.ToString();
    }

    /// <summary>The path text turned by the part's rotation and moved so the part's centre sits at <paramref name="centre"/>.</summary>
    public static Geometry Place(string data, int rotation, Point centre)
    {
        if (string.IsNullOrEmpty(data)) return Geometry.Empty;
        var transform = new TransformGroup();
        transform.Children.Add(new RotateTransform(rotation));
        transform.Children.Add(new TranslateTransform(centre.X, centre.Y));
        var group = new GeometryGroup { Transform = transform };
        group.Children.Add(Geometry.Parse(data));
        group.Freeze();
        return group;
    }
}
