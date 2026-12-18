using System.Windows;
using PedalBoard.App.ViewModels;
using PedalBoard.Audio;
using PedalBoard.Spice;

namespace PedalBoard.App;

public partial class App : Application
{
    readonly AudioPlayer _audio = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new MainWindow { DataContext = new MainViewModel(NgSpiceEngine.Instance, _audio) };
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _audio.Dispose();
        base.OnExit(e);
    }
}
