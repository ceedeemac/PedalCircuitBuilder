using System.Globalization;

namespace PedalCircuit.Core;

/// <summary>
/// One partial of the input note: a decaying sine. Maps 1:1 to SPICE's SIN source.
/// </summary>
public record FreqDef(
    double FrequencyHz,     // e.g. 110.0
    double Amplitude,       // volts peak, e.g. 0.1 for a guitar pickup
    double DecayPerSec,     // SPICE THETA: amplitude * e^(-THETA * t)
    double PhaseDeg = 0,
    double DelaySec = 0)
{
    /// <summary>Every problem with this partial, in plain words. Empty if it's fine.</summary>
    public IEnumerable<string> Problems(double noteLengthSec)
    {
        if (SignalRules.CheckFrequency(FrequencyHz) is { } f) yield return f;
        if (SignalRules.CheckAmplitude(Amplitude) is { } a) yield return a;
        if (SignalRules.CheckDecay(DecayPerSec) is { } d) yield return d;
        if (SignalRules.CheckPhase(PhaseDeg) is { } p) yield return p;
        if (SignalRules.CheckDelay(DelaySec, noteLengthSec) is { } t) yield return t;
    }
}

/// <summary>The input note: 1 to 10 partials and how long to simulate.</summary>
public record Signal(
    IReadOnlyList<FreqDef> Partials,
    double NoteLengthSec = 2.0)
{
    public const int MaxPartials = 10;

    /// <summary>Every problem with the note, in plain words. Empty if it can be simulated.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (Partials.Count is < 1 or > MaxPartials)
            problems.Add($"A note needs 1 to {MaxPartials} partials, not {Partials.Count}.");
        if (SignalRules.CheckNoteLength(NoteLengthSec) is { } n) problems.Add(n);
        for (int i = 0; i < Partials.Count; i++)
            foreach (var p in Partials[i].Problems(NoteLengthSec))
                problems.Add($"Partial {i + 1}: {p}");
        return problems;
    }

    public void Validate()
    {
        var problems = Problems();
        if (problems.Count > 0) throw new ArgumentException(string.Join(" ", problems));
    }
}

/// <summary>
/// The limits on each freqDef field, one check per field so the editor can mark the
/// exact box that is wrong. Each returns null when the value is fine.
/// </summary>
public static class SignalRules
{
    /// <summary>Half the 48 kHz sample rate: anything higher can't be represented in the output.</summary>
    public const double MaxFrequencyHz = DeckWriter.SampleRate / 2.0;
    public const double MaxAmplitude = 10;
    public const double MaxDecayPerSec = 1000;
    public const double MinNoteLengthSec = 0.01;
    public const double MaxNoteLengthSec = 10;

    static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    public static string? CheckFrequency(double hz) =>
        double.IsFinite(hz) && hz > 0 && hz < MaxFrequencyHz ? null
        : $"Frequency must be above 0 and below {F(MaxFrequencyHz)} Hz.";

    public static string? CheckAmplitude(double volts) =>
        double.IsFinite(volts) && volts > 0 && volts <= MaxAmplitude ? null
        : $"Amplitude must be above 0 and at most {F(MaxAmplitude)} V. A guitar pickup gives about 0.1 V.";

    public static string? CheckDecay(double perSec) =>
        double.IsFinite(perSec) && perSec >= 0 && perSec <= MaxDecayPerSec ? null
        : $"Decay must be 0 (no decay) to {F(MaxDecayPerSec)} per second.";

    public static string? CheckPhase(double deg) =>
        double.IsFinite(deg) && deg >= -360 && deg <= 360 ? null
        : "Phase must be between -360 and 360 degrees.";

    public static string? CheckDelay(double sec, double noteLengthSec) =>
        !double.IsFinite(sec) || sec < 0 ? "Delay can't be negative."
        : double.IsFinite(noteLengthSec) && sec >= noteLengthSec ? $"Delay must be shorter than the note ({F(noteLengthSec)} s), or the partial is never heard."
        : null;

