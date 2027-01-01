using System.Globalization;
using System.Text;

namespace PedalCircuit.Core;

/// <summary>What a steady tone looked like after the circuit. Voltages are around the output's DC level.</summary>
/// <param name="InputPeak">The tone's peak going in, in volts.</param>
/// <param name="OutputRms">The output's RMS level, in volts.</param>
/// <param name="GainDb">Output RMS against input RMS.</param>
/// <param name="HighPeak">How far the output swings above its DC level.</param>
/// <param name="LowPeak">How far it swings below, as a positive number.</param>
/// <param name="DistortionPercent">Harmonics 2 to 10 together, against the fundamental (THD).</param>
/// <param name="SecondPercent">The 2nd harmonic against the fundamental.</param>
/// <param name="ThirdPercent">The 3rd harmonic against the fundamental.</param>
public sealed record ToneResult(double InputPeak, double OutputRms, double GainDb, double HighPeak, double LowPeak,
    double DistortionPercent, double SecondPercent, double ThirdPercent);

/// <summary>How far a delay's time moved while its LFO went round.</summary>
public sealed record DelaySweep(string Name, double ShortestSec, double LongestSec);

/// <summary>A net's DC voltage and the pins on it.</summary>
public sealed record NetVoltage(string Net, double Volts, IReadOnlyList<string> Pins);

/// <summary>What came of testing a circuit: the measurements, or everything that is wrong with it.</summary>
public sealed record CircuitTestReport(
    IReadOnlyList<string> Problems,
    IReadOnlyList<ToneResult> Tones,
    IReadOnlyList<(double Hz, double GainDb)> Response,
    IReadOnlyList<NetVoltage> Voltages,
    IReadOnlyList<TransistorBias> Bias,
    double OutputDc)
{
    public bool IsValid => Problems.Count == 0;

    public IReadOnlyList<DelaySweep> Delays { get; init; } = [];

    public static CircuitTestReport Failed(IReadOnlyList<string> problems) => new(problems, [], [], [], [], 0);

    /// <summary>Things about a circuit that simulates but probably isn't what anyone wants from a pedal.</summary>
    public IEnumerable<string> Warnings()
    {
        if (Tones.Count > 0 && Tones.Max(t => t.OutputRms) < CircuitTester.SilentRms)
            yield return "The output is silent. Check that the signal can get from the input to the output, and that no VOLUME knob is at 0.";
        if (Math.Abs(OutputDc) > CircuitTester.MaxOutputDc)
            yield return $"The output sits at {CircuitTester.F(OutputDc)} V DC. A pedal's output should be near 0 V: add a capacitor in series, with a resistor or VOLUME pot to ground after it.";
        foreach (var b in Bias.Where(b => b.IsFlagged)) yield return b.Summary + " " + b.Hint;
    }

    /// <summary>The report as plain text, for an AI (or a person) to read.</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        if (!IsValid)
        {
            sb.AppendLine("The circuit can't be simulated yet. Fix these and test it again:");
            foreach (var p in Problems) sb.AppendLine("- " + p);
            return sb.ToString();
        }

        string F(double v) => CircuitTester.F(v);
        sb.AppendLine("The circuit simulates.");
        var warnings = Warnings().ToList();
        if (warnings.Count > 0)
        {
            sb.AppendLine().AppendLine("Warnings:");
            foreach (var w in warnings) sb.AppendLine("- " + w);
        }

        sb.AppendLine().AppendLine($"A steady {F(CircuitTester.ToneHz)} Hz tone at three playing levels (a guitar gives about 0.1 V peak):");
        foreach (var t in Tones)
            sb.AppendLine($"- {F(t.InputPeak)} V peak in: {F(t.OutputRms)} V RMS out, gain {F(t.GainDb)} dB, " +
                          $"swings +{F(t.HighPeak)} / -{F(t.LowPeak)} V, distortion {F(t.DistortionPercent)}% " +
                          $"(2nd harmonic {F(t.SecondPercent)}%, 3rd {F(t.ThirdPercent)}%)");

        sb.AppendLine().AppendLine("Gain by frequency, for very quiet playing:");
        sb.AppendLine(string.Join(", ", Response.Select(r => $"{F(r.Hz)} Hz {F(r.GainDb)} dB")));

        if (Delays.Count > 0)
        {
            sb.AppendLine().AppendLine("Delays:");
            foreach (var d in Delays)
                sb.AppendLine(d.LongestSec - d.ShortestSec < 1e-6
                    ? $"- {d.Name} stays at {F(d.LongestSec * 1000)} ms"
                    : $"- {d.Name} sweeps between {F(d.ShortestSec * 1000)} and {F(d.LongestSec * 1000)} ms");
            sb.AppendLine("The gains and distortion above are a snapshot from the first half second. Mixing a delay with the dry sound " +
                          "makes peaks and dips in the frequency response, which move as the delay sweeps. Repeats that come later than that aren't measured.");
        }

        sb.AppendLine().AppendLine("DC voltages:");
        foreach (var v in Voltages) sb.AppendLine($"- {F(v.Volts)} V at {string.Join(", ", v.Pins)}");

        if (Bias.Count > 0)
        {
            sb.AppendLine().AppendLine("Transistor bias (NPN and PNP only; judge JFETs and op-amps by the DC voltages):");
            foreach (var b in Bias) sb.AppendLine("- " + b.Summary);
        }
        return sb.ToString();
    }
}

