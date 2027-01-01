using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PedalCircuit.Core;

namespace PedalCircuit.Mcp;

/// <summary>
/// The tools the user's AI gets. They return plain text, since the reader is a language model. Mistakes
/// in a circuit come back as an error result that names every one of them, so the AI can fix them in one go.
/// </summary>
public sealed class PedalTools(Lazy<ISimulator> simulator, AppClient app)
{
    public const string Instructions = """
        These tools design guitar pedal circuits, simulate them with ngspice, and show them in the user's Pedal Circuit Builder app.

        To build a pedal:
        1. Call list_parts once, to see the kinds of part, their pins and the part numbers.
        2. Write the circuit and call test_circuit. Fix what it reports and test again until the circuit simulates and the measurements fit the request. Test a knob's ends with "turns".
        3. Call show_circuit to put it on the canvas. Then tell the user in a few plain sentences what you built and what each knob does. You can't hear it, so ask how it sounds. The app plays every sound at the same peak level by default, so before you ask the user to listen for a change in volume, tell them to untick "Match loudness" next to the playback buttons.

        A complete pedal has a 9 V battery, a capacitor in series with the input, a capacitor in series with the output, and a volume pot. Name each pot after what it does, such as DRIVE, TONE or VOLUME, and wire it so that turning it up (towards 1) gives more. A single-supply op-amp needs a half-supply reference (two equal resistors and a capacitor to ground), with its + input biased to it through a large resistor.

        For echo, chorus, flanger and vibrato, use a Delay. Feed it from a buffer, then mix its OUT with the dry sound through two equal resistors (vibrato is the delayed sound alone).
        - Chorus: a Delay of about 8m, and an Lfo of 0.5 to 1.5 Hz on its MOD pin through a DEPTH pot (LFO OUT to 3, W to MOD, 1 to ground). A flanger is the same with a 1m to 3m delay, a slower Lfo and some feedback.
        - Echo: a Delay of 0.2 to 0.6, with a pot that feeds part of OUT back to IN for REPEATS. Keep the gain round that loop below 1, or it howls. A pot from the battery to ground with W on MOD makes a TIME knob.
        Tell the user to choose a note length of 2 seconds or more, so they can hear the sweep or the repeats.

        The library has no reverb part, so reverb can't be built yet. Say so if the user asks for one.
        """;

    const string CircuitHelp = """
        The circuit. "parts" names every part. "nets" lists the pins that are joined, one list per connection, each pin as PART.PIN. A pin belongs to at most one net. "ground" lists the pins at 0 V; ground is not a part. "input" is the pin the guitar plugs into and "output" the pin that goes to the amp.
        """;

    /// <summary>A small working circuit, in the tool description and in a test that simulates it.</summary>
    public const string Example = """
        {"parts":[{"name":"BAT","kind":"Battery","value":"9"},{"name":"C1","kind":"Capacitor","value":"100n"},{"name":"R1","kind":"Resistor","value":"470k"},{"name":"R2","kind":"Resistor","value":"100k"},{"name":"Q1","kind":"Npn","partNumber":"2N3904"},{"name":"RC","kind":"Resistor","value":"10k"},{"name":"RE","kind":"Resistor","value":"1k"},{"name":"C2","kind":"Capacitor","value":"1u"},{"name":"VOLUME","kind":"Potentiometer","value":"100k","turn":0.7}],"nets":[["BAT.+","R1.1","RC.1"],["C1.2","R1.2","R2.1","Q1.B"],["Q1.C","RC.2","C2.1"],["Q1.E","RE.1"],["C2.2","VOLUME.3"]],"ground":["BAT.-","R2.2","RE.2","VOLUME.1"],"input":"C1.1","output":"VOLUME.W"}
        """;

