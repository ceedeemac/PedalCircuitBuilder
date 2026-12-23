using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PedalCircuit.Core;
using PedalCircuit.Mcp;
using PedalCircuit.Spice;

namespace PedalCircuit.Tests;

/// <summary>The measurements an AI gets, checked against circuits whose answers are known.</summary>
[Collection("ngspice")]
public class CircuitTesterTests
{
    static async Task<CircuitTestReport> Test(string description)
    {
        var result = CircuitDescription.Parse(description);
        Assert.Empty(result.Problems);
        return await CircuitTester.TestAsync(result.Circuit!, NgSpiceEngine.Instance);
    }

    [Fact]
    public async Task Low_pass_filter_measures_as_the_formula_says()
    {
        var report = await Test("""
            { "parts": [ { "name": "R1", "kind": "Resistor", "value": "4.7k" }, { "name": "C1", "kind": "Capacitor", "value": "100n" } ],
              "nets": [["R1.2", "C1.1"]], "ground": ["C1.2"], "input": "R1.1", "output": "C1.1" }
            """);
        Assert.True(report.IsValid);
        foreach (var (hz, gain) in report.Response)
        {
            double x = 2 * Math.PI * hz * 4700 * 100e-9;
            // At 7.7 kHz the simulator takes only six steps per cycle, so it is a little off there.
            Assert.Equal(-10 * Math.Log10(1 + x * x), gain, hz < 5000 ? 0.4 : 1.0);
        }
        Assert.All(report.Tones, t => Assert.InRange(t.DistortionPercent, 0, 0.5));
        Assert.Empty(report.Warnings());
    }

    [Fact]
    public async Task Clipping_diodes_distort_more_when_played_harder()
    {
        var report = await Test(DescribedCircuits.Overdrive);
        Assert.True(report.IsValid);
        Assert.True(report.Tones[2].DistortionPercent > 5, report.Describe());
        // A pair of equal diodes clips both sides alike: odd harmonics.
        Assert.True(report.Tones[1].ThirdPercent > report.Tones[1].SecondPercent, report.Describe());
        // Clipping: 15 times the input gives much less than 15 times the output.
        Assert.True(report.Tones[2].OutputRms < 8 * report.Tones[0].OutputRms, report.Describe());
        Assert.Contains(report.Voltages, v => v.Pins.Contains("BAT.+") && Math.Abs(v.Volts - 9) < 0.01);
    }

    [Fact]
    public async Task Output_without_a_capacitor_is_warned_about()
    {
        var report = await Test(PedalTools.Example
            .Replace("\"output\":\"VOLUME.W\"", "\"output\":\"Q1.C\"").Replace("\"VOLUME.3\"", "\"VOLUME.3\",\"VOLUME.W\""));
        Assert.True(report.IsValid, report.Describe());
        Assert.Contains(report.Warnings(), w => w.Contains("V DC"));
    }

    [Fact]
    public async Task Silent_output_is_warned_about()
    {
        var report = await Test(PedalTools.Example.Replace("\"turn\":0.7", "\"turn\":0"));
        Assert.Contains(report.Warnings(), w => w.Contains("silent"));
    }

    [Theory]
    [InlineData(1684, "1684")]
    [InlineData(4.5249, "4.52")]
    [InlineData(-0.01234, "-0.0123")]
    [InlineData(0, "0")]
    [InlineData(1e-12, "0")]
    [InlineData(-1e-12, "0")]
    [InlineData(double.NaN, "?")]
    public void Numbers_are_short_and_plain(double value, string expected) => Assert.Equal(expected, CircuitTester.F(value));
}

/// <summary>The helper as an AI app sees it: a real MCP client talks to the built program over standard input and output.</summary>
public class McpHelperTests
{
    static async Task<McpClient> Start() => await McpClient.CreateAsync(new StdioClientTransport(new()
    {
        Name = "helper",
        Command = "dotnet",
        Arguments = [typeof(PedalTools).Assembly.Location],
    }));

    static Dictionary<string, object?> Args(string circuit, object? turns = null)
    {
        var args = new Dictionary<string, object?> { ["circuit"] = JsonSerializer.Deserialize<JsonElement>(circuit) };
        if (turns is not null) args["turns"] = turns;
        return args;
    }

    static string TextOf(CallToolResult r) => Assert.IsType<TextContentBlock>(Assert.Single(r.Content)).Text;

    [Fact]
    public async Task Helper_lists_parts_and_tests_circuits()
    {
        await using var client = await Start();
        Assert.Contains("list_parts", client.ServerInstructions);
        Assert.Contains("Match loudness", client.ServerInstructions);

        var tools = await client.ListToolsAsync();
        Assert.Equal(["list_parts", "show_circuit", "test_circuit"], tools.Select(t => t.Name).Order());
        var schema = tools.Single(t => t.Name == "test_circuit").JsonSchema;
        var circuit = schema.GetProperty("properties").GetProperty("circuit");
        Assert.Equal(CircuitDescription.Kinds.Count, circuit.GetProperty("properties").GetProperty("parts")
            .GetProperty("items").GetProperty("properties").GetProperty("kind").GetProperty("enum").GetArrayLength());
        Assert.Equal(["circuit"], schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));

        var parts = TextOf(await client.CallToolAsync("list_parts"));
        Assert.Contains("- OpAmp: pins -, +, OUT, V+, V-", parts);
        Assert.Contains("- J201 (Jfet)", parts);

