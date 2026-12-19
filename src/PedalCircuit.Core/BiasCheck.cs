using System.Globalization;

namespace PedalCircuit.Core;

public enum BiasState
{
    /// <summary>Biased in its active region: it can amplify.</summary>
    Ok,
    /// <summary>The base-emitter junction isn't forward biased, so no collector current flows.</summary>
    CutOff,
    /// <summary>Fully on: the collector sits almost at the emitter, so the output can't swing.</summary>
    Saturated,
    /// <summary>A pin's DC voltage wasn't available (the operating point failed or a pin isn't connected).</summary>
    Unknown,
}

/// <summary>One transistor's DC operating point and what it means, in plain words.</summary>
public sealed record TransistorBias(
    Bjt Transistor, double Vb, double Vc, double Ve, double Vbe, double Vce, BiasState State, string Summary, string Hint)
{
    public bool IsFlagged => State is BiasState.CutOff or BiasState.Saturated;
}

/// <summary>
/// Checks each transistor's DC operating point, the most common reason a pedal sounds wrong,
/// and picks which pin of each net carries the bias overlay's voltage tag. Uses only node voltages,
/// so it works with any simulator that reports them.
/// </summary>
public static class BiasCheck
{
    /// <summary>Below this a silicon transistor's base-emitter junction barely conducts: cut off.</summary>
    public const double CutOffVbe = 0.5;

    /// <summary>Below this the collector has run out of room above the emitter: saturated.</summary>
    public const double SaturatedVce = 0.3;

    static string V(double v) => v.ToString("0.00", CultureInfo.InvariantCulture) + " V";

    /// <summary>The DC voltage on a net, or null if the simulator didn't report it. Ground is always 0 V.</summary>
    public static double? VoltageOf(string net, IReadOnlyDictionary<string, double> dcVoltages) =>
        net == Netlister.GroundNet ? 0 : dcVoltages.TryGetValue(net, out var v) ? v : null;

    /// <summary>Checks every transistor in the circuit, in the order they were added.</summary>
    public static IReadOnlyList<TransistorBias> Analyze(
        Circuit circuit, IReadOnlyDictionary<Pin, string> netOf, IReadOnlyDictionary<string, double> dcVoltages)
    {
        double? supply = VoltageOf(Netlister.SupplyNet, dcVoltages);
        var results = new List<TransistorBias>();
        foreach (var q in circuit.Components.OfType<Bjt>())
        {
            double? Vof(Pin p) => netOf.TryGetValue(p, out var net) ? VoltageOf(net, dcVoltages) : null;
            if (Vof(q.Base) is not { } vb || Vof(q.Collector) is not { } vc || Vof(q.Emitter) is not { } ve)
            {
                results.Add(new TransistorBias(q, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, BiasState.Unknown,
                    $"{q.RefDes}: no DC voltages to check.", "Press Run once the circuit simulates."));
                continue;
            }
            results.Add(Judge(q, vb, vc, ve, supply));
        }
        return results;
    }

    /// <summary>
    /// Judges one transistor from its pin voltages. For a PNP every voltage difference is flipped,
    /// so Vbe and Vce are positive when it is biased on, just as for an NPN.
    /// </summary>
    public static TransistorBias Judge(Bjt q, double vb, double vc, double ve, double? supply = null)
    {
        bool pnp = q is PnpTransistor;
        double vbe = pnp ? ve - vb : vb - ve;
        double vce = pnp ? ve - vc : vc - ve;
        string name = q.RefDes;

        if (vbe < CutOffVbe)
        {
            string hint = pnp
                ? "Bring the base about 0.6 V below the emitter: a smaller resistor from the base to ground, or a bigger one from the supply to the base."
                : "Bring the base about 0.6 V above the emitter: a smaller resistor from the supply to the base, or a bigger one from the base to ground.";
            return new(q, vb, vc, ve, vbe, vce, BiasState.CutOff,
                $"{name} is cut off: base-emitter is {V(vbe)}, under the {V(CutOffVbe)} a silicon transistor needs to turn on, so it passes no signal.",
                hint);
        }

        if (vce < SaturatedVce)
        {
            string hint = pnp
                ? "It is turned on too hard. Raise the base voltage (a bigger resistor from the base to ground), or use a smaller collector resistor."
                : "It is turned on too hard. Lower the base voltage (a bigger resistor from the supply to the base), or use a smaller collector resistor.";
            return new(q, vb, vc, ve, vbe, vce, BiasState.Saturated,
                $"{name} is saturated: the collector is only {V(vce)} from the emitter, so the output has no room to swing.",
                hint);
        }

        string where = supply is { } s && Math.Abs(s) > 1e-9
            ? $"collector at {V(vc)}, {Math.Abs(vc / s):P0} of the {V(Math.Abs(s))} supply"
            : $"collector at {V(vc)}";
        return new(q, vb, vc, ve, vbe, vce, BiasState.Ok,
            $"{name} is biased on: {where}, Vce {V(vce)}.",
            "Near half the supply gives the most clean swing; closer to either end clips sooner on one side.");
    }

    /// <summary>
    /// The pin that shows each net's voltage tag on the canvas. Ground gets none (it is 0 V).
    /// A transistor pin is preferred, then a diode pin, so base, collector and emitter read at a glance.
    /// </summary>
    public static IReadOnlyDictionary<string, Pin> LabelPins(Circuit circuit, IReadOnlyDictionary<Pin, string> netOf)
    {
        static int Rank(Pin p) => p.Owner switch { Bjt => 0, Diode => 1, Ground => 9, _ => 2 };

        var result = new Dictionary<string, Pin>();
        foreach (var pin in circuit.Components.SelectMany(c => c.Pins))
        {
            if (!netOf.TryGetValue(pin, out var net) || net == Netlister.GroundNet) continue;
            if (!result.TryGetValue(net, out var best) || Rank(pin) < Rank(best)) result[net] = pin;
        }
        return result;
    }
}