    public static string? CheckNoteLength(double sec) =>
        double.IsFinite(sec) && sec >= MinNoteLengthSec && sec <= MaxNoteLengthSec ? null
        : $"Note length must be {F(MinNoteLengthSec)} to {F(MaxNoteLengthSec)} seconds.";
}

/// <summary>
/// Computes the dry input note in C#, so it can be played and drawn before any simulation.
/// Uses the same formula as SPICE's SIN source, so it matches ngspice's v(in) sample for sample.
/// </summary>
public static class SignalSynth
{
    /// <summary>
    /// Number of samples a run produces: one every 1/<paramref name="sampleRate"/> s from 0 to the
    /// note length inclusive, the same grid ngspice reports on with .options INTERP.
    /// </summary>
    public static int SampleCount(Signal signal, int sampleRate = DeckWriter.SampleRate) =>
        (int)Math.Round(signal.NoteLengthSec * sampleRate) + 1;

    /// <summary>The sum of every partial, sampled on the run's grid.</summary>
    public static double[] Render(Signal signal, int sampleRate = DeckWriter.SampleRate)
    {
        signal.Validate();
        var y = new double[SampleCount(signal, sampleRate)];
        foreach (var p in signal.Partials)
        {
            double phase = p.PhaseDeg * Math.PI / 180;
            double w = 2 * Math.PI * p.FrequencyHz;
            for (int i = 0; i < y.Length; i++)
            {
                double t = (double)i / sampleRate;
                // SIN(VO VA FREQ TD THETA PHASE): before TD the source holds VO + VA·sin(PHASE).
                y[i] += t < p.DelaySec
                    ? p.Amplitude * Math.Sin(phase)
                    : p.Amplitude * Math.Exp(-(t - p.DelaySec) * p.DecayPerSec) * Math.Sin(w * (t - p.DelaySec) + phase);
            }
        }
        return y;
    }
}

/// <summary>Ready-made input notes for the freqDef editor.</summary>
public static class SignalPresets
{
    public record Preset(string Name, Signal Signal)
    {
        public override string ToString() => Name;
    }

    /// <summary>A plucked string: fundamental plus two harmonics that fade faster.</summary>
    static Signal String(double fundamentalHz) => new(
    [
        new FreqDef(fundamentalHz, 0.10, 1.5),
        new FreqDef(fundamentalHz * 2, 0.05, 2.5),
        new FreqDef(fundamentalHz * 3, 0.03, 3.5),
    ], NoteLengthSec: 2.0);

    public static Signal LowEString() => String(82.41);
    public static Signal AString() => String(110.0);

    /// <summary>E5: root, fifth and octave, plus quieter second harmonics of the fifth and octave.</summary>
    public static Signal PowerChordE5() => new(
    [
        new FreqDef(82.41, 0.08, 1.2),
        new FreqDef(123.47, 0.06, 1.4),
        new FreqDef(164.81, 0.05, 1.6),
        new FreqDef(246.94, 0.025, 2.6),
        new FreqDef(329.63, 0.02, 2.8),
    ], NoteLengthSec: 2.0);

    /// <summary>Open E major, strummed: six strings, each starting 12 ms after the one before.</summary>
    public static Signal OpenEChord() => new(
    [
        new FreqDef(82.41, 0.06, 1.2, 0, 0.000),
        new FreqDef(123.47, 0.05, 1.4, 0, 0.012),
        new FreqDef(164.81, 0.05, 1.6, 0, 0.024),
        new FreqDef(207.65, 0.04, 1.8, 0, 0.036),
        new FreqDef(246.94, 0.04, 2.0, 0, 0.048),
        new FreqDef(329.63, 0.035, 2.2, 0, 0.060),
    ], NoteLengthSec: 2.5);

    /// <summary>A steady 440 Hz sine: handy for measuring gain and seeing clipping.</summary>
    public static Signal TestTone440() => new([new FreqDef(440, 0.1, 0)], NoteLengthSec: 1.0);

    public static IReadOnlyList<Preset> All { get; } =
    [
        new("Low E string", LowEString()),
        new("A string", AString()),
        new("E5 power chord", PowerChordE5()),
        new("Open E chord (strummed)", OpenEChord()),
        new("440 Hz test tone", TestTone440()),
    ];
}
