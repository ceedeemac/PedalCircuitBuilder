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

public partial class MainViewModel : ObservableObject
{
    readonly ISimulator simulator;
    readonly IAudioOutput audio;

    public const int DeckTab = 0, LogTab = 1, BiasTab = 2;

    public MainViewModel(ISimulator simulator, IAudioOutput audio)
    {
        this.simulator = simulator;
        this.audio = audio;
        // Run needs something to simulate, so it follows the parts on the canvas.
        Editor.Parts.CollectionChanged += (_, _) => RunCommand.NotifyCanExecuteChanged();
        Editor.Changed += (_, _) => RecheckStale();
        FreqDefs.Changed += (_, _) => OnNoteChanged();
        OnNoteChanged();
    }

    public EditorViewModel Editor { get; } = new();

    public FreqDefEditorViewModel FreqDefs { get; } = new();

    public IReadOnlyList<PartKind> Palette => PartCatalog.All;

    public IReadOnlyList<DemoChoice> Demos { get; } =
    [
        new("Transistor boost (9 V)", DemoCircuits.TransistorBoost),
        new("RC low-pass", DemoCircuits.RcLowPass),
    ];

    [ObservableProperty] DemoChoice? _selectedDemo;

    /// <summary>Puts the selected demo (the first one if none is picked) on the canvas.</summary>
    [RelayCommand]
    public void LoadDemo()
    {
        var demo = SelectedDemo ??= Demos[0];
        Editor.Load(demo.Build());
        ResetBiasReport();
        Status = $"Loaded {demo.Name}. Edit it, then press Run.";
    }

    [RelayCommand]
    void ClearCanvas()
    {
        Editor.Load(new Circuit());
        ResetBiasReport();
        Status = "Empty canvas. Drag parts in from the palette.";
    }

    [ObservableProperty] string _deckText = "";
    [ObservableProperty] string _log = "";
    [ObservableProperty] string _status = "Drag parts from the palette, wire their pins, right-click pins to mark IN and OUT, then press Run.";
    [ObservableProperty] int _bottomTab = DeckTab;

    /// <summary>What the plot draws as the input: the dry note as typed, or the last run's input.</summary>
    [ObservableProperty] double[]? _inputWave;

    /// <summary>The last run's output, or null before the first run.</summary>
    [ObservableProperty] double[]? _outputWave;

    [ObservableProperty] bool _sameScale;

    /// <summary>True when the circuit or the note changed since the output on the plot was simulated.</summary>
    [ObservableProperty] bool _isOutputStale;

    // The canvas's voltage tags go grey with the plot's out-of-date marker.
    partial void OnIsOutputStaleChanged(bool value) => Editor.IsBiasStale = value;

    /// <summary>The Bias check tab: one row per transistor from the last run.</summary>
    [ObservableProperty] IReadOnlyList<BiasRowViewModel> _biasReport = [];

    /// <summary>What the Bias check tab says above (or instead of) the rows.</summary>
    [ObservableProperty] string _biasNote = NoBiasYet;

    const string NoBiasYet = "Press Run to check each transistor's DC bias.";

    void ResetBiasReport()
    {
        BiasReport = [];
        BiasNote = NoBiasYet;
    }

    /// <summary>Checks the transistors against the run's DC voltages and shows the result on the canvas and in the Bias check tab.</summary>
    string ShowBias(Netlist netlist, SimResult result)
    {
        if (result.DcVoltages.Count == 0)
        {
            Editor.ClearBias();
            ResetBiasReport();
            BiasNote = "ngspice could not solve the DC operating point, so there is no bias to show. The log may say why.";
            return "";
        }

        var report = BiasCheck.Analyze(Editor.Circuit, netlist.NetOf, result.DcVoltages);
        Editor.ShowBiasResult(netlist.NetOf, result.DcVoltages, report);
        BiasReport = report.Select(r => new BiasRowViewModel(r)).ToList();

        var flagged = report.Where(r => r.IsFlagged).ToList();
        BiasNote = report.Count == 0 ? "No transistors to check. The DC voltages are on the canvas."
            : flagged.Count == 0 ? "Every transistor is biased on."
            : $"{flagged.Count} of {report.Count} transistor{(report.Count == 1 ? "" : "s")} need{(flagged.Count == 1 ? "s" : "")} attention. They are amber on the canvas.";
        return flagged.Count == 0 ? "" : " " + string.Join(" ", flagged.Select(f => f.Summary.Split(':')[0] + ".")) + " See the Bias check tab.";
    }

