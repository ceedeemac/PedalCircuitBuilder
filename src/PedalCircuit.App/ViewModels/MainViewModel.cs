using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using PedalCircuit.Audio;
using PedalCircuit.Core;

namespace PedalCircuit.App.ViewModels;

public record DemoChoice(string Name, Func<Circuit> Build)
{
    public override string ToString() => Name;
}

public partial class MainViewModel : ObservableObject
{
    readonly ISimulator simulator;
    readonly IAudioOutput audio;

    public const int DeckTab = 0, LogTab = 1, BiasTab = 2;

    /// <summary>How long after the last edit an undo step is recorded, so a burst of typing is one step.</summary>
    static readonly TimeSpan SnapshotDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>How long after the last edit auto-run starts.</summary>
    static readonly TimeSpan AutoRunDelay = TimeSpan.FromMilliseconds(500);

    readonly DispatcherTimer _snapshotTimer = new() { Interval = SnapshotDelay };
    readonly DispatcherTimer _autoRunTimer = new() { Interval = AutoRunDelay };

    public MainViewModel(ISimulator simulator, IAudioOutput audio)
    {
        this.simulator = simulator;
        this.audio = audio;
        _snapshotTimer.Tick += (_, _) => RecordSnapshot();
        _autoRunTimer.Tick += (_, _) => { _autoRunTimer.Stop(); TryAutoRun(); };

        // Run and Save need something on the canvas, so they follow the parts.
        Editor.Parts.CollectionChanged += (_, _) =>
        {
            RunCommand.NotifyCanExecuteChanged();
            ArrangeCommand.NotifyCanExecuteChanged();
            SaveFileCommand.NotifyCanExecuteChanged();
            SaveAsCommand.NotifyCanExecuteChanged();
        };
        Editor.Changed += (_, _) => { RecheckStale(); ScheduleAutoRun(); };
        Editor.SelectionChanged += (_, _) => SaveAsBlockCommand.NotifyCanExecuteChanged();
        LoadBlocks();
        Editor.Edited += (_, _) => OnDesignEdited();
        FreqDefs.Changed += (_, _) => { OnNoteChanged(); OnDesignEdited(); ScheduleAutoRun(); };
        OnNoteChanged();
        StartFresh(null);
    }

    public EditorViewModel Editor { get; } = new();

    public FreqDefEditorViewModel FreqDefs { get; } = new();

    public IReadOnlyList<PartKind> Palette => PartCatalog.All;

    // ===================== Reusable blocks =====================

    /// <summary>The saved blocks, shown under the parts in the palette. Each places a copy of its block.</summary>
    public ObservableCollection<PartKind> Blocks { get; } = [];

    readonly Dictionary<PartKind, BlockEntry> _blockEntries = [];

    public bool HasNoBlocks => Blocks.Count == 0;

    public string BlocksFolder => BlockLibrary.DefaultFolder;

    /// <summary>Reads the blocks folder again. A file that can't be read is named in the status bar.</summary>
    void LoadBlocks()
    {
        var problems = new List<string>();
        Blocks.Clear();
        _blockEntries.Clear();
        foreach (var entry in BlockLibrary.LoadFolder(BlocksFolder, problems))
        {
            var kind = new PartKind(entry.Block.BlockName, "B", name => entry.Block.CopyAs(name));
            _blockEntries[kind] = entry;
            Blocks.Add(kind);
        }
        OnPropertyChanged(nameof(HasNoBlocks));
        if (problems.Count > 0) Status = "Some blocks couldn't be read: " + string.Join(" ", problems);
    }

    /// <summary>
    /// Opens the Import SPICE models window: diode, transistor, JFET and op-amp models from a
    /// vendor's model file become part numbers of the user's own, in <see cref="ModelLibrary.UserFolder"/>.
    /// </summary>
    [RelayCommand]
    void ImportModels()
    {
        var dialogModel = new ImportModelsViewModel(simulator);
        var dialog = new ImportModelsWindow { DataContext = dialogModel, Owner = Application.Current.MainWindow };
        dialog.ShowDialog();
        if (dialogModel.Outcome.Length == 0) return;
        // The part number lists read the library when a part is selected, so new parts show up there.
        Status = dialogModel.Outcome;
    }

