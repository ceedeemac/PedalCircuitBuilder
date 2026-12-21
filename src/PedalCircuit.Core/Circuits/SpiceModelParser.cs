using System.Text;
using System.Text.RegularExpressions;

namespace PedalCircuit.Core;

/// <summary>
/// One model found in a SPICE model file: a .model line (diode, transistor or JFET) or a
/// .subckt block (an op-amp). <see cref="Problem"/> says why it can't be imported, if it can't.
/// </summary>
public sealed record FoundModel(
    string Name,
    ModelKind? Kind,
    string Parameters,
    IReadOnlyList<string> SubcircuitPins,
    IReadOnlyList<string> SubcircuitBody,
    string? Problem)
{
    public bool IsSubcircuit => SubcircuitPins.Count > 0;
    public bool CanImport => Problem is null;

    /// <summary>What it is, in words, for the import list.</summary>
    public string Description => IsSubcircuit
        ? $"Subcircuit with {SubcircuitPins.Count} pins: {string.Join(" ", SubcircuitPins)}"
        : Kind switch
        {
            ModelKind.Diode => "Diode",
            ModelKind.Npn => "NPN transistor",
            ModelKind.Pnp => "PNP transistor",
            ModelKind.Njf => "N-channel JFET",
            ModelKind.Pjf => "P-channel JFET",
            _ => "Model",
        };
}

/// <summary>
/// Reads the text of a SPICE model file (.lib, .mod, .cir, .txt), as vendors publish them for
/// PSpice, LTspice and ngspice, and finds every .model and .subckt in it. Handles comment lines
/// (*), inline comments (; and $), + continuation lines and any letter case. It reads text only:
/// .include and .lib lines are reported, not followed.
/// </summary>
public static class SpiceModelParser
{
    /// <summary>Notes about the file as a whole, such as an .include that wasn't followed.</summary>
    public sealed record Result(IReadOnlyList<FoundModel> Models, IReadOnlyList<string> Notes);

