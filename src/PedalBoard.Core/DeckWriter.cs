using System.Globalization;
using System.Text;

namespace PedalBoard.Core;

/// <summary>
/// Writes the parts of a SPICE deck that come from the signal, not the drawing:
/// the stacked SIN sources and the .tran line. The netlister (from the canvas) will
/// supply the circuit lines in a later step.
/// </summary>
public static class DeckWriter
{
    public const int SampleRate = 48_000;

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
        yield return ".options INTERP";
        yield return $".tran {F(1.0 / SampleRate)} {F(signal.NoteLengthSec)}";
    }

    /// <summary>Assembles a full deck from a title, circuit lines and the signal.</summary>
    public static string Build(string title, IEnumerable<string> circuitLines, Signal signal)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"* Pedal Board Builder: {title}");
        foreach (var l in InputSources(signal)) sb.AppendLine(l);
        foreach (var l in circuitLines) sb.AppendLine(l);
        foreach (var l in Analysis(signal)) sb.AppendLine(l);
        sb.AppendLine(".end");
        return sb.ToString();
    }
}