    [RelayCommand]
    void OpenPartsFolder()
    {
        var folder = ModelLibrary.UserFolder ?? ModelLibrary.DefaultUserFolder;
        Directory.CreateDirectory(folder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
    }

    /// <summary>
    /// Saves the selected parts as a block for the palette, asking for its name and pin names,
    /// and swaps them for the block on the canvas unless the user unticks that (Ctrl+B).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSaveAsBlock))]
    void SaveAsBlock()
    {
        var plan = BlockMaker.Plan(Editor.Circuit, Editor.SelectedComponents());
        var dialogModel = new SaveBlockViewModel(plan, Blocks.Select(b => b.Name));
        var dialog = new SaveBlockWindow { DataContext = dialogModel, Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() != true) return;

        dialogModel.Apply();
        var block = BlockMaker.Build(dialogModel.BlockName, dialogModel.Description, Editor.Circuit, plan);
        // A block saved again under the same name replaces the old file, whatever it was called.
        var path = _blockEntries.Values.FirstOrDefault(e => string.Equals(e.Block.BlockName, block.BlockName, StringComparison.CurrentCultureIgnoreCase))?.Path
                   ?? BlockLibrary.PathFor(BlocksFolder, block.BlockName);
        try { BlockLibrary.Save(path, block); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(ex.Message, "Couldn't save the block", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        LoadBlocks();
        if (dialogModel.ReplaceSelection) Editor.ReplaceWithBlock(plan, block);
        Status = $"Saved the {block.BlockName} block to {path}. It's in the palette under Blocks." +
                 (dialogModel.ReplaceSelection ? " Select it to turn its knobs, or Unpack it to edit the parts inside." : "");
    }
    bool CanSaveAsBlock() => Editor.Parts.Any(p => p.IsSelected);

    /// <summary>Moves a saved block's file to the Recycle Bin, after asking. Blocks already on the canvas stay.</summary>
    [RelayCommand]
    void DeleteBlock(PartKind? kind)
    {
        if (kind is null || !_blockEntries.TryGetValue(kind, out var entry)) return;
        if (MessageBox.Show($"Remove the {kind.Name} block from the palette?\n\nIts file goes to the Recycle Bin. Copies already in your designs stay as they are.",
                "Remove block", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(entry.Path,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            MessageBox.Show(ex.Message, "Couldn't remove the block", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        LoadBlocks();
        Status = $"Removed the {kind.Name} block from the palette.";
    }

    /// <summary>Opens the blocks folder in Explorer, to copy blocks to or from another computer.</summary>
    [RelayCommand]
    void OpenBlocksFolder()
    {
        Directory.CreateDirectory(BlocksFolder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(BlocksFolder) { UseShellExecute = true });
    }

    /// <summary>Reads the blocks folder again, after copying block files into it.</summary>
    [RelayCommand]
    void ReloadBlocks()
    {
        LoadBlocks();
        Status = $"{Blocks.Count} block{(Blocks.Count == 1 ? "" : "s")} in {BlocksFolder}.";
    }

    public IReadOnlyList<DemoChoice> Demos { get; } =
    [
        new("Transistor boost (9 V)", DemoCircuits.TransistorBoost),
        new("Op-amp distortion (9 V)", () => DemoCircuits.OpAmpDistortion()),
        new("Chorus (9 V)", () => DemoCircuits.Chorus()),
        new("RC low-pass", DemoCircuits.RcLowPass),
    ];

    [ObservableProperty] DemoChoice? _selectedDemo;

    /// <summary>Puts the selected demo (the first one if none is picked) on the canvas, as a new untitled design.</summary>
    [RelayCommand]
    public void LoadDemo()
    {
        if (!ConfirmDiscard()) return;
        var demo = SelectedDemo ??= Demos[0];
        Editor.Load(demo.Build());
        ResetBiasReport();
        StartFresh(null);
        Status = $"Loaded {demo.Name}. Edit it, then press Run.";
    }

    // ===================== Files =====================

    string? _filePath;
    string? _savedState;

    /// <summary>The file behind each design in the undo history, for when Undo or Redo goes back to that design.</summary>
    readonly Dictionary<int, (string? Path, string? SavedState)> _files = [];

    /// <summary>True when the design differs from the file it came from (or from the empty canvas or demo it started as).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    bool _isDirty;

    public string DesignName => _filePath is null ? "Untitled" : Path.GetFileNameWithoutExtension(_filePath);

    public string WindowTitle => $"{DesignName}{(IsDirty ? " *" : "")} - The Pedal Circuit Builder";

    /// <summary>After opening, saving, New or a demo: this is the design as it stands, with a fresh undo history.</summary>
    void StartFresh(string? path)
    {
        _snapshotTimer.Stop();
        _filePath = path;
        var state = CaptureState();
        _savedState = state;
        _files.Clear();
        if (state is not null) _history.Reset(state);
        IsDirty = false;
        OnPropertyChanged(nameof(DesignName));
        OnPropertyChanged(nameof(WindowTitle));
        RefreshUndoCommands();
    }

    /// <summary>An empty canvas, keeping the note. Asks first if there are unsaved changes.</summary>
    [RelayCommand]
    void NewDesign()
    {
        if (!ConfirmDiscard()) return;
        Editor.Load(new Circuit());
        ResetBiasReport();
        StartFresh(null);
        Status = "New design. Drag parts in from the palette.";
    }

    [RelayCommand]
    void Open()
    {
        if (!ConfirmDiscard()) return;
        var dlg = new OpenFileDialog { Filter = FileFilter, DefaultExt = DesignFile.Extension };
        if (dlg.ShowDialog() != true) return;
        OpenFile(dlg.FileName);
    }

    /// <summary>Opens a design without asking about unsaved changes. Used by Open, and for a file named on the command line.</summary>
    public void OpenFile(string path)
    {
        Design design;
        try { design = DesignFile.Load(path); }
        catch (DesignFileException ex)
        {
            MessageBox.Show(ex.Message, "Couldn't open the design", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _restoring = true;
        try
        {
            Editor.Load(design.Circuit);
            FreqDefs.Load(design.Signal);
        }
        finally { _restoring = false; }
        ResetBiasReport();
        StartFresh(path);
        Status = $"Opened {Path.GetFileName(path)}. Press Run to simulate it.";
    }

    const string FileFilter = "Pedal design (*.pedal)|*.pedal|All files (*.*)|*.*";

    /// <summary>Saves to the design's file, or asks for a name if it has none. True if it was saved.</summary>
    public bool Save() => _filePath is null ? SaveAsCore() : SaveTo(_filePath);

    [RelayCommand(CanExecute = nameof(CanSave))]
    void SaveFile() => Save();

    [RelayCommand(CanExecute = nameof(CanSave))]
    void SaveAs() => SaveAsCore();

    /// <summary>An empty canvas has nothing to save, so Save, Save As and Ctrl+S are off.</summary>
    bool CanSave() => Editor.Parts.Count > 0;

    bool SaveAsCore()
    {
        var dlg = new SaveFileDialog
        {
            Filter = FileFilter,
            DefaultExt = DesignFile.Extension,
            FileName = (_filePath is null ? "My pedal" : Path.GetFileNameWithoutExtension(_filePath)) + DesignFile.Extension,
        };
        return dlg.ShowDialog() == true && SaveTo(dlg.FileName);
    }

    bool SaveTo(string path)
    {
        if (FreqDefs.Signal is not { } signal)
        {
            MessageBox.Show("Fix the Input Signals first, so the note can be saved with the design.\n\n" + FreqDefs.Problem,
                "Can't save yet", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        try { DesignFile.Save(path, Editor.Circuit, signal); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(ex.Message, "Couldn't save the design", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        _filePath = path;
        _savedState = CaptureState();
        UpdateDirty();
        OnPropertyChanged(nameof(DesignName));
        OnPropertyChanged(nameof(WindowTitle));
        Status = "Saved " + path;
        return true;
    }

    /// <summary>
    /// Before something replaces the design: true to go ahead. With unsaved changes it asks
    /// Save, Don't save or Cancel.
    /// </summary>
    public bool ConfirmDiscard()
    {
        FlushSnapshot();
        UpdateDirty();
        // An empty canvas can't be saved, so there is nothing to ask about.
        if (!IsDirty || Editor.Parts.Count == 0) return true;
        var answer = MessageBox.Show($"Save changes to {DesignName}?", "The Pedal Circuit Builder",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer switch
        {
            MessageBoxResult.Yes => Save(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    // ===================== Undo and redo =====================

    readonly UndoHistory _history = new();
    bool _restoring;
    Signal? _lastGoodSignal;

    /// <summary>
    /// The design as text, the same as a saved file. While a partial has a typo the note last
    /// valid is used, so the snapshot always opens.
    /// </summary>
    string? CaptureState()
    {
        var signal = FreqDefs.Signal ?? _lastGoodSignal;
        return signal is null ? null : DesignFile.ToJson(Editor.Circuit, signal);
    }

    void OnDesignEdited()
    {
        if (_restoring) return;
        UpdateDirty();
        if (Editor.IsDragging) return;   // the drag's end raises Edited again
        _snapshotTimer.Stop();
        _snapshotTimer.Start();
        RefreshUndoCommands();   // Undo is ready at once: it records the waiting step first
    }

    void UpdateDirty()
    {
        if (FreqDefs.Signal is { } s) _lastGoodSignal = s;
        IsDirty = CaptureState() != _savedState || FreqDefs.Signal is null;
    }

    void RecordSnapshot()
    {
        _snapshotTimer.Stop();
        if (CaptureState() is { } state) _history.Record(state);
        RefreshUndoCommands();
    }

    /// <summary>Records a waiting step now, so Undo takes back the edit just made.</summary>
    void FlushSnapshot()
    {
        if (_snapshotTimer.IsEnabled) RecordSnapshot();
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    void Undo()
    {
        FlushSnapshot();
        int document = _history.Document;
        if (_history.Undo() is { } state) Restore(state, document);
    }
    bool CanUndo() => _history.CanUndo || _snapshotTimer.IsEnabled;

    [RelayCommand(CanExecute = nameof(CanRedo))]
    void Redo()
    {
        FlushSnapshot();
        int document = _history.Document;
        if (_history.Redo() is { } state) Restore(state, document);
    }
    bool CanRedo() => _history.CanRedo && !_snapshotTimer.IsEnabled;

    void RefreshUndoCommands()
    {
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Raised when the whole drawing has moved, so the window can bring it into view.
    /// </summary>
    public event EventHandler? DrawingReplaced;

    /// <summary>
    /// Redraws the circuit tidily: parts placed from input to output, wires rerouted. The circuit
    /// itself doesn't change, so the last run still counts. One Undo puts the old drawing back.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanArrange))]
    void Arrange()
    {
        FlushSnapshot();
        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        try { ShowRedrawn(AutoLayout.Arrange(Editor.Circuit)); }
        finally { System.Windows.Input.Mouse.OverrideCursor = null; }
        RecordSnapshot();
        DrawingReplaced?.Invoke(this, EventArgs.Empty);
        Status = "Arranged the drawing. The circuit is the same. Undo puts the old drawing back.";
    }
    bool CanArrange() => Editor.Parts.Count > 0;

    void ShowRedrawn(Circuit circuit)
    {
        _restoring = true;
        try { Editor.Load(circuit); }
        finally { _restoring = false; }
        UpdateDirty();
        RestoreBias();
    }

    // ===================== Circuits from an AI =====================

    /// <summary>
    /// Puts a circuit the user's AI built on the canvas, as a new untitled design. It isn't tied to the
    /// file that was open, so Save can't write over that file. One Undo brings back the old design and its file.
    /// </summary>
    /// <param name="circuit">The circuit, already laid out.</param>
    /// <returns>What to tell the AI.</returns>
    public AppReply ShowFromAi(Circuit circuit)
    {
        if (Editor.IsDragging) return new(false, "The user is dragging something on the canvas. Ask them to let go, then show the circuit again.");
        FlushSnapshot();
        int document = _history.Document;
        _restoring = true;
        try { Editor.Load(circuit); }
        finally { _restoring = false; }
        if (CaptureState() is { } state && _history.Record(state, newDocument: true))
        {
            _files[document] = (_filePath, _savedState);
            SetFile(null, null);
        }
        RefreshUndoCommands();
        RecheckStale();   // before the voltages: they only go back on if this is the circuit the last run simulated
        RestoreBias();
        ScheduleAutoRun();
        DrawingReplaced?.Invoke(this, EventArgs.Empty);
        Status = "Your AI put this circuit on the canvas. Press Run to simulate it. Undo brings back what was here before.";
        return new(true, "The circuit is on the canvas as a new, unsaved design. The user can press Run and then Play Output to hear it. Undo brings back what was there before.");
    }

    /// <summary>Changes which file the design on the canvas belongs to.</summary>
    void SetFile(string? path, string? savedState)
    {
        _filePath = path;
        _savedState = savedState;
        UpdateDirty();
        OnPropertyChanged(nameof(DesignName));
        OnPropertyChanged(nameof(WindowTitle));
    }

    /// <summary>Puts a snapshot back on screen, keeping the selection and the view.</summary>
    /// <param name="state">The snapshot to show.</param>
    /// <param name="fromDocument">The design that was on screen until now.</param>
    void Restore(string state, int fromDocument)
    {
        if (_history.Document != fromDocument)
        {
            _files[fromDocument] = (_filePath, _savedState);
            var (path, saved) = _files.GetValueOrDefault(_history.Document);
            SetFile(path, saved);
        }
        var design = DesignFile.FromJson(state);
        var selected = Editor.SelectedIndices();
        _restoring = true;
        try
        {
            Editor.Load(design.Circuit);
            Editor.Select(selected);
            if (FreqDefs.Signal is not { } now || NoteKey(now) != NoteKey(design.Signal))
                FreqDefs.Load(design.Signal);
        }
        finally { _restoring = false; }
        UpdateDirty();
        RefreshUndoCommands();
        RecheckStale();
        ScheduleAutoRun();   // with Auto-run on, hear the undone change too
        RestoreBias();
    }

    /// <summary>After the canvas was rebuilt: if it is what the last run simulated, puts the voltages back on it.</summary>
    void RestoreBias()
    {
        if (_last is not null && !IsOutputStale && _last.DcVoltages.Count > 0)
        {
            var netlist = Netlister.Build(Editor.Circuit);
            Editor.ShowBiasResult(netlist, _last.DcVoltages,
                BiasCheck.Analyze(netlist.Flat, netlist.NetOf, _last.DcVoltages));
        }
    }

    static string NoteKey(Signal s) =>
        s.NoteLengthSec + "|" + string.Join(";", s.Partials.Select(p => $"{p.FrequencyHz},{p.Amplitude},{p.DecayPerSec},{p.PhaseDeg},{p.DelaySec}"));

    // ===================== Results =====================

    [ObservableProperty] string _deckText = "";
    [ObservableProperty] string _log = "";
    [ObservableProperty] string _status = "Drag parts from the palette, wire their pins, right-click pins to mark IN and OUT, then press Run.";
    [ObservableProperty] int _bottomTab = DeckTab;

    /// <summary>False while the box with the deck, log and bias check is minimized to its button.</summary>
    [ObservableProperty] bool _isResultsBoxOpen = true;

    /// <summary>True when the last run failed or has a bias warning. Turns the minimized box's button red.</summary>
    [ObservableProperty] bool _resultsNeedAttention;

    [RelayCommand]
    void ToggleResultsBox() => IsResultsBoxOpen = !IsResultsBoxOpen;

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

        // The flat circuit, so transistors inside blocks are checked too.
        var report = BiasCheck.Analyze(netlist.Flat, netlist.NetOf, result.DcVoltages);
        Editor.ShowBiasResult(netlist, result.DcVoltages, report);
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
        ResultsNeedAttention = false;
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
            ResultsNeedAttention = biasWarning.Length > 0;
            RecheckStale();   // the circuit may have been edited while it ran
            Editor.IsBiasStale = IsOutputStale;
            Status = $"Done: {_last.Time.Length:N0} samples in {sw.Elapsed.TotalSeconds:F1} s." +
                     (PlayAfterRun ? " Playing the output." + LevelNote("The output", _last.Output) : " Press Play Output.") + biasWarning;
            PlayOutputCommand.NotifyCanExecuteChanged();
            SaveWavCommand.NotifyCanExecuteChanged();
            KeepAsACommand.NotifyCanExecuteChanged();
            if (PlayAfterRun) audio.Play(_last.Output, DeckWriter.SampleRate, MatchLoudness);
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
            ResultsNeedAttention = true;
            Status = ex is NetlistException
                ? "The circuit has problems. The log says what is wrong, and the parts involved are red."
                : "Simulation failed: " + ex.Message;
        }
        finally { IsRunning = false; }

        // Edits made during the run: auto-run once more for them.
        if (_runAgain) { _runAgain = false; TryAutoRun(); }
    }
    bool CanRun() => !IsRunning && Editor.Parts.Count > 0 && FreqDefs.IsValid;

    // ===================== Auto-run =====================

    /// <summary>Run by itself shortly after each change to the circuit or the note.</summary>
    [ObservableProperty] bool _autoRun;

    partial void OnAutoRunChanged(bool value)
    {
        if (value) TryAutoRun();
        else { _autoRunTimer.Stop(); _runAgain = false; }
    }

    /// <summary>Play the output as soon as each run finishes.</summary>
    [ObservableProperty] bool _playAfterRun;

    bool _runAgain;

    void ScheduleAutoRun()
    {
        if (!AutoRun || _restoring) return;
        _autoRunTimer.Stop();
        _autoRunTimer.Start();
    }

    /// <summary>
    /// Runs if the circuit can be simulated and differs from the last run. While a run is going,
    /// one more run follows it. A circuit with problems waits quietly: Run shows what is wrong.
    /// </summary>
    void TryAutoRun()
    {
        if (!AutoRun) return;
        if (Editor.IsDragging) { ScheduleAutoRun(); return; }
        if (IsRunning) { _runAgain = true; return; }
        var deck = CurrentDeckOrNull();
        if (deck is null)
        {
            if (Editor.Parts.Count > 0)
                Status = "Auto-run is waiting until the circuit can be simulated. Press Run to see what's wrong.";
            return;
        }
        if (deck == _lastDeck) return;
        _ = RunCommand.ExecuteAsync(null);
    }

    // ===================== Listening =====================

    /// <summary>
    /// On, every sound plays and saves at the same peak level. Off, they share one fixed scale, so a
    /// volume knob can be heard. See <see cref="PlaybackLevel"/>.
    /// </summary>
    [ObservableProperty] bool _matchLoudness = true;

    /// <summary>
    /// With Auto-run and Play after run both on, plays the last output again so the change is heard at
    /// once. No run is needed: this setting doesn't change the circuit's output. A stale output isn't
    /// replayed, and a run in progress plays its own output at the new setting when it finishes.
    /// </summary>
    partial void OnMatchLoudnessChanged(bool value)
    {
        var replay = AutoRun && PlayAfterRun && !IsRunning && !IsOutputStale ? _last : null;
        if (replay is not null) audio.Play(replay.Output, DeckWriter.SampleRate, value);

        Status = (value, replay) switch
        {
            (true, null) => "Match loudness is on: every sound plays at the same peak level.",
            (true, _) => "Match loudness is on: every sound plays at the same peak level. Playing the output.",
            (false, null) => "Match loudness is off: you'll hear real volume differences the next time you press play.",
            (false, _) => "Match loudness is off: you'll hear real volume differences. Playing the output." +
                          LevelNote("The output", replay.Output),
        };
    }

    void Play(string name, double[] samples)
    {
        audio.Play(samples, DeckWriter.SampleRate, MatchLoudness);
        if (!MatchLoudness) Status = $"Playing.{LevelNote(name, samples)}";
    }

    /// <summary>The sound's level, to follow another sentence. Empty when loudness is matched.</summary>
    string LevelNote(string name, double[] samples) =>
        MatchLoudness ? "" : " " + PlaybackLevel.Describe(name, samples);

    /// <summary>Plays the note as typed, computed in C#, so it works before any run.</summary>
    [RelayCommand(CanExecute = nameof(CanPlayInput))]
    void PlayInput()
    {
        if (FreqDefs.Signal is { } signal) Play("The input", SignalSynth.Render(signal));
    }
    bool CanPlayInput() => FreqDefs.IsValid;

    [RelayCommand(CanExecute = nameof(HasResult))]
    void PlayOutput() => Play("The output", _last!.Output);

    [RelayCommand]
    void Stop() => audio.Stop();

    [RelayCommand(CanExecute = nameof(HasResult))]
    void SaveWav()
    {
        var dlg = new SaveFileDialog { Filter = "WAV file (*.wav)|*.wav", FileName = "output.wav" };
        if (dlg.ShowDialog() == true)
        {
            AudioPlayer.SaveWav(dlg.FileName, _last!.Output, DeckWriter.SampleRate, MatchLoudness);
            Status = $"Saved {dlg.FileName}.{LevelNote("The output", _last.Output)}";
        }
    }
    bool HasResult() => _last is not null;

    // ===================== A/B compare =====================

    SimResult? _a;

    /// <summary>The output kept as A, drawn in green on both plots. Null when there is no A.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasA))]
    [NotifyCanExecuteChangedFor(nameof(PlayACommand), nameof(ClearACommand))]
    double[]? _referenceWave;

    public bool HasA => ReferenceWave is not null;

    [RelayCommand(CanExecute = nameof(HasResult))]
    void KeepAsA()
    {
        _a = _last;
        ReferenceWave = _a!.Output;
        Status = "Kept this output as A (green). Change the circuit and run again: Play A and Play Output switch between them.";
    }

    [RelayCommand(CanExecute = nameof(HasA))]
    void PlayA() => Play("A", _a!.Output);

    [RelayCommand(CanExecute = nameof(HasA))]
    void ClearA()
    {
        _a = null;
        ReferenceWave = null;
    }
}