    static readonly Dictionary<string, ModelKind> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["D"] = ModelKind.Diode,
        ["NPN"] = ModelKind.Npn,
        ["PNP"] = ModelKind.Pnp,
        ["NJF"] = ModelKind.Njf,
        ["PJF"] = ModelKind.Pjf,
    };

    /// <summary>
    /// Parameters some simulators add for their part pickers (LTspice's mfg and type, PSpice's
    /// ratings). ngspice doesn't know them, so they are left out of an imported .model line.
    /// </summary>
    static readonly HashSet<string> Metadata = new(StringComparer.OrdinalIgnoreCase)
    {
        "MFG", "TYPE", "ICRATING", "VCEO", "IAVE", "VPK", "IRATING", "VCBO", "VEBO", "PD", "POLARITY",
    };

    public static Result Parse(string text)
    {
        var lines = Logical(text);
        var models = new List<FoundModel>();
        var notes = new List<string>();
        // Every top-level definition's lines, by name, so a subcircuit that uses a .model or
        // another .subckt defined elsewhere in the file can carry a copy of it.
        var definitions = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var word = FirstWord(line);

            if (word.Equals(".model", StringComparison.OrdinalIgnoreCase))
            {
                var found = ReadModel(line);
                models.Add(found);
                definitions.TryAdd(SecondWord(line), [line]);
            }
            else if (word.Equals(".subckt", StringComparison.OrdinalIgnoreCase))
            {
                int end = FindEnds(lines, i);
                int stop = end < 0 ? lines.Count : end;
                models.Add(ReadSubcircuit(line, lines.Skip(i + 1).Take(stop - i - 1).ToList(), end < 0));
                if (end >= 0) definitions.TryAdd(SecondWord(line), lines.Skip(i).Take(end - i + 1).ToList());
                i = stop;
            }
            else if (word.Equals(".include", StringComparison.OrdinalIgnoreCase) ||
                     word.Equals(".inc", StringComparison.OrdinalIgnoreCase) ||
                     word.Equals(".lib", StringComparison.OrdinalIgnoreCase))
                notes.Add($"\"{line}\" points at another file. Open that file to import what's in it.");
        }

        if (models.Count == 0)
            notes.Add("No .model or .subckt lines were found.");
        return new Result(models.Select(m => WithDependencies(m, definitions)).ToList(), notes);
    }

    static string SecondWord(string line)
    {
        var w = line.Split([' ', '\t', '('], StringSplitOptions.RemoveEmptyEntries);
        return w.Length > 1 ? w[1] : "";
    }

    /// <summary>
    /// Copies into a subcircuit the file's other definitions that it names (and that those
    /// name in turn), unless it defines them itself, so it works on its own once imported.
    /// </summary>
    static FoundModel WithDependencies(FoundModel m, Dictionary<string, List<string>> definitions)
    {
        if (!m.IsSubcircuit || !m.CanImport) return m;
        var own = m.SubcircuitBody.Where(l => l.StartsWith(".model", StringComparison.OrdinalIgnoreCase) ||
                                              l.StartsWith(".subckt", StringComparison.OrdinalIgnoreCase))
                                  .Select(SecondWord).ToHashSet(StringComparer.OrdinalIgnoreCase);
        own.Add(m.Name);
        var added = new List<string>();
        var queue = new Queue<IEnumerable<string>>([m.SubcircuitBody]);
        while (queue.Count > 0)
        {
            foreach (var line in queue.Dequeue())
            {
                if (line.StartsWith('.')) continue;
                foreach (var token in line.Split([' ', '\t', '(', ')', ','], StringSplitOptions.RemoveEmptyEntries).Skip(1))
                {
                    if (own.Contains(token) || !definitions.TryGetValue(token, out var def)) continue;
                    own.Add(token);
                    added.AddRange(def);
                    queue.Enqueue(def);
                }
            }
        }
        return added.Count == 0 ? m : m with { SubcircuitBody = [.. added, .. m.SubcircuitBody] };
    }

    /// <summary>
    /// The file as logical lines: comments dropped, + continuations joined, blank lines gone.
    /// A comment line inside a continuation (common in vendor files) doesn't end it.
    /// </summary>
    static List<string> Logical(string text)
    {
        var result = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = StripInlineComment(raw).Trim();
            if (line.Length == 0 || line.StartsWith('*')) continue;
            if (line.StartsWith('+'))
            {
                if (result.Count > 0) result[^1] += " " + line[1..].Trim();
                continue;
            }
            result.Add(line);
        }
        return result;
    }

    /// <summary>Drops a ; or $ comment. "$" only counts after a space, so names like Q$1 survive.</summary>
    static string StripInlineComment(string line)
    {
        int semi = line.IndexOf(';');
        if (semi >= 0) line = line[..semi];
        var dollar = Regex.Match(line, @"(^|\s)\$");
        return dollar.Success ? line[..dollar.Index] : line;
    }

    static string FirstWord(string line)
    {
        int sp = line.IndexOfAny([' ', '\t']);
        return sp < 0 ? line : line[..sp];
    }

    static int FindEnds(List<string> lines, int start)
    {
        int depth = 0;
        for (int j = start + 1; j < lines.Count; j++)
        {
            var w = FirstWord(lines[j]);
            if (w.Equals(".subckt", StringComparison.OrdinalIgnoreCase)) depth++;
            else if (w.Equals(".ends", StringComparison.OrdinalIgnoreCase))
            {
                if (depth == 0) return j;
                depth--;
            }
        }
        return -1;
    }

    static FoundModel ReadModel(string line)
    {
        // .model NAME TYPE(params) | .model NAME TYPE params | .model NAME TYPE (params)
        var m = Regex.Match(line, @"^\.model\s+(\S+)\s+([A-Za-z]+)\s*\(?(.*?)\)?\s*$", RegexOptions.IgnoreCase);
        if (!m.Success)
            return new FoundModel(line, null, "", [], [], "This .model line couldn't be read.");

        var name = m.Groups[1].Value;
        var type = m.Groups[2].Value;
        if (!Types.TryGetValue(type, out var kind))
            return new FoundModel(name, null, "", [], [],
                $"It's a {type.ToUpperInvariant()} model. The app has diodes, NPN and PNP transistors, JFETs and op-amps, but no {type.ToUpperInvariant()} part.");

        return new FoundModel(name, kind, CleanParameters(m.Groups[3].Value), [], [], null);
    }

    /// <summary>Parameters as NAME=value pairs, one space apart, with the simulator-only ones left out.</summary>
    static string CleanParameters(string text)
    {
        // Join "IS = 1e-14" into "IS=1e-14" so each pair is one word.
        var joined = Regex.Replace(text.Replace('(', ' ').Replace(')', ' '), @"\s*=\s*", "=");
        var kept = joined.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !(p.Contains('=') && Metadata.Contains(p[..p.IndexOf('=')])));
        return string.Join(" ", kept);
    }

    static FoundModel ReadSubcircuit(string header, List<string> body, bool unterminated)
    {
        var words = header.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2)
            return new FoundModel(header, null, "", [], [], "This .subckt line has no name.");

        var name = words[1];
        var pins = words.Skip(2).TakeWhile(w => !w.Contains('=') && !w.Equals("params:", StringComparison.OrdinalIgnoreCase)).ToList();
        bool hasParams = words.Skip(2).Any(w => w.Contains('=') || w.Equals("params:", StringComparison.OrdinalIgnoreCase));

        string? problem =
            unterminated ? "The subcircuit has no .ends line, so the file looks cut short." :
            hasParams ? "The subcircuit takes parameters (PARAMS:), which the app can't pass yet." :
            pins.Count < 5 ? $"It has {pins.Count} pins. The app imports subcircuits as op-amps, which need at least 5 (in+, in-, V+, V-, out)." :
            null;

        return new FoundModel(name, problem is null ? ModelKind.OpAmp : null, "", pins, body, problem);
    }

    /// <summary>
    /// Guesses which of an op-amp subcircuit's pins is in+, in-, V+, V- and out, from the pin
    /// names, falling back to the order most vendors use (in+ in- V+ V- out).
    /// Returns an index into <see cref="FoundModel.SubcircuitPins"/> for each, in that order.
    /// </summary>
    public static int[] GuessOpAmpPins(IReadOnlyList<string> pins)
    {
        string[][] names =
        [
            ["IN+", "+IN", "INP", "NONINV", "NI", "VINP", "INPUT+", "IN_P", "INP+"],
            ["IN-", "-IN", "INN", "INV", "VINN", "INPUT-", "IN_N", "INM"],
            ["V+", "VCC", "VDD", "VP", "VCC+", "+V", "VS+", "+VS", "VPOS"],
            ["V-", "VEE", "VSS", "VN", "VCC-", "-V", "VS-", "-VS", "VNEG", "GND"],
            ["OUT", "VOUT", "OUTPUT", "O", "VO"],
        ];
        var result = new int[5];
        var used = new HashSet<int>();
        for (int role = 0; role < 5; role++)
        {
            int found = -1;
            for (int p = 0; p < pins.Count && found < 0; p++)
                if (!used.Contains(p) && names[role].Contains(pins[p], StringComparer.OrdinalIgnoreCase)) found = p;
            result[role] = found;
            if (found >= 0) used.Add(found);
        }
        // Any role the names didn't settle takes the usual position, if that pin is still free,
        // and otherwise the first free pin.
        for (int role = 0; role < 5; role++)
        {
            if (result[role] >= 0) continue;
            int pick = role < pins.Count && !used.Contains(role) ? role : Enumerable.Range(0, pins.Count).First(p => !used.Contains(p));
            result[role] = pick;
            used.Add(pick);
        }
        return result;
    }

    /// <summary>
    /// The subcircuit lines an imported op-amp part stores: the vendor's subcircuit exactly as
    /// published, nested inside the app's own five-pin wrapper and wired to it by
    /// <paramref name="map"/> (an index into the vendor's pins for in+, in-, V+, V- and out).
    /// Vendor pins the app has no use for (offset null, compensation) are left unconnected,
    /// each with a 1 GOhm resistor to ground so ngspice has a DC path.
    /// </summary>
    public static IReadOnlyList<string> OpAmpWrapper(FoundModel model, IReadOnlyList<int> map)
    {
        if (!model.IsSubcircuit) throw new ArgumentException("Only a subcircuit can be wrapped.", nameof(model));
        if (map.Count != 5 || map.Distinct().Count() != 5 || map.Any(i => i < 0 || i >= model.SubcircuitPins.Count))
            throw new ArgumentException("Each of in+, in-, V+, V- and out needs its own pin.", nameof(map));

        const string inner = "VENDOR";
        var nodes = new string[model.SubcircuitPins.Count];
        for (int role = 0; role < 5; role++) nodes[map[role]] = (role + 1).ToString();
        var lines = new List<string> { $".subckt {inner} {string.Join(" ", model.SubcircuitPins)}" };
        lines.AddRange(model.SubcircuitBody);
        lines.Add($".ends {inner}");
        for (int p = 0; p < nodes.Length; p++)
        {
            if (nodes[p] is not null) continue;
            nodes[p] = $"nc{p + 1}";
            lines.Add($"RNC{p + 1} nc{p + 1} 0 1G");
        }
        lines.Add($"XVENDOR {string.Join(" ", nodes)} {inner}");
        return lines;
    }
}