        var good = await client.CallToolAsync("test_circuit", Args(PedalTools.Example));
        Assert.True(good.IsError is not true, TextOf(good));
        Assert.Contains("The circuit simulates.", TextOf(good));
        Assert.DoesNotContain("Warnings", TextOf(good));

        // The same circuit with its volume turned down, for this test only.
        var quiet = await client.CallToolAsync("test_circuit", Args(PedalTools.Example, new Dictionary<string, double> { ["volume"] = 0 }));
        Assert.Contains("silent", TextOf(quiet));
        var wrongKnob = await client.CallToolAsync("test_circuit", Args(PedalTools.Example, new Dictionary<string, double> { ["TONE"] = 0 }));
        Assert.True(wrongKnob.IsError);
        Assert.Contains("TONE", TextOf(wrongKnob));

        // Some AI apps send the circuit as a string of JSON.
        var asText = await client.CallToolAsync("test_circuit", new Dictionary<string, object?> { ["circuit"] = PedalTools.Example });
        Assert.True(asText.IsError is not true, TextOf(asText));
    }

    [Fact]
    public async Task Every_mistake_comes_back_in_plain_words()
    {
        await using var client = await Start();
        var bad = await client.CallToolAsync("test_circuit", Args(PedalTools.Example.Replace("Q1.B", "Q1.X").Replace("\"10k\"", "\"ten\"")));
        Assert.True(bad.IsError);
        Assert.Contains("has no pin X", TextOf(bad));
        Assert.Contains("'ten'", TextOf(bad));

        // Wiring mistakes are caught before a circuit reaches the canvas.
        var loose = await client.CallToolAsync("show_circuit", Args(PedalTools.Example.Replace("[\"Q1.E\",\"RE.1\"],", "")));
        Assert.True(loose.IsError);
        Assert.Contains("can't be simulated yet", TextOf(loose));
    }
}

/// <summary>The link between the helper and the app, with a stand-in for the app.</summary>
public class AppLinkTests
{
    static string NewPipe() => "pcb-test-" + Guid.NewGuid().ToString("N")[..8];
    static readonly TimeSpan Soon = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Requests_are_answered_one_after_another()
    {
        var pipe = NewPipe();
        using var stop = new CancellationTokenSource();
        var listening = AppLink.ListenAsync(pipe, r => r.Command == "boom"
            ? throw new InvalidOperationException("no such thing")
            : Task.FromResult(new AppReply(true, r.Circuit!.Length.ToString())), stop.Token);

        // A long circuit with line breaks and symbols arrives whole.
        var circuit = string.Concat(Enumerable.Repeat("{ \"Ω\":\n1 }", 20_000));
        Assert.Equal(new AppReply(true, circuit.Length.ToString()), await AppLink.SendAsync(pipe, new("show", circuit), Soon));
        // A request that goes wrong gets an answer and doesn't end the link.
        var failed = await AppLink.SendAsync(pipe, new("boom"), Soon);
        Assert.False(failed.Ok);
        Assert.Contains("no such thing", failed.Message);
        Assert.True((await AppLink.SendAsync(pipe, new("show", "x"), Soon)).Ok);

        stop.Cancel();
        await listening.WaitAsync(Soon);
    }

    [Fact]
    public async Task App_that_isnt_running_is_opened_first()
    {
        var pipe = NewPipe();
        var note = Path.Combine(Path.GetTempPath(), pipe, "app-path.txt");
        using var stop = new CancellationTokenSource();
        try
        {
            string? opened = null;
            var app = new AppClient
            {
                PipeName = pipe,
                LocationFile = note,
                Open = exe => { opened = exe; _ = AppLink.ListenAsync(pipe, _ => Task.FromResult(new AppReply(true, "shown")), stop.Token); },
            };

            // Never started here: nothing to open, so the user has to.
            var unknown = await app.ShowAsync("{}", default);
            Assert.False(unknown.Ok);
            Assert.Contains("Ask the user to start it", unknown.Message);
            Assert.Null(opened);

            var exe = typeof(AppLinkTests).Assembly.Location;
            AppLink.RememberApp(note, exe);
            Assert.Equal(new AppReply(true, "shown"), await app.ShowAsync("{}", default));
            Assert.Equal(exe, opened);
        }
        finally
        {
            stop.Cancel();
            if (Directory.Exists(Path.GetDirectoryName(note))) Directory.Delete(Path.GetDirectoryName(note)!, true);
        }
    }
}

public class UndoDocumentTests
{
    [Fact]
    public void Undo_past_a_new_design_goes_back_to_the_old_one()
    {
        var h = new UndoHistory();
        h.Reset("a");
        int mine = h.Document;
        h.Record("a2");
        Assert.Equal(mine, h.Document);

        Assert.False(h.Record("a2", newDocument: true));   // the same drawing: still the user's own design
        Assert.Equal(mine, h.Document);

        h.Record("ai", newDocument: true);
        int ais = h.Document;
        Assert.NotEqual(mine, ais);
        h.Record("ai, edited");
        Assert.Equal(ais, h.Document);

        h.Undo(); h.Undo();
        Assert.Equal("a2", h.Current);
        Assert.Equal(mine, h.Document);
        h.Redo();
        Assert.Equal(ais, h.Document);

        // A number is never used again, even after its steps are dropped.
        h.Undo();
        h.Record("ai 2", newDocument: true);
        Assert.NotEqual(ais, h.Document);
        Assert.NotEqual(mine, h.Document);
    }
}