    public IEnumerable<McpServerTool> All()
    {
        yield return McpServerTool.Create(ListParts, new()
        {
            Name = "list_parts",
            Title = "List parts",
            Description = "Lists the kinds of part a circuit can use, with their pins, and every part number in the library.",
            ReadOnly = true, OpenWorld = false,
        });
        yield return WithCircuitSchema(McpServerTool.Create(TestCircuit, new()
        {
            Name = "test_circuit",
            Title = "Test a circuit",
            Description = "Checks a circuit's wiring, simulates it, and measures its gain, distortion, frequency response, DC voltages and transistor bias. "
                + "It changes nothing in the app. If the wiring is wrong it says what to fix. Example circuit, a one-transistor boost: " + Example,
            ReadOnly = true, OpenWorld = false,
        }));
        yield return WithCircuitSchema(McpServerTool.Create(ShowCircuit, new()
        {
            Name = "show_circuit",
            Title = "Show a circuit in the app",
            Description = "Draws a circuit on the canvas of the user's Pedal Circuit Builder, opening the app if needed. It replaces what is on the canvas, "
                + "but never a saved file, and the user can undo it. Use test_circuit first. The circuit has the same form as there.",
            ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false,
        }));
    }

    // ----- The tools -----

    internal static string ListParts()
    {
        ModelLibrary.Reload();   // the user may have imported a part since the last call
        var sb = new StringBuilder();
        sb.AppendLine("Kinds of part:");
        foreach (var kind in CircuitDescription.Kinds)
        {
            var pins = string.Join(", ", CircuitDescription.PinsOf(kind));
            sb.AppendLine($"- {kind}: pins {pins}. {About(kind)}");
        }
        sb.AppendLine().AppendLine("Values are written like 470, 4.7k, 1M, 100n or 2.2u.");
        sb.AppendLine().AppendLine("Part numbers:");
        foreach (var kind in CircuitDescription.Kinds)
        {
            if (CircuitDescription.ModelKindOf(kind) is not { } modelKind) continue;
            foreach (var m in ModelLibrary.OfKind(modelKind).OrderBy(m => m.PartNumber, StringComparer.OrdinalIgnoreCase))
                sb.AppendLine($"- {m.PartNumber} ({kind}){(ModelLibrary.IsUserPart(m.PartNumber) ? ", imported by the user" : "")}: {m.Description}");
        }
        return sb.ToString();
    }

    static string About(string kind) => kind switch
    {
        "Potentiometer" => "Needs a value. A knob: \"turn\" from 0 (W at pin 1) to 1 (W at pin 3). For a volume knob: signal to 3, output from W, 1 to ground. The taper is linear.",
        "Diode" => "Needs a partNumber. A is the anode, K the cathode. LEDs are diodes too.",
        "OpAmp" => "Needs a partNumber. One amplifier, even if the real chip is a dual. V+ and V- must be wired, to the battery and ground.",
        "Delay" => "Needs a value, its time in seconds: 8m is 8 ms, 0.3 is 300 ms. From 0.5m to 2. OUT repeats IN that much later, and rests at GND whatever the DC on IN. Each volt on MOD makes the time 10% longer, and each volt below GND 10% shorter. MOD may be left unwired. GND goes to ground. It needs no supply.",
        "Lfo" => "Needs a value, its rate in Hz, from 0.05 to 20. OUT is a sine wave, 3 V each way around GND. GND goes to ground. It needs no supply.",
        "Battery" => "9 V unless it has a value.",
        "Resistor" or "Capacitor" or "Inductor" => "Needs a value.",
        _ => "Needs a partNumber.",
    };

