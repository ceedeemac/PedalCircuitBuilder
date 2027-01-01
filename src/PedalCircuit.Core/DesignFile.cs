using System.Text.Json;
using System.Text.Json.Serialization;

namespace PedalCircuit.Core;

/// <summary>A whole design: the drawing and the input note. What a .pedal file holds.</summary>
public sealed record Design(Circuit Circuit, Signal Signal);

/// <summary>Thrown when a .pedal file can't be read. The message says why in plain words.</summary>
public sealed class DesignFileException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Saves and opens designs as readable JSON (.pedal files): the parts with their values and
/// grid positions, the wires and their bends, the IN and OUT marks, the partials and the note
/// length. Undo uses the same text as its snapshots. A block on the canvas is saved with the
/// parts inside it, so a design opens on any computer. Reusable blocks for the palette are
/// .block files in the same shape.
/// </summary>
public static class DesignFile
{
    public const string Extension = ".pedal";

    public const string BlockExtension = ".block";

    /// <summary>Goes up when the format changes in a way older versions of the app can't read.</summary>
    public const int FormatVersion = 1;

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    // ----- The file's shape -----

    sealed class FileDto
    {
        public int Format { get; set; }
        public string? App { get; set; }
        public NoteDto? Note { get; set; }
        public List<PartDto>? Parts { get; set; }
        public List<WireDto>? Wires { get; set; }
        public PinRefDto? Input { get; set; }
        public PinRefDto? Output { get; set; }
    }

    sealed class NoteDto
    {
        public double LengthSec { get; set; }
        public List<PartialDto>? Partials { get; set; }
    }

    sealed class PartialDto
    {
        public double FrequencyHz { get; set; }
        public double Amplitude { get; set; }
        public double DecayPerSec { get; set; }
        public double PhaseDeg { get; set; }
        public double DelaySec { get; set; }
    }

    sealed class PartDto
    {
        public string? Kind { get; set; }
        public string? Name { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Rotation { get; set; }
        public double? Value { get; set; }
        public string? PartNumber { get; set; }
        public double? Wiper { get; set; }

        /// <summary>The label's offset [x, y] when the user moved it. Missing means the default spot.</summary>
        public int[]? Label { get; set; }

        /// <summary>For a block: the parts inside it and its outside pins.</summary>
        public BlockDto? Block { get; set; }
    }

    /// <summary>A pin, by the part's place in the parts list (counting from 0) and the pin's name.</summary>
    sealed class PinRefDto
    {
        public int Part { get; set; }
        public string? Pin { get; set; }
    }

    sealed class WireDto
    {
        public PinRefDto? From { get; set; }
        public PinRefDto? To { get; set; }
        public List<int[]>? Bends { get; set; }
    }

    /// <summary>A block's insides. The same shape inside a .pedal file and in a .block file.</summary>
    sealed class BlockDto
    {
        public string? Name { get; set; }
        public string? Description { get; set; }
        public List<PartDto>? Parts { get; set; }
        public List<WireDto>? Wires { get; set; }
        public List<PortDto>? Ports { get; set; }
    }

    /// <summary>A block's outside pin: its name, its side, and the pin inside the block it stands for.</summary>
    sealed class PortDto
    {
        public string? Name { get; set; }
        public string? Side { get; set; }
        public int Part { get; set; }
        public string? Pin { get; set; }
    }

    /// <summary>A .block file: one reusable block for the palette.</summary>
    sealed class BlockFileDto
    {
        public int Format { get; set; }
        public string? App { get; set; }
        public BlockDto? Block { get; set; }
    }

    // ----- Kinds of part, by the name the file uses -----

    internal static string KindOf(Component c) => c switch
    {
        Resistor => "Resistor",
        Capacitor => "Capacitor",
        Inductor => "Inductor",
        Potentiometer => "Potentiometer",
        Diode => "Diode",
        NpnTransistor => "Npn",
        PnpTransistor => "Pnp",
        Jfet => "Jfet",
        PJfet => "PJfet",
        OpAmp => "OpAmp",
        Delay => "Delay",
        Lfo => "Lfo",
        Battery => "Battery",
        Ground => "Ground",
        Block => "Block",
        _ => throw new NotSupportedException($"Can't save a {c.GetType().Name}."),
    };

