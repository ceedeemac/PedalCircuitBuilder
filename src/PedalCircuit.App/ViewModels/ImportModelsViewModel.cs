using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using PedalCircuit.Core;

namespace PedalCircuit.App.ViewModels;

/// <summary>One model found in the file: whether to import it, its part number, and an op-amp's pins.</summary>
public partial class ImportRowViewModel : ObservableObject
{
    readonly ImportModelsViewModel _owner;

    public ImportRowViewModel(ImportModelsViewModel owner, FoundModel model)
    {
        _owner = owner;
        Model = model;
        _partNumber = model.Name;
        _isChecked = model.CanImport;
        if (model.IsSubcircuit && model.CanImport)
        {
            var guess = SpiceModelParser.GuessOpAmpPins(model.SubcircuitPins);
            _inPlus = guess[0]; _inMinus = guess[1]; _vPlus = guess[2]; _vMinus = guess[3]; _output = guess[4];
        }
        Recheck();
    }

    public FoundModel Model { get; }

    public string Name => Model.Name;
    public string What => Model.Description;
    public bool CanImport => Model.CanImport;
    public bool IsOpAmp => Model.Kind == ModelKind.OpAmp;
    public IReadOnlyList<string> Pins => Model.SubcircuitPins;

    [ObservableProperty] bool _isChecked;
    partial void OnIsCheckedChanged(bool value) => _owner.Recheck();

    [ObservableProperty] string _partNumber;
    partial void OnPartNumberChanged(string value) => _owner.Recheck();

    [ObservableProperty] string _description = "";

    // Op-amp pins: indexes into Pins.
    [ObservableProperty] int _inPlus;
    [ObservableProperty] int _inMinus;
    [ObservableProperty] int _vPlus;
    [ObservableProperty] int _vMinus;
    [ObservableProperty] int _output;
    partial void OnInPlusChanged(int value) => _owner.Recheck();
    partial void OnInMinusChanged(int value) => _owner.Recheck();
    partial void OnVPlusChanged(int value) => _owner.Recheck();
    partial void OnVMinusChanged(int value) => _owner.Recheck();
    partial void OnOutputChanged(int value) => _owner.Recheck();

    public int[] PinMap => [InPlus, InMinus, VPlus, VMinus, Output];

    /// <summary>Why this row can't be imported as it stands, or empty.</summary>
    [ObservableProperty] string _problem = "";

    internal void Recheck()
    {
        Problem =
            Model.Problem ??
            ModelImporter.CheckPartNumber(PartNumber) ??
            (IsOpAmp && PinMap.Distinct().Count() != 5 ? "Each of in+, in-, V+, V- and out needs its own pin." : null) ??
            "";
    }
}

/// <summary>
/// The Import SPICE models window: the file's text (opened or pasted), every model found in it,
/// and for each one the part number to save it as. Importing tries each part in ngspice first.
/// </summary>
public partial class ImportModelsViewModel : ObservableObject
{
    readonly ISimulator _simulator;

    public ImportModelsViewModel(ISimulator simulator) => _simulator = simulator;

    public ObservableCollection<ImportRowViewModel> Rows { get; } = [];

    /// <summary>Where the text came from, for each part's source note: a file name, or "pasted text".</summary>
    [ObservableProperty] string _sourceName = "pasted text";

    [ObservableProperty] string _text = "";
    partial void OnTextChanged(string value) => Reparse();

    /// <summary>Notes about the file as a whole, such as an .include that wasn't followed.</summary>
    [ObservableProperty] string _notes = "";

    [ObservableProperty] ImportRowViewModel? _selected;

    /// <summary>What has to be fixed before importing. Empty when it can go ahead.</summary>
    [ObservableProperty] string _problem = "";

    [ObservableProperty] bool _isBusy;

    /// <summary>What the import did, for the main window's status line.</summary>
    public string Outcome { get; private set; } = "";

    public bool CanImport => Problem.Length == 0 && !IsBusy;
    partial void OnProblemChanged(string value) => OnPropertyChanged(nameof(CanImport));
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanImport));

    public string Folder => ModelLibrary.UserFolder ?? ModelLibrary.DefaultUserFolder;

    public void LoadFile(string path)
    {
        SourceName = Path.GetFileName(path);
        Text = File.ReadAllText(path);
    }

    void Reparse()
    {
        var result = SpiceModelParser.Parse(Text);
        Rows.Clear();
        foreach (var m in result.Models) Rows.Add(new ImportRowViewModel(this, m));
        Notes = string.Join(" ", result.Notes);
        Selected = Rows.FirstOrDefault(r => r.CanImport) ?? Rows.FirstOrDefault();
        Recheck();
    }

    internal void Recheck()
    {
        foreach (var r in Rows) r.Recheck();
        var chosen = Rows.Where(r => r.IsChecked).ToList();
        var dup = chosen.GroupBy(r => r.PartNumber.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        Problem =
            Text.Trim().Length == 0 ? "Open a model file, or paste its text below." :
            chosen.Count == 0 ? "Tick at least one model to import." :
            chosen.FirstOrDefault(r => r.Problem.Length > 0) is { } bad ? $"{bad.Name}: {bad.Problem}" :
            dup is not null ? $"Two models would both be saved as {dup.Key}. Give each its own part number." :
            "";
    }

    /// <summary>
    /// Tries each ticked model in a small test circuit in ngspice, saves the ones that run, and
    /// reloads the library. Returns true if any were saved. Failures are listed in <see cref="Problem"/>.
    /// </summary>
    public async Task<bool> ImportAsync()
    {
        IsBusy = true;
        var saved = new List<string>();
        var failed = new List<string>();
        try
        {
            foreach (var row in Rows.Where(r => r.IsChecked).ToList())
            {
                var def = ModelImporter.ToDefinition(row.Model, row.PartNumber, row.Description, SourceName,
                                                     row.IsOpAmp ? row.PinMap : null);
                var error = await TryInNgspice(def);
                if (error is not null) { failed.Add($"{def.PartNumber}: {error}"); continue; }
                try
                {
                    ModelImporter.Save(def, Folder);
                    saved.Add(def.PartNumber);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed.Add($"{def.PartNumber}: couldn't save it ({ex.Message})");
                }
            }
        }
        finally { IsBusy = false; }

        if (saved.Count > 0) ModelLibrary.Reload();
        Outcome = (saved.Count > 0 ? $"Imported {string.Join(", ", saved)} into {Folder}. Pick it from the part number list of a matching part. " : "") +
                  (failed.Count > 0 ? "Not imported: " + string.Join(" ", failed) : "");
        if (failed.Count > 0) Problem = "Not imported, because ngspice couldn't run it: " + string.Join(" ", failed);
        return saved.Count > 0;
    }

    async Task<string?> TryInNgspice(ModelDef def)
    {
        var deck = DeckWriter.Build($"Import check {def.PartNumber}", ModelImporter.TestDeck(def),
                                    new Signal([new FreqDef(440, 0.1, 0)], 0.01));
        try
        {
            var r = await _simulator.RunAsync(deck, "out");
            return r.Output.Length > 0 && r.Output.All(double.IsFinite) ? null : "the test run gave no usable output.";
        }
        catch (PedalCircuit.Spice.SimulationException ex)
        {
            // The first error ngspice printed says more than "run failed".
            var line = ex.Log.Split('\n').FirstOrDefault(l => l.Contains("rror", StringComparison.Ordinal))?.Trim();
            return line is { Length: > 0 } ? $"{ex.Message} {line}" : ex.Message;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
