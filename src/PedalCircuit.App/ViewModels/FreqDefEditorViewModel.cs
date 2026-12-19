using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PedalCircuit.Core;

namespace PedalCircuit.App.ViewModels;

/// <summary>
/// One number box in the freqDef editor. Keeps the text as typed, so a half-typed or wrong
/// value stays on screen to be fixed, and says in plain words what is wrong with it.
/// </summary>
public partial class NumberField : ObservableObject
{
    readonly Func<double, string?> _check;
    readonly Action _changed;
    string _text;

    public NumberField(double value, Func<double, string?> check, Action changed)
    {
        _check = check;
        _changed = changed;
        _text = Format(value);
        Value = value;
        Recheck();
    }

    public static string Format(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

    /// <summary>The last value that parsed. Only meaningful when <see cref="HasError"/> is false.</summary>
    public double Value { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    string _error = "";

    public bool HasError => Error.Length > 0;

    public string Text
    {
        get => _text;
        set
        {
            if (!SetProperty(ref _text, value)) return;
            Recheck();
            _changed();
        }
    }

    /// <summary>Parses and checks the text again, for when a rule depends on another box (delay vs note length).</summary>
    public void Recheck()
    {
        if (!SpiceValue.TryParse(_text, out var v))
        {
            Error = $"'{_text}' isn't a number.";
            return;
        }
        Value = v;
        Error = _check(v) ?? "";
    }
}

/// <summary>One partial: a row of the freqDef grid.</summary>
public partial class FreqDefRowViewModel : ObservableObject
{
    public FreqDefRowViewModel(FreqDefEditorViewModel editor, FreqDef def)
    {
        Editor = editor;
        Action changed = editor.OnRowChanged;
        Frequency = new NumberField(def.FrequencyHz, SignalRules.CheckFrequency, changed);
        Amplitude = new NumberField(def.Amplitude, SignalRules.CheckAmplitude, changed);
        Decay = new NumberField(def.DecayPerSec, SignalRules.CheckDecay, changed);
        Phase = new NumberField(def.PhaseDeg, SignalRules.CheckPhase, changed);
        Delay = new NumberField(def.DelaySec, d => SignalRules.CheckDelay(d, editor.NoteLengthForChecks), changed);
    }

    public FreqDefEditorViewModel Editor { get; }

    /// <summary>1-based position, shown at the start of the row.</summary>
    [ObservableProperty] int _number;
    public NumberField Frequency { get; }
    public NumberField Amplitude { get; }
    public NumberField Decay { get; }
    public NumberField Phase { get; }
    public NumberField Delay { get; }

    public IEnumerable<NumberField> Fields => [Frequency, Amplitude, Decay, Phase, Delay];

    public FreqDef ToFreqDef() => new(Frequency.Value, Amplitude.Value, Decay.Value, Phase.Value, Delay.Value);
}

/// <summary>
/// The freqDef editor: 1 to 10 partials and the note length. <see cref="Signal"/> is the note
/// to simulate, or null while any box is wrong.
/// </summary>
public partial class FreqDefEditorViewModel : ObservableObject
{
    bool _loading;

    public FreqDefEditorViewModel()
    {
        NoteLength = new NumberField(2.0, SignalRules.CheckNoteLength, OnNoteLengthChanged);
        Load(Presets[0].Signal);
        _selectedPreset = Presets[0];
    }

    /// <summary>Raised after any change to the note, valid or not.</summary>
    public event EventHandler? Changed;

    public ObservableCollection<FreqDefRowViewModel> Rows { get; } = [];
    public NumberField NoteLength { get; }

    public IReadOnlyList<SignalPresets.Preset> Presets => SignalPresets.All;

    /// <summary>Picking a preset replaces every row and the note length.</summary>
    [ObservableProperty] SignalPresets.Preset? _selectedPreset;

    partial void OnSelectedPresetChanged(SignalPresets.Preset? value)
    {
        if (value is not null && !_loading) Load(value.Signal);
    }

    /// <summary>The note as typed, or null if any box has a problem.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    Core.Signal? _signal;

    public bool IsValid => Signal is not null;

    /// <summary>The first problem, in plain words, for the line under the grid.</summary>
    [ObservableProperty] string _problem = "";

    public string CountText => $"{Rows.Count} of {Core.Signal.MaxPartials} partials";

    internal double NoteLengthForChecks => NoteLength.HasError ? double.PositiveInfinity : NoteLength.Value;

    public void Load(Core.Signal signal)
    {
        _loading = true;
        try
        {
            Rows.Clear();
            NoteLength.Text = NumberField.Format(signal.NoteLengthSec);
            foreach (var p in signal.Partials) Rows.Add(new FreqDefRowViewModel(this, p));
        }
        finally { _loading = false; }
        Update();
    }

    [RelayCommand(CanExecute = nameof(CanAddRow))]
    void AddRow()
    {
        // A new partial one octave above the last, half as loud: a sensible place to start editing.
        var last = Rows.LastOrDefault()?.ToFreqDef() ?? new FreqDef(110, 0.1, 2);
        double hz = last.FrequencyHz * 2 < SignalRules.MaxFrequencyHz ? last.FrequencyHz * 2 : 440;
        Rows.Add(new FreqDefRowViewModel(this, new FreqDef(hz, Math.Max(0.005, last.Amplitude / 2), last.DecayPerSec)));
        MarkCustom();
        Update();
    }
    bool CanAddRow() => Rows.Count < Core.Signal.MaxPartials;

    [RelayCommand(CanExecute = nameof(CanRemoveRow))]
    void RemoveRow(FreqDefRowViewModel? row)
    {
        if (row is null || Rows.Count <= 1) return;
        Rows.Remove(row);
        MarkCustom();
        Update();
    }
    bool CanRemoveRow(FreqDefRowViewModel? row) => Rows.Count > 1;

    internal void OnRowChanged()
    {
        if (_loading) return;
        MarkCustom();
        Update();
    }

    void OnNoteLengthChanged()
    {
        foreach (var r in Rows) r.Delay.Recheck();   // a delay must stay shorter than the note
        OnRowChanged();
    }

    /// <summary>Once the rows are edited they no longer are the preset, so the list shows none.</summary>
    void MarkCustom()
    {
        if (_loading) return;
        _loading = true;
        SelectedPreset = null;
        _loading = false;
    }

    void Update()
    {
        var bad = Rows.SelectMany((r, i) => r.Fields.Where(f => f.HasError).Select(f => $"Partial {i + 1}: {f.Error}"));
        var problem = NoteLength.HasError ? NoteLength.Error : bad.FirstOrDefault();
        Problem = problem ?? "";
        Signal = problem is null ? new Core.Signal(Rows.Select(r => r.ToFreqDef()).ToList(), NoteLength.Value) : null;

        for (int i = 0; i < Rows.Count; i++) Rows[i].Number = i + 1;
        OnPropertyChanged(nameof(CountText));
        AddRowCommand.NotifyCanExecuteChanged();
        RemoveRowCommand.NotifyCanExecuteChanged();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
