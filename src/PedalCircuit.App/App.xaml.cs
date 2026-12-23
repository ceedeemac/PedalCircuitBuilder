using System.Windows;
using PedalCircuit.App.ViewModels;
using PedalCircuit.Audio;
using PedalCircuit.Spice;

namespace PedalCircuit.App;

public partial class App : Application
{
    readonly AudioPlayer _audio = new();
    readonly CancellationTokenSource _closing = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Parts the user imported from SPICE model files load alongside the built-in ones.
        Core.ModelLibrary.UserFolder = Core.ModelLibrary.DefaultUserFolder;
        var vm = new MainViewModel(NgSpiceEngine.Instance, _audio);
        // A .pedal file named on the command line (such as one double-clicked in Explorer) opens; otherwise a demo.
        if (e.Args.FirstOrDefault(a => a.EndsWith(Core.DesignFile.Extension, StringComparison.OrdinalIgnoreCase)) is { } path)
            vm.OpenFile(path);
        else
            vm.LoadDemo();
        if (Core.ModelLibrary.UserProblems is { Count: > 0 } problems)
            vm.Status = "Some imported parts couldn't be read: " + string.Join(" ", problems);
        var window = new MainWindow { DataContext = vm };
        window.Show();

        // The AI helper finds the app by this note, and talks to it over this link.
        if (Environment.ProcessPath is { } exe) Core.AppLink.RememberApp(Core.AppLink.DefaultLocationFile, exe);
        _ = Task.Run(() => Core.AppLink.ListenAsync(Core.AppLink.DefaultPipeName, request => AnswerAsync(request, window, vm), _closing.Token));
    }

    /// <summary>Does what the AI helper asked. Runs off the UI thread, except for changing the canvas.</summary>
    async Task<Core.AppReply> AnswerAsync(Core.AppRequest request, MainWindow window, MainViewModel vm)
    {
        if (request.Command != Core.AppLink.ShowCommand)
            return new(false, "This version of the Pedal Circuit Builder can't do that. The app and the helper need to be the same version.");

        var described = Core.CircuitDescription.Parse(request.Circuit ?? "");
        if (described.Circuit is null)
            return new(false, "The app couldn't read the circuit:\n- " + string.Join("\n- ", described.Problems));
        var arranged = Core.AutoLayout.Arrange(described.Circuit);   // can take seconds, so not on the UI thread
        return await Dispatcher.InvokeAsync(() => window.IsBlockedByDialog
            ? new Core.AppReply(false, "A dialog is open in the Pedal Circuit Builder. Ask the user to close it, then show the circuit again.")
            : window.ShowFromAi(vm, arranged));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _closing.Cancel();
        _audio.Dispose();
        base.OnExit(e);
    }
}
