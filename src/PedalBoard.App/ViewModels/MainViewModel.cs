using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using PedalBoard.Audio;
using PedalBoard.Core;

namespace PedalBoard.App.ViewModels;

public record DemoChoice(string Name, Func<Circuit> Build)
{
    public override string ToString() => Name;
}

public partial class MainViewModel(ISimulator simulator, IAudioOutput audio) : ObservableObject
{
    public EditorViewModel Editor { get; } = new();

    public IReadOnlyList<DemoChoice> Demos { get; } =
    [
        new("Transistor boost (9 V)", DemoCircuits.TransistorBoost),
        new("RC low-pass", DemoCircuits.RcLowPass),
    ];

    [ObservableProperty] DemoChoice? _selectedDemo;
    [ObservableProperty] string _deckText = "";
    [ObservableProperty] string _log = "";
    [ObservableProperty] string _status = "Pick a demo circuit and press Run.";
    [ObservableProperty] PointCollection _inputWave = [];
    [ObservableProperty] PointCollection _outputWave = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    bool _isRunning;

    SimResult? _last;
    readonly Signal _signal = DemoCircuits.LowEString();

    [RelayCommand(CanExecute = nameof(CanRun))]
    async Task RunAsync()
    {
        var demo = SelectedDemo ?? Demos[0];
        IsRunning = true;
        Status = $"Simulating {demo.Name}...";
        try
        {
            DeckText = DeckWriter.Build(demo.Name, demo.Build(), _signal);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _last = await simulator.RunAsync(DeckText, "out");
            Log = _last.Log;
            InputWave = ToPoints(_last.Input);
            OutputWave = ToPoints(_last.Output);
            Status = $"Done: {_last.Time.Length:N0} samples in {sw.Elapsed.TotalSeconds:F1} s. Press Play Output.";
            PlayOutputCommand.NotifyCanExecuteChanged();
            PlayInputCommand.NotifyCanExecuteChanged();
            SaveWavCommand.NotifyCanExecuteChanged();
        }
        catch (Exception ex)
        {
            Log = ex switch
            {
                Spice.SimulationException se => se.Log,
                NetlistException ne => ne.Message,
                _ => ex.ToString(),
            };
            Status = ex is NetlistException
                ? "The circuit has problems. See the log."
                : "Simulation failed: " + ex.Message;
        }
        finally { IsRunning = false; }
    }
    bool CanRun() => !IsRunning;

    [RelayCommand(CanExecute = nameof(HasResult))]
    void PlayInput() => audio.Play(_last!.Input, DeckWriter.SampleRate);

    [RelayCommand(CanExecute = nameof(HasResult))]
    void PlayOutput() => audio.Play(_last!.Output, DeckWriter.SampleRate);

    [RelayCommand]
    void Stop() => audio.Stop();

    [RelayCommand(CanExecute = nameof(HasResult))]
    void SaveWav()
    {
        var dlg = new SaveFileDialog { Filter = "WAV file (*.wav)|*.wav", FileName = "output.wav" };
        if (dlg.ShowDialog() == true)
        {
            AudioPlayer.SaveWav(dlg.FileName, _last!.Output, DeckWriter.SampleRate);
            Status = "Saved " + dlg.FileName;
        }
    }
    bool HasResult() => _last is not null;

    /// <summary>First 40 ms of a waveform, scaled into a 600 x 100 box for the preview.</summary>
    static PointCollection ToPoints(double[] y)
    {
        const double width = 600, height = 100;
        int n = Math.Min(y.Length, DeckWriter.SampleRate / 25);
        var pts = new PointCollection(n);
        if (n == 0) return pts;
        double mean = y.Take(n).Average();
        double peak = Math.Max(1e-12, y.Take(n).Max(v => Math.Abs(v - mean)));
        for (int i = 0; i < n; i++)
            pts.Add(new Point(i * width / n, height / 2 - (y[i] - mean) / peak * height * 0.45));
        pts.Freeze();
        return pts;
    }
}