    public int SampleRate => DeckWriter.SampleRate;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    bool _isRunning;

    SimResult? _last;
    string? _lastDeck;

    void OnNoteChanged()
    {
        RunCommand.NotifyCanExecuteChanged();
        PlayInputCommand.NotifyCanExecuteChanged();
        // The plot follows the note as it's typed. Before the first run that is all there is to see.
        if (FreqDefs.Signal is { } signal) InputWave = SignalSynth.Render(signal);
        RecheckStale();
    }

    /// <summary>The output is stale when the deck Run would write now differs from the one that made it.</summary>
    void RecheckStale()
    {
        if (_lastDeck is null) { IsOutputStale = false; return; }
        IsOutputStale = CurrentDeckOrNull() != _lastDeck;
    }

    string? CurrentDeckOrNull()
    {
        if (FreqDefs.Signal is not { } signal) return null;
        try { return DeckWriter.Build("Canvas circuit", Editor.Circuit, signal); }
        catch (NetlistException) { return null; }
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    async Task RunAsync()
    {
        if (FreqDefs.Signal is not { } signal) return;
        IsRunning = true;
        Editor.ClearProblems();
        DeckText = "";   // so a deck from an earlier run is never shown next to this run's problems
        Status = $"Simulating {signal.NoteLengthSec:0.##} s of the circuit on the canvas...";
        try
        {
            var deck = DeckWriter.Build("Canvas circuit", Editor.Circuit, signal);
            var netlist = Netlister.Build(Editor.Circuit);   // the same nets the deck uses, for the bias overlay
            DeckText = deck;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _last = await simulator.RunAsync(deck, "out");
            _lastDeck = deck;
            Log = _last.Log;
            InputWave = _last.Input;
            OutputWave = _last.Output;
            var biasWarning = ShowBias(netlist, _last);
            BottomTab = biasWarning.Length > 0 ? BiasTab : DeckTab;
            RecheckStale();   // the circuit may have been edited while it ran
            Editor.IsBiasStale = IsOutputStale;
            Status = $"Done: {_last.Time.Length:N0} samples in {sw.Elapsed.TotalSeconds:F1} s. Press Play Output." + biasWarning;
            PlayOutputCommand.NotifyCanExecuteChanged();
            SaveWavCommand.NotifyCanExecuteChanged();
        }
        catch (Exception ex)
        {
            if (ex is NetlistException problems) Editor.ShowProblems(problems.Problems);
            Log = ex switch
            {
                Spice.SimulationException se => se.Log,
                NetlistException ne => ne.Message,
                _ => ex.ToString(),
            };
            BottomTab = LogTab;
            Status = ex is NetlistException
                ? "The circuit has problems. The log says what is wrong, and the parts involved are red."
                : "Simulation failed: " + ex.Message;
        }
        finally { IsRunning = false; }
    }
    bool CanRun() => !IsRunning && Editor.Parts.Count > 0 && FreqDefs.IsValid;

    /// <summary>Plays the note as typed, computed in C#, so it works before any run.</summary>
    [RelayCommand(CanExecute = nameof(CanPlayInput))]
    void PlayInput()
    {
        if (FreqDefs.Signal is { } signal) audio.Play(SignalSynth.Render(signal), DeckWriter.SampleRate);
    }
    bool CanPlayInput() => FreqDefs.IsValid;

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
}
