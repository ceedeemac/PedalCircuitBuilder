using System.Text.Json;

namespace PedalCircuit.Core;

/// <summary>Whether a fingering rings open strings, uses a barre, or neither.</summary>
public enum ChordShapeKind { Open, Barre, Other }

/// <summary>
/// One guitar fingering of a chord. <see cref="Frets"/> runs from the low E string to the high E
/// string: -1 is a muted string, 0 an open string, anything else the fret on the neck.
/// <see cref="FileMidi"/> is the note list the library gives for the fingering, kept to check the fret math.
/// </summary>
public record ChordShape(string Root, string Type, IReadOnlyList<int> Frets, ChordShapeKind Kind, int BarreFret, string Label,
    IReadOnlyList<int> FileMidi)
{
    public override string ToString() => Label;
}

/// <summary>
/// Guitar chords from chords-db (MIT licensed, embedded as Chords/guitar.json), and the strummed
/// input note each fingering makes.
/// </summary>
public static class ChordLibrary
{
    /// <summary>Standard tuning, low E to high E, as MIDI note numbers (E2 A2 D3 G3 B3 E4).</summary>
    public static readonly IReadOnlyList<int> OpenStringMidi = [40, 45, 50, 55, 59, 64];

    /// <summary>Time between one string and the next in a downstrum.</summary>
    public const double StrumDelaySec = 0.010;
    public const double NoteLengthSec = 2.5;

    /// <summary>The chord types shown unless "Show all types" is ticked.</summary>
    public static readonly IReadOnlyList<string> CommonTypes =
        ["major", "minor", "5", "7", "m7", "maj7", "sus2", "sus4", "add9", "6", "m6", "9", "dim", "aug"];

    static readonly Lazy<Data> _data = new(LoadData);

    /// <summary>The twelve roots in the file's order: C, C#, D, Eb ... B.</summary>
    public static IReadOnlyList<string> Roots => _data.Value.Roots;

    /// <summary>Every chord type in the file, in the file's order.</summary>
    public static IReadOnlyList<string> AllTypes => _data.Value.Types;

    /// <summary>Every fingering in the file.</summary>
    public static IReadOnlyList<ChordShape> AllShapes => _data.Value.Shapes;

    /// <summary>The fingerings of one chord of one kind, open shapes first, then barres up the neck.</summary>
    public static IReadOnlyList<ChordShape> Shapes(string root, string type, ChordShapeKind kind) =>
        _data.Value.ByChord.TryGetValue((root, type), out var all) ? all.Where(s => s.Kind == kind).ToList() : [];

    /// <summary>True if the chord has at least one fingering of this kind.</summary>
    public static bool Has(string root, string type, ChordShapeKind kind) => Shapes(root, type, kind).Count > 0;

    /// <summary>Concert pitch of a MIDI note, A4 = 440 Hz.</summary>
    public static double MidiToHz(double midi) => 440.0 * Math.Pow(2, (midi - 69) / 12.0);

    /// <summary>MIDI note of each sounding string, low to high; muted strings are left out.</summary>
    public static IReadOnlyList<int> SoundingMidi(ChordShape shape) =>
        shape.Frets.Select((f, s) => (f, s)).Where(x => x.f >= 0).Select(x => OpenStringMidi[x.s] + x.f).ToList();

    /// <summary>
    /// The chord strummed down: one partial per sounding string, at the open string's pitch
    /// Ã— 2^(fret/12), each starting <see cref="StrumDelaySec"/> after the one before. Low strings
    /// are a little louder and ring a little longer than high ones.
    /// </summary>
    public static Signal ToSignal(ChordShape shape)
    {
        var partials = new List<FreqDef>();
        for (int s = 0; s < shape.Frets.Count; s++)
        {
            int fret = shape.Frets[s];
            if (fret < 0) continue;
            double hz = MidiToHz(OpenStringMidi[s]) * Math.Pow(2, fret / 12.0);
            double amplitude = 0.06 - 0.005 * s;
            double decay = 1.2 + 0.2 * s;
            partials.Add(new FreqDef(Math.Round(hz, 2), amplitude, decay, 0, Math.Round(StrumDelaySec * partials.Count, 3)));
        }
        return new Signal(partials, NoteLengthSec);
    }

    // ---- loading -------------------------------------------------------------------------

