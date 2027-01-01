using System.Globalization;
using System.Text;

namespace PedalCircuit.Core;

/// <summary>
/// Writes the parts of a SPICE deck that come from the signal, not the drawing:
/// the stacked SIN sources and the .tran line. The circuit lines come from the
/// drawing, through <see cref="Netlister"/>.
/// </summary>
public static class DeckWriter
{
    public const int SampleRate = 48_000;

    /// <summary>Makes ngspice report on an even grid, one point per sample.</summary>
    public const string EvenGrid = ".options INTERP";

    static string F(double v) => v.ToString("G6", CultureInfo.InvariantCulture);

    /// <summary>
    /// One SIN source per partial, in series from ground up to <paramref name="topNet"/>,
    /// so their voltages add. SIN(offset amplitude freq delay theta phase).
    /// </summary>
    public static IEnumerable<string> InputSources(Signal signal, string topNet = "in")
    {
        signal.Validate();
        var n = signal.Partials.Count;
        for (int i = 0; i < n; i++)
        {
            var p = signal.Partials[i];
            string lower = i == 0 ? "0" : $"in_{i}";
            string upper = i == n - 1 ? topNet : $"in_{i + 1}";
            yield return $"V{i + 1} {upper} {lower} SIN(0 {F(p.Amplitude)} {F(p.FrequencyHz)} {F(p.DelaySec)} {F(p.DecayPerSec)} {F(p.PhaseDeg)})";
        }
    }

    /// <summary>Transient analysis sampled on a 48 kHz grid for the note length.</summary>
    public static IEnumerable<string> Analysis(Signal signal)
    {
        yield return EvenGrid;
        yield return $".tran {F(1.0 / SampleRate)} {F(signal.NoteLengthSec)}";
    }

    /// <summary>Netlists a drawn circuit and assembles the full deck. Throws <see cref="NetlistException"/> if the circuit has problems.</summary>
    public static string Build(string title, Circuit circuit, Signal signal)
    {
        var netlist = Netlister.Build(circuit);
        if (!netlist.IsValid) throw new NetlistException(netlist.Problems);
        return Build(title, netlist.Lines, signal);
    }

    /// <summary>Assembles a full deck from a title, circuit lines and the signal.</summary>
    public static string Build(string title, IEnumerable<string> circuitLines, Signal signal)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"* Pedal Circuit Builder: {title}");
        foreach (var l in InputSources(signal)) sb.AppendLine(l);
        foreach (var l in circuitLines) sb.AppendLine(l);
        foreach (var l in Analysis(signal)) sb.AppendLine(l);
        sb.AppendLine(".end");
        return sb.ToString();
    }
}
