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
/// length. Undo uses the same text as its snapshots.
/// </summary>
public static class DesignFile
{
    public const string Extension = ".pedal";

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

    // ----- Kinds of part, by the name the file uses -----

    static string KindOf(Component c) => c switch
    {
        Resistor => "Resistor",
        Capacitor => "Capacitor",
        Inductor => "Inductor",
        Potentiometer => "Potentiometer",
        Diode => "Diode",
        NpnTransistor => "Npn",
        PnpTransistor => "Pnp",
        Jfet => "Jfet",
        OpAmp => "OpAmp",
        Battery => "Battery",
        Ground => "Ground",
        _ => throw new NotSupportedException($"Can't save a {c.GetType().Name}."),
    };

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
            "OpAmp" => new OpAmp(name, Number("TL072")),
            "Battery" => new Battery(name, Value(9)),
            "Ground" => new Ground(string.IsNullOrEmpty(name) ? "GND" : name),
            _ => throw new DesignFileException($"Part {index + 1} ('{name}') is a kind this version doesn't know: '{p.Kind}'."),
        };
    }

    static double? ValueOf(Component c) => c switch
    {
        TwoTerminal t => t.Value,
        Potentiometer p => p.Value,
        Battery b => b.Volts,
        _ => null,
    };

    // ----- Writing -----

    public static string ToJson(Circuit circuit, Signal signal)
    {
        var index = new Dictionary<Component, int>();
        for (int i = 0; i < circuit.Components.Count; i++) index[circuit.Components[i]] = i;
        PinRefDto? Ref(Pin? pin) => pin is not null && index.TryGetValue(pin.Owner, out var i)
            ? new PinRefDto { Part = i, Pin = pin.Name }
            : null;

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
            Parts = circuit.Components.Select(c => new PartDto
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
            }).ToList(),
            Wires = circuit.Wires
                .Where(w => index.ContainsKey(w.From.Owner) && index.ContainsKey(w.To.Owner))
                .Select(w => new WireDto
                {
                    From = Ref(w.From),
                    To = Ref(w.To),
                    Bends = w.Bends.Count == 0 ? null : w.Bends.Select(b => new[] { b.X, b.Y }).ToList(),
                }).ToList(),
            Input = Ref(circuit.InputPin),
            Output = Ref(circuit.OutputPin),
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

        var circuit = new Circuit();
        var parts = dto.Parts ?? [];
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var c = Create(p, i);
            c.Position = new GridPoint(p.X, p.Y);
            try { c.Rotation = p.Rotation; }
            catch (ArgumentOutOfRangeException) { throw new DesignFileException($"Part {c.RefDes} has a rotation of {p.Rotation}. It must be 0, 90, 180 or 270."); }
            if (p.Label is not null)
            {
                if (p.Label is not { Length: 2 }) throw new DesignFileException($"Part {c.RefDes}'s label position needs two numbers, x and y.");
                c.LabelOffset = new GridPoint(p.Label[0], p.Label[1]);
            }
            circuit.Add(c);
        }

        Pin? Find(PinRefDto? r, string what)
        {
            if (r is null) return null;
            if (r.Part < 0 || r.Part >= circuit.Components.Count)
                throw new DesignFileException($"The {what} points to part {r.Part + 1}, but there are only {circuit.Components.Count} parts.");
            var owner = circuit.Components[r.Part];
            return owner.Pins.FirstOrDefault(p => p.Name == r.Pin)
                ?? throw new DesignFileException($"The {what} points to pin '{r.Pin}' of {owner.RefDes}, which has no such pin.");
        }

        foreach (var w in dto.Wires ?? [])
        {
            var from = Find(w.From, "wire") ?? throw new DesignFileException("A wire has no start.");
            var to = Find(w.To, "wire") ?? throw new DesignFileException("A wire has no end.");
            var wire = circuit.Connect(from, to);
            foreach (var b in w.Bends ?? [])
            {
                if (b is not { Length: 2 }) throw new DesignFileException("A wire bend needs two numbers, x and y.");
                wire.Bends.Add(new GridPoint(b[0], b[1]));
            }
        }
        circuit.InputPin = Find(dto.Input, "input mark");
        circuit.OutputPin = Find(dto.Output, "output mark");

        var note = dto.Note ?? throw new DesignFileException("The design has no input note.");
        var signal = new Signal(
            (note.Partials ?? []).Select(p => new FreqDef(p.FrequencyHz, p.Amplitude, p.DecayPerSec, p.PhaseDeg, p.DelaySec)).ToList(),
            note.LengthSec);
        try { signal.Validate(); }
        catch (ArgumentException ex) { throw new DesignFileException("The design's input note isn't valid: " + ex.Message, ex); }

        return new Design(circuit, signal);
    }
}
