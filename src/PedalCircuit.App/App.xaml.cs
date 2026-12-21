using System.Windows;
using PedalCircuit.App.ViewModels;
using PedalCircuit.Audio;
using PedalCircuit.Spice;

namespace PedalCircuit.App;

public partial class App : Application
{
    readonly AudioPlayer _audio = new();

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
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _audio.Dispose();
        base.OnExit(e);
    }
}
