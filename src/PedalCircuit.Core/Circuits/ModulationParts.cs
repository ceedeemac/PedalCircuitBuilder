using System.Globalization;

namespace PedalCircuit.Core;

/// <summary>
/// An ideal delay: OUT repeats what IN did a moment ago, for echo, chorus, flanger and vibrato.
/// Each volt on MOD makes the delay <see cref="ModPerVolt"/> longer, so an LFO there sweeps it.
/// </summary>
/// <remarks>
/// ngspice has no delay whose time can change while it runs, so the output is an "external" source
/// that NgSpiceEngine works out from the input's history. See <see cref="DelayLine"/>.
/// It passes the changes around the input's resting voltage, so OUT rests at GND whatever the bias
/// on IN. It adds no noise or treble loss, unlike a real bucket-brigade chip.
/// </remarks>
public sealed class Delay : Component
{
    public const double MinSeconds = 0.5e-3;
    public const double MaxSeconds = 2;

    /// <summary>How much longer each volt on MOD makes the delay, as a fraction of its set time.</summary>
    public const double ModPerVolt = 0.1;

    public Delay(string refDes, double seconds = 8e-3) : base(refDes)
    {
        Seconds = seconds;
        In = AddPin("IN", -2, 0);
        Out = AddPin("OUT", 2, 0);
        Mod = AddPin("MOD", 0, -2);
        Gnd = AddPin("GND", 0, 2);
    }

    public Pin In { get; }
    public Pin Out { get; }
    public Pin Mod { get; }
    public Pin Gnd { get; }

    /// <summary>The delay with nothing on MOD.</summary>
    public double Seconds { get; set; }

    /// <summary>The delay with a voltage on MOD. It stays between a tenth and three times the set time.</summary>
    public static double SecondsAt(double seconds, double modVolts) =>
        seconds * Math.Clamp(1 + ModPerVolt * modVolts, 0.1, 3);

    public override string SpicePrefix => "V";

    public override IEnumerable<string> ToSpiceLines(Func<Pin, string> netOf)
    {
        string gnd = netOf(Gnd), inside = $"{SpiceName}_int";
        yield return new DelayLine(SpiceName, netOf(In), netOf(Mod), gnd, Seconds).ToComment();
        yield return $"{SpiceName} {inside} {gnd} DC 0 external";
        yield return $"R{SpiceName}_out {inside} {netOf(Out)} 1k";
        yield return $"R{SpiceName}_in {netOf(In)} {gnd} 1Meg";
        yield return $"R{SpiceName}_mod {netOf(Mod)} {gnd} 1Meg";
    }

    public override IEnumerable<(Pin A, Pin B)> DcPaths => [(In, Gnd), (Mod, Gnd), (Out, Gnd)];

    /// <summary>Without a wire, MOD rests at GND and the delay keeps its set time.</summary>
    public override bool IsOptional(Pin pin) => pin == Mod;

    public override IEnumerable<string> Validate()
    {
        if (!(Seconds is >= MinSeconds and <= MaxSeconds))
            yield return $"{RefDes} needs a delay from 0.5m (half a millisecond) to 2 seconds, not {Seconds.ToString("0.######", CultureInfo.InvariantCulture)}.";
    }
}

/// <summary>
/// A low-frequency oscillator: a slow sine wave, <see cref="Swing"/> volts each way around GND.
/// Wire it to a <see cref="Delay"/>'s MOD pin, through a pot for a DEPTH knob.
/// </summary>
public sealed class Lfo : Component
{
    public const double MinHertz = 0.05;
    public const double MaxHertz = 20;

    /// <summary>How far the wave swings above and below GND, in volts.</summary>
    public const double Swing = 3;

    public Lfo(string refDes, double hertz = 0.8) : base(refDes)
    {
        Hertz = hertz;
        Out = AddPin("OUT", 2, 0);
        Gnd = AddPin("GND", 0, 2);
    }

    public Pin Out { get; }
    public Pin Gnd { get; }

    /// <summary>The rate, in waves per second.</summary>
    public double Hertz { get; set; }

    public override string SpicePrefix => "V";

    public override IEnumerable<string> ToSpiceLines(Func<Pin, string> netOf)
    {
        yield return $"{SpiceName} {SpiceName}_int {netOf(Gnd)} SIN(0 {SpiceValue.Format(Swing)} {SpiceValue.Format(Hertz)})";
        yield return $"R{SpiceName}_out {SpiceName}_int {netOf(Out)} 1k";
    }

    public override IEnumerable<(Pin A, Pin B)> DcPaths => [(Out, Gnd)];

    public override IEnumerable<string> Validate()
    {
        if (!(Hertz is >= MinHertz and <= MaxHertz))
            yield return $"{RefDes} needs a rate from 0.05 to 20 Hz, not {Hertz.ToString("0.######", CultureInfo.InvariantCulture)}.";
    }
}

/// <summary>
/// What the simulator needs to know to run one <see cref="Delay"/>: its external source, and the nets
/// that hold its input, its MOD voltage and its ground. It travels in the deck as a comment line.
/// </summary>
public sealed record DelayLine(string Source, string InNet, string ModNet, string GroundNet, double Seconds)
{
    const string Tag = "*delay";

    public string ToComment() =>
        $"{Tag} {Source} {InNet} {ModNet} {GroundNet} {Seconds.ToString("R", CultureInfo.InvariantCulture)}";

    /// <summary>Every delay in a deck.</summary>
    public static IReadOnlyList<DelayLine> In(string deck) =>
    [
        .. deck.Split('\n')
            .Select(l => l.Trim().Split(' '))
            .Where(w => w.Length == 6 && w[0] == Tag)
            .Select(w => new DelayLine(w[1], w[2], w[3], w[4], double.Parse(w[5], CultureInfo.InvariantCulture))),
    ];
}
