using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace PedalCircuit.Core;

/// <summary>What the AI helper asks of the running app. One line of JSON on the pipe.</summary>
/// <param name="Command">What to do, such as <see cref="AppLink.ShowCommand"/>.</param>
/// <param name="Circuit">A circuit in the <see cref="CircuitDescription"/> format.</param>
public sealed record AppRequest(string Command, string? Circuit = null);

/// <summary>The app's answer, in words that can be passed on to the user.</summary>
public sealed record AppReply(bool Ok, string Message);

/// <summary>The app isn't running, or something is wrong with the link to it.</summary>
public sealed class AppLinkException(string message, bool notRunning = false) : Exception(message)
{
    public bool NotRunning { get; } = notRunning;
}

/// <summary>
/// The private link between the AI helper and the app: a named pipe on this computer that only the
/// same Windows user can open. Each connection carries one request and one reply. No request saves
/// or opens a file, so the helper can never write over the user's designs.
/// </summary>
public static class AppLink
{
    /// <summary>Puts a circuit on the canvas, as an unsaved design.</summary>
    public const string ShowCommand = "show";

    /// <summary>The pipe the app listens on. The user's name keeps two people signed in to one computer apart.</summary>
    public static string DefaultPipeName => "PedalCircuitBuilder." + Environment.UserName;

    // ----- The app's side -----

    /// <summary>
    /// Answers requests, one at a time, until cancelled. If another copy of the app already has the
    /// pipe, this waits for that copy to close and then takes over.
    /// </summary>
    public static async Task ListenAsync(string pipeName, Func<AppRequest, Task<AppReply>> answer, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(ct);
                await AnswerOneAsync(pipe, answer, ct);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another copy of the app has the pipe, or the helper went away mid-request.
                try { await Task.Delay(TimeSpan.FromSeconds(1), ct); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    static async Task AnswerOneAsync(Stream pipe, Func<AppRequest, Task<AppReply>> answer, CancellationToken ct)
    {
        AppReply reply;
        try
        {
            var line = await ReadLineAsync(pipe, ct);
            var request = line is null ? null : JsonSerializer.Deserialize<AppRequest>(line);
            if (request is null) return;   // connected and left without asking anything
            reply = await answer(request);
        }
        catch (Exception ex) when (ex is not (IOException or OperationCanceledException))
        {
            // One bad request must not end the link.
            reply = new AppReply(false, "The app couldn't do that: " + ex.Message);
        }
        await WriteLineAsync(pipe, JsonSerializer.Serialize(reply), ct);

        // Closing the pipe can throw away a reply the helper hasn't read yet, so let the helper hang up first.
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
        patience.CancelAfter(TimeSpan.FromSeconds(5));
        try { _ = await pipe.ReadAsync(new byte[1], patience.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }

    // ----- The helper's side -----

    /// <summary>Sends one request and waits for the reply. Throws <see cref="AppLinkException"/> if the app can't be reached.</summary>
    public static async Task<AppReply> SendAsync(string pipeName, AppRequest request, TimeSpan connectTimeout, CancellationToken ct = default)
    {
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try { await pipe.ConnectAsync(connectTimeout, ct); }
        catch (TimeoutException) { throw new AppLinkException("The Pedal Circuit Builder isn't running, or it is busy.", notRunning: true); }
        catch (UnauthorizedAccessException)
        {
            throw new AppLinkException("Windows blocked the link to the Pedal Circuit Builder. This happens when the app, or the Visual Studio that started it, runs as administrator. Close it and start it normally.");
        }
        try
        {
            await WriteLineAsync(pipe, JsonSerializer.Serialize(request), ct);
            var line = await ReadLineAsync(pipe, ct);
            if (line is not null && JsonSerializer.Deserialize<AppReply>(line) is { } reply) return reply;
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
        throw new AppLinkException("The Pedal Circuit Builder closed before it answered.");
    }

    static async Task WriteLineAsync(Stream stream, string text, CancellationToken ct)
    {
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text + "\n"), ct);
        await stream.FlushAsync(ct);
    }

    static async Task<string?> ReadLineAsync(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        return await reader.ReadLineAsync(ct);
    }

    // ----- Finding the app -----

    /// <summary>Where the app notes its own location each time it starts, so the helper can open it later.</summary>
    public static string DefaultLocationFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pedal Circuit Builder", "app-path.txt");

    /// <summary>Notes where the app is. A failure is ignored: the app works, and the user can open it by hand.</summary>
    public static void RememberApp(string locationFile, string exePath)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(locationFile)!);
            File.WriteAllText(locationFile, exePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The app's .exe as it was last started, or null if it never ran here or has moved.</summary>
    public static string? FindApp(string locationFile)
    {
        try
        {
            var path = File.ReadAllText(locationFile).Trim();
            return File.Exists(path) ? path : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