    async Task<CallToolResult> TestCircuit(
        [Description(CircuitHelp)] JsonElement circuit,
        [Description("Optional. Tries pots at other settings for this test only, by name, such as {\"DRIVE\": 0}. From 0 to 1.")] Dictionary<string, double>? turns = null,
        CancellationToken cancellationToken = default)
    {
        ModelLibrary.Reload();
        var described = CircuitDescription.Parse(TextOf(circuit));
        if (described.Circuit is not { } built) return Problems(described.Problems);

        var badTurns = new List<string>();
        foreach (var (name, turn) in turns ?? [])
        {
            var pot = built.Components.OfType<Potentiometer>().FirstOrDefault(p => p.RefDes.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (pot is null) badTurns.Add($"\"turns\" names {name}, which isn't a potentiometer in this circuit.");
            else pot.WiperPosition = turn;   // out of range is reported with the wiring
        }
        if (badTurns.Count > 0) return Problems(badTurns);

        try
        {
            var report = await CircuitTester.TestAsync(built, simulator.Value, cancellationToken);
            return Result(report.Describe(), isError: !report.IsValid);
        }
        catch (Spice.SimulationException ex)
        {
            var log = string.Join("\n", ex.Log.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(12));
            return Result($"ngspice couldn't simulate the circuit: {ex.Message}\nThe end of its log:\n{log}", isError: true);
        }
        catch (InvalidOperationException ex) { return Result(ex.Message, isError: true); }
    }

    async Task<CallToolResult> ShowCircuit([Description(CircuitHelp)] JsonElement circuit, CancellationToken cancellationToken = default)
    {
        ModelLibrary.Reload();
        var json = TextOf(circuit);
        var described = CircuitDescription.Parse(json);
        if (described.Circuit is not { } built) return Problems(described.Problems);
        var wiring = Netlister.Build(built).Problems;
        if (wiring.Count > 0) return Problems(wiring.Select(p => p.Message));

        try
        {
            var reply = await app.ShowAsync(json, cancellationToken);
            return Result(reply.Message, isError: !reply.Ok);
        }
        catch (AppLinkException ex) { return Result(ex.Message, isError: true); }
    }

    // ----- Helpers -----

    /// <summary>The circuit as JSON on one line. Some AI apps send an object as a string of JSON, which works too.</summary>
    static string TextOf(JsonElement circuit) =>
        circuit.ValueKind == JsonValueKind.String ? circuit.GetString()! : JsonSerializer.Serialize(circuit);

    static CallToolResult Problems(IEnumerable<string> problems) =>
        Result(CircuitTestReport.Failed(problems.ToList()).Describe(), isError: true);

    static CallToolResult Result(string text, bool isError) =>
        new() { Content = [new TextContentBlock { Text = text }], IsError = isError };

    /// <summary>
    /// Describes the "circuit" argument in full. The SDK can't work it out, because the tools take it as raw
    /// JSON so that <see cref="CircuitDescription"/> can report every mistake in its own words.
    /// </summary>
    static McpServerTool WithCircuitSchema(McpServerTool tool)
    {
        static JsonObject Text(string about) => new() { ["type"] = "string", ["description"] = about };
        static JsonObject ListOf(JsonNode items) => new() { ["type"] = "array", ["items"] = items };

        var part = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["name"] = Text("Its own name, with no spaces or dots, such as R1 or DRIVE."),
                ["kind"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. CircuitDescription.Kinds.Select(k => JsonValue.Create(k))]) },
                ["value"] = new JsonObject { ["type"] = new JsonArray("string", "number"), ["description"] = "Such as 4.7k, 100n or 1M. Seconds for a Delay, Hz for an Lfo." },
                ["partNumber"] = Text("From list_parts. Diodes, transistors, JFETs and op-amps need one."),
                ["turn"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1, ["description"] = "Where a pot's knob is set." },
            },
            ["required"] = new JsonArray("name", "kind"),
        };
        var circuit = new JsonObject
        {
            ["type"] = "object",
            ["description"] = CircuitHelp,
            ["properties"] = new JsonObject
            {
                ["parts"] = ListOf(part),
                ["nets"] = ListOf(ListOf(Text("A pin, such as Q1.B."))),
                ["ground"] = ListOf(Text("A pin at 0 V, such as BAT.-.")),
                ["input"] = Text("The pin the guitar plugs into, such as C1.1."),
                ["output"] = Text("The pin that goes to the amp, such as VOLUME.W."),
            },
            ["required"] = new JsonArray("parts", "nets", "ground", "input", "output"),
        };

        var schema = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText())!;
        schema["properties"]!["circuit"] = circuit;
        tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(schema);
        return tool;
    }
}