/// <summary>
/// Measures a circuit the way someone would on a bench: a tone at three playing levels for gain and
/// distortion, a set of quiet tones for the frequency response, and the DC voltages. It gives an AI,
/// which can't hear the pedal, something to judge it by.
/// </summary>
public static class CircuitTester
{
    public const double ToneHz = 440;
    public const double SilentRms = 1e-4;
    public const double MaxOutputDc = 0.1;

    /// <summary>Soft, normal and hard playing, in volts peak.</summary>
    static readonly double[] Levels = [0.02, 0.1, 0.3];

    const double LengthSec = 0.5;

    /// <summary>
    /// The end of each run that is measured, after the capacitors have settled. In a quarter of a second
    /// every multiple of 4 Hz completes whole cycles, so each frequency can be measured on its own.
    /// </summary>
    const int Window = DeckWriter.SampleRate / 4;

    /// <summary>
    /// The quiet tones, all multiples of 4 Hz. None is a multiple of another, so a harmonic of one
    /// isn't mistaken for the next.
    /// </summary>
    static readonly double[] ResponseHz = [84, 148, 260, 452, 796, 1412, 2492, 4396, 7748];
    const double QuietPeak = 0.002;

    /// <summary>A number as the report writes it: three significant digits, no exponent.</summary>
    public static string F(double v)
    {
        if (v == 0 || !double.IsFinite(v)) return v == 0 ? "0" : "?";
        // Three significant digits, without going to exponents: 1684, 4.52, 0.0123.
        int decimals = Math.Clamp(2 - (int)Math.Floor(Math.Log10(Math.Abs(v))), 0, 6);
        var text = Math.Round(v, decimals).ToString("0.######", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    public static async Task<CircuitTestReport> TestAsync(Circuit circuit, ISimulator simulator, CancellationToken ct = default)
    {
        var netlist = Netlister.Build(circuit);
        if (!netlist.IsValid) return CircuitTestReport.Failed(netlist.Problems.Select(p => p.Message).ToList());

        async Task<SimResult> Run(Signal signal)
        {
            var result = await simulator.RunAsync(DeckWriter.Build("AI test", netlist.Lines, signal), Netlister.OutputNet, ct);
            int expected = SignalSynth.SampleCount(signal);
            if (result.Output.Length < expected - 2 || result.Output.Any(v => !double.IsFinite(v)))
                throw new InvalidOperationException(
                    $"The simulation gave up after {F(result.Output.Length / (double)DeckWriter.SampleRate)} s. " +
                    "This usually means a loop with too much gain, or a part value far from what a pedal would use.");
            return result;
        }

        var tones = new List<ToneResult>();
        SimResult? first = null;
        foreach (var level in Levels)
        {
            var result = await Run(new Signal([new FreqDef(ToneHz, level, 0)], LengthSec));
            first ??= result;
            tones.Add(MeasureTone(level, result));
        }

        var quiet = await Run(new Signal(ResponseHz.Select(hz => new FreqDef(hz, QuietPeak, 0)).ToList(), LengthSec));
        double[] quietIn = quiet.Input[^Window..], quietOut = quiet.Output[^Window..];
        var response = ResponseHz.Select(hz => (hz, Db(PeakAt(quietOut, hz) / PeakAt(quietIn, hz)))).ToList();

        // Long enough for the slowest LFO to go round once.
        var delayParts = netlist.Flat.Components.OfType<Delay>().ToList();
        IReadOnlyList<DelaySweep> delays = [];
        if (delayParts.Count > 0)
        {
            double seconds = netlist.Flat.Components.OfType<Lfo>().Select(l => 1 / l.Hertz).DefaultIfEmpty(0).Max();
            var swept = seconds <= LengthSec ? quiet
                : await Run(new Signal([new FreqDef(ToneHz, QuietPeak, 0)], Math.Min(seconds, SignalRules.MaxNoteLengthSec)));
            delays = delayParts.Where(d => swept.DelayRanges.ContainsKey(d.SpiceName))
                .Select(d => new DelaySweep(d.RefDes, swept.DelayRanges[d.SpiceName].Shortest, swept.DelayRanges[d.SpiceName].Longest)).ToList();
        }

        var dc = first!.DcVoltages;
        var voltages = netlist.NetOf
            .Where(p => p.Key.Owner is not (Ground or Block) && p.Value != Netlister.GroundNet && dc.ContainsKey(p.Value))
            .GroupBy(p => p.Value, p => p.Key.ToString())
            .Select(g => new NetVoltage(g.Key, dc[g.Key], g.ToList()))
            .ToList();
        var bias = dc.Count == 0 ? [] : BiasCheck.Analyze(netlist.Flat, netlist.NetOf, dc);
        return new CircuitTestReport([], tones, response, voltages, bias, first.Output[^Window..].Average()) { Delays = delays };
    }

    static ToneResult MeasureTone(double level, SimResult result)
    {
        double[] output = result.Output[^Window..], input = result.Input[^Window..];
        double dc = output.Average();
        double rms = Rms(output, dc);
        var harmonics = Enumerable.Range(1, 10).Select(n => PeakAt(output, n * ToneHz)).ToArray();
        // A silent output has no harmonics worth reporting, only rounding noise.
        double fundamental = rms < SilentRms ? double.PositiveInfinity : harmonics[0];
        double Percent(double v) => 100 * v / fundamental;
        return new ToneResult(level, rms, Db(rms / Rms(input, input.Average())), output.Max() - dc, dc - output.Min(),
            Percent(Math.Sqrt(harmonics.Skip(1).Sum(h => h * h))), Percent(harmonics[1]), Percent(harmonics[2]));
    }

    static double Db(double ratio) => 20 * Math.Log10(Math.Max(ratio, 1e-6));

    static double Rms(double[] samples, double dc) => Math.Sqrt(samples.Average(v => (v - dc) * (v - dc)));

    /// <summary>The peak of the part of a waveform at one frequency, which must complete whole cycles in it.</summary>
    static double PeakAt(double[] samples, double hz)
    {
        double re = 0, im = 0, w = 2 * Math.PI * hz / DeckWriter.SampleRate;
        for (int i = 0; i < samples.Length; i++)
        {
            re += samples[i] * Math.Cos(w * i);
            im += samples[i] * Math.Sin(w * i);
        }
        return 2 * Math.Sqrt(re * re + im * im) / samples.Length;
    }
}