    /// <summary>A new part by the name a file uses for its kind. Settings left null get the kind's defaults.</summary>
    internal static Component NewPart(string kind, string name, double? value, string? partNumber, double? wiper) =>
        Create(new PartDto { Kind = kind, Name = name, Value = value, PartNumber = partNumber, Wiper = wiper }, 0);

    static Component Create(PartDto p, int index)
    {
        string name = p.Name ?? "";
        double Value(double fallback) => p.Value ?? fallback;
        string Number(string fallback) => string.IsNullOrWhiteSpace(p.PartNumber) ? fallback : p.PartNumber;
        return p.Kind switch
        {
            "Resistor" => new Resistor(name, Value(10e3)),
            "Capacitor" => new Capacitor(name, Value(100e-9)),
            "Inductor" => new Inductor(name, Value(100e-3)),
            "Potentiometer" => new Potentiometer(name, Value(100e3), p.Wiper ?? 0.5),
            "Diode" => new Diode(name, Number("1N4148")),
            "Npn" => new NpnTransistor(name, Number("2N3904")),
            "Pnp" => new PnpTransistor(name, Number("2N3906")),
            "Jfet" => new Jfet(name, Number("J201")),
            "PJfet" => new PJfet(name, Number("2N5460")),
            "OpAmp" => new OpAmp(name, Number("TL072")),
            "Delay" => new Delay(name, Value(8e-3)),
            "Lfo" => new Lfo(name, Value(0.8)),
            "Battery" => new Battery(name, Value(9)),
            "Ground" => new Ground(string.IsNullOrEmpty(name) ? "GND" : name),
            "Block" => BlockFrom(p.Block ?? throw new DesignFileException($"Block {name} has nothing inside it."), name),
            _ => throw new DesignFileException($"Part {index + 1} ('{name}') is a kind this version doesn't know: '{p.Kind}'."),
        };
    }

    internal static double? ValueOf(Component c) => c switch
    {
        TwoTerminal t => t.Value,
        Potentiometer p => p.Value,
        Delay d => d.Seconds,
        Lfo l => l.Hertz,
        Battery b => b.Volts,
        _ => null,
    };

    // ----- Writing -----

    static PartDto ToDto(Component c) => new()
    {
        Kind = KindOf(c),
        Name = c.RefDes,
        X = c.Position.X,
        Y = c.Position.Y,
        Rotation = c.Rotation,
        Value = ValueOf(c),
        PartNumber = (c as Semiconductor)?.PartNumber,
        Wiper = (c as Potentiometer)?.WiperPosition,
        Label = c.LabelOffset is { } l ? [l.X, l.Y] : null,
        Block = c is Block b ? ToDto(b) : null,
    };

    static Dictionary<Component, int> IndexOf(IReadOnlyList<Component> parts)
    {
        var index = new Dictionary<Component, int>();
        for (int i = 0; i < parts.Count; i++) index[parts[i]] = i;
        return index;
    }

    static PinRefDto? Ref(Dictionary<Component, int> index, Pin? pin) =>
        pin is not null && index.TryGetValue(pin.Owner, out var i) ? new PinRefDto { Part = i, Pin = pin.Name } : null;

    static List<WireDto> WiresOf(Circuit circuit, Dictionary<Component, int> index) => circuit.Wires
        .Where(w => index.ContainsKey(w.From.Owner) && index.ContainsKey(w.To.Owner))
        .Select(w => new WireDto
        {
            From = Ref(index, w.From),
            To = Ref(index, w.To),
            Bends = w.Bends.Count == 0 ? null : w.Bends.Select(b => new[] { b.X, b.Y }).ToList(),
        }).ToList();

