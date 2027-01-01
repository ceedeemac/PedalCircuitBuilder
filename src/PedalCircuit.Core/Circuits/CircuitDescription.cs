using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PedalCircuit.Core;

/// <summary>What came of reading a description: the circuit, or everything that was wrong with it.</summary>
public sealed record DescriptionResult(Circuit? Circuit, IReadOnlyList<string> Problems)
{
    public bool IsValid => Circuit is not null;
}

/// <summary>
/// A circuit as names and connections, with no drawing: what an AI reads and writes. Parts are
/// named, and each net lists the pins it joins as "Q1.B". Compare <see cref="DesignFile"/>, which
/// also holds the grid position of every part and bend.
/// </summary>
/// <example>
/// { "parts": [ { "name": "C1", "kind": "Capacitor", "value": "100n" },
///              { "name": "TONE", "kind": "Potentiometer", "value": "10k", "turn": 0.5 } ],
///   "nets": [ ["C1.2", "TONE.3"] ], "ground": ["TONE.1"], "input": "C1.1", "output": "TONE.W" }
/// </example>
/// <remarks>
/// Ground isn't a part here: "ground" lists the pins at 0 V. Reading finds as many mistakes as it can
/// in one go, in plain words. The wiring itself is checked later, by <see cref="Netlister"/>.
/// The circuit that comes out isn't laid out: <see cref="AutoLayout"/> does that.
/// </remarks>
public static class CircuitDescription
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // so an op-amp's "U1.+" stays readable
    };

    sealed class CircuitDto
    {
        public List<PartDto?>? Parts { get; set; }
        public List<List<string?>?>? Nets { get; set; }
        public List<string?>? Ground { get; set; }
        public string? Input { get; set; }
        public string? Output { get; set; }
    }

    sealed class PartDto
    {
        public string? Name { get; set; }
        public string? Kind { get; set; }

        /// <summary>A value such as "4.7k" or 4700.</summary>
        public JsonElement? Value { get; set; }
        public string? PartNumber { get; set; }

        /// <summary>A pot's knob, from 0 (wiper at pin 1) to 1 (wiper at pin 3).</summary>
        public double? Turn { get; set; }
    }

    /// <summary>The kinds of part a description can use, as it spells them.</summary>
    public static IReadOnlyList<string> Kinds { get; } =
        ["Resistor", "Capacitor", "Inductor", "Potentiometer", "Diode", "Npn", "Pnp", "Jfet", "PJfet", "OpAmp", "Delay", "Lfo", "Battery"];

    static readonly HashSet<string> NeedValue = ["Resistor", "Capacitor", "Inductor", "Potentiometer", "Delay", "Lfo"];
    static readonly HashSet<string> NeedPartNumber = ["Diode", "Npn", "Pnp", "Jfet", "PJfet", "OpAmp"];

    /// <summary>The names of a kind's pins, as "nets" uses them.</summary>
    public static IReadOnlyList<string> PinsOf(string kind) =>
        [.. DesignFile.NewPart(kind, "X", null, null, null).Pins.Select(p => p.Name)];

    /// <summary>Which part numbers a kind takes, or null if it takes none.</summary>
    public static ModelKind? ModelKindOf(string kind) =>
        (DesignFile.NewPart(kind, "X", null, null, null) as Semiconductor)?.Kind;

    // ----- Reading -----

    public static DescriptionResult Parse(string json)
    {
        CircuitDto? dto;
        try { dto = JsonSerializer.Deserialize<CircuitDto>(json, Json); }
        catch (JsonException ex) { return new(null, ["The description isn't valid JSON of the expected shape: " + ex.Message]); }
        if (dto?.Parts is not { Count: > 0 }) return new(null, ["The description has no parts."]);

        var problems = new List<string>();
        var circuit = new Circuit();
        var byName = new Dictionary<string, Component?>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < dto.Parts.Count; i++)
        {
            var name = dto.Parts[i]?.Name?.Trim() ?? "";
            if (name.Length == 0 || name.Any(c => char.IsWhiteSpace(c) || c == '.'))
            {
                problems.Add($"Part {i + 1} needs a name with no spaces or dots, such as R1 (it has '{name}').");
                continue;
            }
            if (byName.ContainsKey(name)) { problems.Add($"Two parts are named {name}. Each part needs its own name."); continue; }
            // A part with a mistake keeps its name, so its pins aren't reported as unknown as well.
            var part = ReadPart(name, dto.Parts[i]!, problems);
            byName[name] = part;
            if (part is not null) circuit.Add(part);
        }

        var netOfPin = new Dictionary<Pin, string>();
        void Join(IEnumerable<string?> refs, string where, Pin? hub)
        {
            foreach (var r in refs)
            {
                if (FindPin(byName, r, where, problems) is not { } pin) continue;
                if (!netOfPin.TryAdd(pin, where))
                {
                    problems.Add(netOfPin[pin] == where ? $"{pin} is listed twice in {where}."
                        : $"{pin} is in both {netOfPin[pin]} and {where}. Pins that are joined belong in one net.");
                    continue;
                }
                if (hub is not null) circuit.Connect(hub, pin);
                hub ??= pin;
            }
        }

        var nets = dto.Nets ?? [];
        for (int i = 0; i < nets.Count; i++) Join(nets[i] ?? [], $"net {i + 1}", null);
        if (dto.Ground is { Count: > 0 }) Join(dto.Ground, "ground", circuit.Add(new Ground()).Pin);

        // A missing mark is the netlister's to report, as it is on the canvas.
        if (dto.Input is not null) circuit.InputPin = FindPin(byName, dto.Input, "the input", problems);
        if (dto.Output is not null) circuit.OutputPin = FindPin(byName, dto.Output, "the output", problems);
        return new(problems.Count == 0 ? circuit : null, problems);
    }

    static Component? ReadPart(string name, PartDto dto, List<string> problems)
    {
        var asked = Simplify(dto.Kind);
        if (asked is "ground" or "gnd")
        {
            problems.Add($"{name}: ground isn't a part here. List the pins at 0 V under \"ground\" instead.");
            return null;
        }
        if (asked == "pot") asked = "potentiometer";
        var kind = Kinds.FirstOrDefault(k => Simplify(k) == asked);
        if (kind is null)
        {
            problems.Add($"{name} is a '{dto.Kind}', which isn't a kind of part here. Use one of: {string.Join(", ", Kinds)}.");
            return null;
        }

        int before = problems.Count;
        double? value = null;
        var text = dto.Value is { ValueKind: not JsonValueKind.Null } v ? v.ToString() : null;
        if (text is not null)
        {
            if (SpiceValue.TryParse(text, out var number)) value = number;
            else problems.Add($"{name}'s value '{text}' isn't a value like 4.7k, 100n or 1M.");
        }
        else if (NeedValue.Contains(kind)) problems.Add($"{name} needs a value, such as {(kind == "Delay" ? "8m for 8 ms" : kind == "Lfo" ? "0.8 for 0.8 Hz" : "10k or 100n")}.");
        if (NeedPartNumber.Contains(kind) && string.IsNullOrWhiteSpace(dto.PartNumber))
            problems.Add($"{name} needs a partNumber from the part library.");
        if (problems.Count > before) return null;

        var part = DesignFile.NewPart(kind, name, value, dto.PartNumber?.Trim(), dto.Turn);
        // Out of range values and unknown part numbers, in the same words the canvas uses.
        problems.AddRange(part.Validate());
        return part;
    }

    /// <summary>"Op-amp", "op amp" and "OpAmp" all mean the same kind.</summary>
    static string Simplify(string? kind) =>
        new([.. (kind ?? "").Where(char.IsLetter).Select(char.ToLowerInvariant)]);

    static Pin? FindPin(Dictionary<string, Component?> byName, string? text, string where, List<string> problems)
    {
        // Split at the first dot: part names have none, and no pin name does either.
        var split = (text ?? "").Trim().Split('.', 2);
        if (split.Length != 2)
        {
            problems.Add($"'{text}' in {where} isn't a pin. Write the part's name, a dot and the pin, such as R1.2.");
            return null;
        }
        if (!byName.TryGetValue(split[0], out var part))
        {
            problems.Add($"'{text}' in {where}: there is no part named {split[0]}.");
            return null;
        }
        if (part is null) return null;   // already reported
        var pin = part.Pins.FirstOrDefault(p => p.Name.Equals(split[1], StringComparison.OrdinalIgnoreCase));
        if (pin is null)
            problems.Add($"'{text}' in {where}: {part.RefDes} has no pin {split[1]}. Its pins are {string.Join(", ", part.Pins.Select(p => p.Name))}.");
        return pin;
    }

    // ----- Writing -----

    /// <summary>
    /// Describes a drawn circuit. A block is written as the parts inside it, named after the block
    /// (B1_R1), since a description has no blocks.
    /// </summary>
    public static string ToJson(Circuit drawn)
    {
        var netlist = Netlister.Build(drawn);
        var parts = netlist.Flat.Components.Where(c => c is not (Ground or Block)).ToList();
        var nets = parts.SelectMany(c => c.Pins).GroupBy(p => netlist.NetOf[p]).ToList();

        // An IN or OUT mark on a block's pin (or a ground) moves to a described pin on the same net.
        string? Mark(Pin? pin)
        {
            if (pin is null || !netlist.NetOf.TryGetValue(pin, out var net)) return null;
            if (pin.Owner is not (Ground or Block)) return pin.ToString();
            return nets.FirstOrDefault(n => n.Key == net)?.First().ToString();
        }

        return JsonSerializer.Serialize(new CircuitDto
        {
            Parts = parts.Select(PartDto? (c) => new PartDto
            {
                Name = c.RefDes,
                Kind = DesignFile.KindOf(c),
                Value = DesignFile.ValueOf(c) is { } v ? JsonSerializer.SerializeToElement(SpiceValue.Format(v)) : null,
                PartNumber = (c as Semiconductor)?.PartNumber,
                Turn = (c as Potentiometer)?.WiperPosition,
            }).ToList(),
            Nets = nets.Where(n => n.Key != Netlister.GroundNet && n.Count() > 1)
                .Select(List<string?>? (n) => n.Select(string? (p) => p.ToString()).ToList()).ToList(),
            Ground = nets.FirstOrDefault(n => n.Key == Netlister.GroundNet)?.Select(string? (p) => p.ToString()).ToList(),
            Input = Mark(drawn.InputPin),
            Output = Mark(drawn.OutputPin),
        }, Json);
    }
}
