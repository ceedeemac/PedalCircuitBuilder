using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PedalCircuit.Core;
using PedalCircuit.Mcp;
using PedalCircuit.Spice;

// Parts the user imported work here just as they do in the app.
ModelLibrary.UserFolder = ModelLibrary.DefaultUserFolder;

var tools = new PedalTools(new Lazy<ISimulator>(() => NgSpiceEngine.Instance), new AppClient());
var options = new McpServerOptions
{
    ServerInfo = new Implementation
    {
        Name = "pedal-circuit-builder",
        Title = "Pedal Circuit Builder",
        Version = typeof(PedalTools).Assembly.GetName().Version!.ToString(3),
    },
    ServerInstructions = PedalTools.Instructions,
    ToolCollection = [.. tools.All()],
};

// The AI app starts this program and talks to it over standard input and output, until it closes them.
await using var transport = new StdioServerTransport(options);
await using var server = McpServer.Create(transport, options);
await server.RunAsync();