    static BlockDto ToDto(Block block)
    {
        var index = IndexOf(block.Inner.Components);
        return new BlockDto
        {
            Name = block.BlockName,
            Description = string.IsNullOrEmpty(block.Description) ? null : block.Description,
            Parts = block.Inner.Components.Select(ToDto).ToList(),
            Wires = WiresOf(block.Inner, index),
            Ports = block.Ports.Select(p => new PortDto
            {
                Name = p.Name,
                Side = p.Side.ToString(),
                Part = index.TryGetValue(p.Inner.Owner, out var i) ? i : -1,
                Pin = p.Inner.Name,
            }).ToList(),
        };
    }

    public static string ToJson(Circuit circuit, Signal signal)
    {
        var index = IndexOf(circuit.Components);
        var dto = new FileDto
        {
            Format = FormatVersion,
            App = "The Pedal Circuit Builder",
            Note = new NoteDto
            {
                LengthSec = signal.NoteLengthSec,
                Partials = signal.Partials.Select(p => new PartialDto
                {
                    FrequencyHz = p.FrequencyHz,
                    Amplitude = p.Amplitude,
                    DecayPerSec = p.DecayPerSec,
                    PhaseDeg = p.PhaseDeg,
                    DelaySec = p.DelaySec,
                }).ToList(),
            },
            Parts = circuit.Components.Select(ToDto).ToList(),
            Wires = WiresOf(circuit, index),
            Input = Ref(index, circuit.InputPin),
            Output = Ref(index, circuit.OutputPin),
        };
        return JsonSerializer.Serialize(dto, Json);
    }

    public static void Save(string path, Circuit circuit, Signal signal) =>
        File.WriteAllText(path, ToJson(circuit, signal));

    // ----- Reading -----

    public static Design Load(string path)
    {
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DesignFileException($"Couldn't read {Path.GetFileName(path)}: {ex.Message}", ex);
        }
        return FromJson(text);
    }

    public static Design FromJson(string json)
    {
        FileDto? dto;
        try { dto = JsonSerializer.Deserialize<FileDto>(json, Json); }
        catch (JsonException ex)
        {
            throw new DesignFileException("This isn't a Pedal Circuit Builder design, or it's damaged: " + ex.Message, ex);
        }
        if (dto is null || dto.Format == 0)
            throw new DesignFileException("This isn't a Pedal Circuit Builder design: it has no format number.");
        if (dto.Format > FormatVersion)
            throw new DesignFileException($"This design was saved by a newer version of the app (format {dto.Format}). This version reads format {FormatVersion}.");

        var circuit = ReadCircuit(dto.Parts, dto.Wires);
        circuit.InputPin = FindPin(circuit, dto.Input, "input mark");
        circuit.OutputPin = FindPin(circuit, dto.Output, "output mark");

        var note = dto.Note ?? throw new DesignFileException("The design has no input note.");
        var signal = new Signal(
            (note.Partials ?? []).Select(p => new FreqDef(p.FrequencyHz, p.Amplitude, p.DecayPerSec, p.PhaseDeg, p.DelaySec)).ToList(),
            note.LengthSec);
        try { signal.Validate(); }
        catch (ArgumentException ex) { throw new DesignFileException("The design's input note isn't valid: " + ex.Message, ex); }

        return new Design(circuit, signal);
    }

    static Component ReadPart(PartDto p, int index)
    {
        var c = Create(p, index);
        c.Position = new GridPoint(p.X, p.Y);
        try { c.Rotation = p.Rotation; }
        catch (ArgumentOutOfRangeException) { throw new DesignFileException($"Part {c.RefDes} has a rotation of {p.Rotation}. It must be 0, 90, 180 or 270."); }
        if (p.Label is not null)
        {
            if (p.Label is not { Length: 2 }) throw new DesignFileException($"Part {c.RefDes}'s label position needs two numbers, x and y.");
            c.LabelOffset = new GridPoint(p.Label[0], p.Label[1]);
        }
        return c;
    }