    sealed record Data(
        IReadOnlyList<string> Roots,
        IReadOnlyList<string> Types,
        IReadOnlyList<ChordShape> Shapes,
        IReadOnlyDictionary<(string Root, string Type), IReadOnlyList<ChordShape>> ByChord);

    /// <summary>The file spells sharps as words in its chord keys ("Csharp"); show them as "C#".</summary>
    static string RootName(string key) => key.Replace("sharp", "#");

    static Data LoadData()
    {
        using var stream = typeof(ChordLibrary).Assembly.GetManifestResourceStream("PedalCircuit.Core.Chords.guitar.json")
            ?? throw new InvalidOperationException("The chord library (Chords/guitar.json) is missing from PedalCircuit.Core.");
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;

        var types = root.GetProperty("suffixes").EnumerateArray().Select(e => e.GetString()!).ToList();
        var roots = new List<string>();
        var shapes = new List<ChordShape>();
        var byChord = new Dictionary<(string, string), IReadOnlyList<ChordShape>>();

        foreach (var key in root.GetProperty("chords").EnumerateObject())
        {
            string rootName = RootName(key.Name);
            roots.Add(rootName);
            foreach (var chord in key.Value.EnumerateArray())
            {
                string type = chord.GetProperty("suffix").GetString()!;
                var list = new List<ChordShape>();
                foreach (var pos in chord.GetProperty("positions").EnumerateArray())
                    list.Add(ReadShape(rootName, type, pos));
                list = Label(list);
                shapes.AddRange(list);
                byChord[(rootName, type)] = list;
            }
        }
        return new Data(roots, types, shapes, byChord);
    }

    static ChordShape ReadShape(string rootName, string type, JsonElement pos)
    {
        // Frets in the file are relative to baseFret: 1 is the baseFret itself.
        int baseFret = pos.GetProperty("baseFret").GetInt32();
        var frets = pos.GetProperty("frets").EnumerateArray()
            .Select(e => e.GetInt32())
            .Select(f => f <= 0 ? f : f + baseFret - 1)
            .ToList();
        var barres = pos.TryGetProperty("barres", out var b)
            ? b.EnumerateArray().Select(e => e.GetInt32() + baseFret - 1).ToList()
            : [];

        var kind = barres.Count > 0 ? ChordShapeKind.Barre
            : frets.Contains(0) ? ChordShapeKind.Open
            : ChordShapeKind.Other;
        int barreFret = barres.Count > 0 ? barres.Min() : 0;
        var midi = pos.TryGetProperty("midi", out var m) ? m.EnumerateArray().Select(e => e.GetInt32()).ToList() : [];
        return new ChordShape(rootName, type, frets, kind, barreFret, "", midi);
    }

    /// <summary>Open shapes first, barres sorted up the neck, each with a name for the Shape list.</summary>
    static List<ChordShape> Label(List<ChordShape> shapes)
    {
        var result = new List<ChordShape>();
        var open = shapes.Where(s => s.Kind == ChordShapeKind.Open).ToList();
        for (int i = 0; i < open.Count; i++)
            result.Add(open[i] with { Label = open.Count == 1 ? "Open" : $"Open {i + 1}" });

        foreach (var group in shapes.Where(s => s.Kind == ChordShapeKind.Barre).GroupBy(s => s.BarreFret).OrderBy(g => g.Key))
        {
            // Two barres at one fret usually differ in how many strings ring (F: 6 strings or the top 4).
            var same = group.OrderByDescending(Strings).ToList();
            for (int i = 0; i < same.Count; i++)
            {
                string label = $"Barre, {Ordinal(group.Key)} fret";
                if (same.Count > 1)
                {
                    label += $", {Strings(same[i])} strings";
                    if (same.Count(s => Strings(s) == Strings(same[i])) > 1)
                        label += $" ({same.Take(i + 1).Count(s => Strings(s) == Strings(same[i]))})";
                }
                result.Add(same[i] with { Label = label });
            }
        }

        var other = shapes.Where(s => s.Kind == ChordShapeKind.Other).ToList();
        for (int i = 0; i < other.Count; i++)
            result.Add(other[i] with { Label = $"Shape {i + 1}" });
        return result;
    }

    static int Strings(ChordShape s) => s.Frets.Count(f => f >= 0);

    static string Ordinal(int n) => n + (n % 100 is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
}
