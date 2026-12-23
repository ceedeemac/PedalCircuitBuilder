using System.Diagnostics;
using PedalCircuit.Core;

namespace PedalCircuit.Mcp;

/// <summary>Sends circuits to the app, opening it first if it isn't running.</summary>
public sealed class AppClient
{
    static readonly TimeSpan WhenRunning = TimeSpan.FromSeconds(2);
    static readonly TimeSpan WhenStarting = TimeSpan.FromSeconds(30);

    public string PipeName { get; init; } = AppLink.DefaultPipeName;
    public string LocationFile { get; init; } = AppLink.DefaultLocationFile;

    /// <summary>Starts the app at this path. Replaced in tests.</summary>
    public Action<string> Open { get; init; } = OpenFromExplorer;

    public async Task<AppReply> ShowAsync(string circuitJson, CancellationToken ct)
    {
        var request = new AppRequest(AppLink.ShowCommand, circuitJson);
        try { return await AppLink.SendAsync(PipeName, request, WhenRunning, ct); }
        catch (AppLinkException ex) when (ex.NotRunning) { }

        if (AppLink.FindApp(LocationFile) is not { } exe)
            return new(false, "The Pedal Circuit Builder isn't running, and it hasn't been started on this computer since it was last moved. Ask the user to start it, then show the circuit again.");
        Open(exe);
        return await AppLink.SendAsync(PipeName, request, WhenStarting, ct);
    }

    /// <summary>
    /// Has Explorer start the app, as if the user had double-clicked it. Started directly, it would belong
    /// to the AI app, which may close everything it started when it exits, along with any unsaved work.
    /// </summary>
    static void OpenFromExplorer(string exe) => Process.Start("explorer.exe", $"\"{exe}\"");
}