    static Pin? FindPin(Circuit circuit, PinRefDto? r, string what)
    {
        if (r is null) return null;
        if (r.Part < 0 || r.Part >= circuit.Components.Count)
            throw new DesignFileException($"The {what} points to part {r.Part + 1}, but there are only {circuit.Components.Count} parts.");
        var owner = circuit.Components[r.Part];
        return owner.Pins.FirstOrDefault(p => p.Name == r.Pin)
            ?? throw new DesignFileException($"The {what} points to pin '{r.Pin}' of {owner.RefDes}, which has no such pin.");
    }

    /// <summary>Parts and the wires between them, as a circuit with no IN or OUT marks.</summary>
    static Circuit ReadCircuit(List<PartDto>? parts, List<WireDto>? wires)
    {
        var circuit = new Circuit();
        var list = parts ?? [];
        for (int i = 0; i < list.Count; i++) circuit.Add(ReadPart(list[i], i));

        foreach (var w in wires ?? [])
        {
            var from = FindPin(circuit, w.From, "wire") ?? throw new DesignFileException("A wire has no start.");
            var to = FindPin(circuit, w.To, "wire") ?? throw new DesignFileException("A wire has no end.");
            var wire = circuit.Connect(from, to);
            foreach (var b in w.Bends ?? [])
            {
                if (b is not { Length: 2 }) throw new DesignFileException("A wire bend needs two numbers, x and y.");
                wire.Bends.Add(new GridPoint(b[0], b[1]));
            }
        }
        return circuit;
    }

    static Block BlockFrom(BlockDto dto, string refDes)
    {
        string name = string.IsNullOrWhiteSpace(dto.Name) ? "Block" : dto.Name.Trim();
        var inner = ReadCircuit(dto.Parts, dto.Wires);
        var ports = new List<BlockPort>();
        foreach (var p in dto.Ports ?? [])
        {
            if (string.IsNullOrWhiteSpace(p.Name)) throw new DesignFileException($"A pin of the {name} block has no name.");
            if (!Enum.TryParse<PortSide>(p.Side, ignoreCase: true, out var side)) side = PortSide.Left;
            var pin = FindPin(inner, new PinRefDto { Part = p.Part, Pin = p.Pin }, $"{name} block's pin {p.Name}")!;
            ports.Add(new BlockPort(p.Name.Trim(), side, pin));
        }
        if (ports.Select(p => p.Name).Distinct().Count() != ports.Count)
            throw new DesignFileException($"Two pins of the {name} block have the same name.");
        return new Block(refDes, name, inner, ports, dto.Description ?? "");
    }

    /// <summary>A copy of a part under a new name, with the same settings, place and turn. A block's insides are copied too.</summary>
    public static Component CopyPart(Component part, string refDes)
    {
        var dto = ToDto(part);
        dto.Name = refDes;
        return ReadPart(dto, 0);
    }

    // ----- Block files: one reusable block each, for the palette -----

    public static string BlockToJson(Block block) => JsonSerializer.Serialize(new BlockFileDto
    {
        Format = FormatVersion,
        App = "The Pedal Circuit Builder",
        Block = ToDto(block),
    }, Json);

    /// <summary>Reads a .block file. The block is named "B" until it is placed and gets its own name.</summary>
    public static Block BlockFromJson(string json)
    {
        BlockFileDto? dto;
        try { dto = JsonSerializer.Deserialize<BlockFileDto>(json, Json); }
        catch (JsonException ex) { throw new DesignFileException("This isn't a Pedal Circuit Builder block, or it's damaged: " + ex.Message, ex); }
        if (dto?.Block is null || dto.Format == 0)
            throw new DesignFileException("This isn't a Pedal Circuit Builder block.");
        if (dto.Format > FormatVersion)
            throw new DesignFileException($"This block was saved by a newer version of the app (format {dto.Format}). This version reads format {FormatVersion}.");
        return BlockFrom(dto.Block, "B");
    }
}
