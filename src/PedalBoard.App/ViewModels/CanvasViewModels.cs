using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PedalBoard.Core;

namespace PedalBoard.App.ViewModels;

// The canvas edits a real PedalBoard.Core Circuit: each part view model wraps a Component,
// each wire view model wraps a Wire. Every change goes through EditorViewModel, so undo
// (build plan step 8) has one place to hook in.

/// <summary>One pin of a part on the canvas, drawn as a Nodify connector.</summary>
public partial class ConnectorViewModel : ObservableObject
{
    const double TagDistance = 18;

    public ConnectorViewModel(PartViewModel part, Pin pin)
    {
        Part = part;
        Pin = pin;
    }

    public PartViewModel Part { get; }
    public Pin Pin { get; }

    public string Title => $"{Pin.Owner.RefDes} pin {Pin.Name}";

    /// <summary>The pin's tooltip: its name, plus its net's DC voltage after a run.</summary>
    public string ToolTip => BiasInfo is null ? Title : $"{Title}\n{BiasInfo}{(IsBiasStale ? " (out of date: press Run)" : "")}";

    GridPoint Offset => Part.Model.PinOffset(Pin);

    /// <summary>Centre of the pin inside the part's 120 x 120 box.</summary>
    public double X => PartViewModel.Half + Offset.X * PartSymbols.Unit;
    public double Y => PartViewModel.Half + Offset.Y * PartSymbols.Unit;

    /// <summary>Where wires attach, in canvas coordinates.</summary>
    public Point Anchor => new(Part.Location.X + X, Part.Location.Y + Y);

    /// <summary>Which side of the part the pin faces, so wires leave it in that direction. Matches Nodify's ConnectorPosition.</summary>
    public string Side => Math.Abs(Offset.X) > Math.Abs(Offset.Y)
        ? (Offset.X < 0 ? "Left" : "Right")
        : (Offset.Y < 0 ? "Top" : "Bottom");

    Vector SideVector => Side switch
    {
        "Left" => new(-1, 0),
        "Right" => new(1, 0),
        "Top" => new(0, -1),
        _ => new(0, 1),
    };

    [ObservableProperty] bool _isConnected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tag), nameof(HasTag), nameof(BiasLeft), nameof(BiasTop))]
    bool _isInput;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tag), nameof(HasTag), nameof(BiasLeft), nameof(BiasTop))]
    bool _isOutput;

    /// <summary>"IN" or "OUT" when the user has marked this pin.</summary>
    public string Tag => IsInput ? "IN" : IsOutput ? "OUT" : "";
    public bool HasTag => IsInput || IsOutput;

    /// <summary>Top left of the 32 x 16 tag box, relative to the pin centre, pushed out past the pin.</summary>
    public double TagLeft => SideVector.X * TagDistance - 16;
    public double TagTop => SideVector.Y * TagDistance - 8;

    // ----- Bias overlay -----

    /// <summary>The voltage tag, such as "4.31 V", when this pin is the one that shows its net's DC voltage.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBiasTag))]
    string? _biasText;

    /// <summary>"net n2: 4.31 V DC" for every pin after a run, shown in the tooltip.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    string? _biasInfo;

    /// <summary>True when the circuit changed since the voltages were simulated: the tag turns grey.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    bool _isBiasStale;

    public bool HasBiasTag => BiasText is not null && Part.Editor.ShowBias;

    const double BiasWidth = 46, BiasHeight = 14;

    /// <summary>
    /// Top left of the 46 x 14 voltage tag, relative to the pin centre. It sits beside the wire
    /// leaving the pin, or above the IN/OUT tag when the pin has one.
    /// </summary>
    public double BiasLeft => HasTag ? TagLeft + 16 - BiasWidth / 2 : Side switch
    {
        "Left" => -BiasWidth - 4,
        "Right" => 4,
        _ => 6,
    };

    public double BiasTop => HasTag ? TagTop - BiasHeight - 1 : Side switch
    {
        "Top" => -BiasHeight - 6,
        "Bottom" => 6,
        _ => -BiasHeight - 2,
    };

    internal void RefreshBiasVisibility() => OnPropertyChanged(nameof(HasBiasTag));

    [RelayCommand] void MarkInput() => Part.Editor.MarkInput(this);
    [RelayCommand] void MarkOutput() => Part.Editor.MarkOutput(this);
    [RelayCommand] void ClearMark() => Part.Editor.ClearMark(this);
    [RelayCommand] void Disconnect() => Part.Editor.DisconnectPin(this);

    /// <summary>Called when the part moves or turns.</summary>
    internal void RefreshGeometry()
    {
        OnPropertyChanged(nameof(X));
        OnPropertyChanged(nameof(Y));
        OnPropertyChanged(nameof(Anchor));
        OnPropertyChanged(nameof(Side));
        OnPropertyChanged(nameof(TagLeft));
        OnPropertyChanged(nameof(TagTop));
        OnPropertyChanged(nameof(BiasLeft));
        OnPropertyChanged(nameof(BiasTop));
    }

    internal void RefreshAnchor() => OnPropertyChanged(nameof(Anchor));

    internal void RefreshTitle()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ToolTip));
    }
}

/// <summary>A part on the canvas. Also what the property panel edits.</summary>
public partial class PartViewModel : ObservableObject
{
    /// <summary>Each part is a 120 x 120 box with the part's position at its centre.</summary>
    public const double Size = 120, Half = Size / 2;

    static readonly Brush NormalBrush = Frozen(Color.FromRgb(0xDD, 0xDD, 0xDD));
    static readonly Brush ProblemBrush = Frozen(Color.FromRgb(0xFF, 0x55, 0x55));
    static readonly Brush BiasWarningBrush = Frozen(Color.FromRgb(0xFF, 0xB3, 0x00));

    Point _location;

    public PartViewModel(EditorViewModel editor, Component model)
    {
        Editor = editor;
        Model = model;
        _location = LocationOf(model.Position);
        foreach (var pin in model.Pins) Connectors.Add(new ConnectorViewModel(this, pin));
        _valueText = FormatValue();
    }

    public EditorViewModel Editor { get; }
    public Component Model { get; }
    public ObservableCollection<ConnectorViewModel> Connectors { get; } = [];

    /// <summary>Top left of the box on the canvas. Nodify sets this while the part is dragged, already snapped to the grid.</summary>
    public Point Location
    {
        get => _location;
        set
        {
            if (!SetProperty(ref _location, value)) return;
            Model.Position = new GridPoint(
                (int)Math.Round((value.X + Half) / PartSymbols.Unit),
                (int)Math.Round((value.Y + Half) / PartSymbols.Unit));
            foreach (var c in Connectors) c.RefreshAnchor();
        }
    }

    public static Point LocationOf(GridPoint position) =>
        new(position.X * PartSymbols.Unit - Half, position.Y * PartSymbols.Unit - Half);

    [ObservableProperty] bool _isSelected;
    partial void OnIsSelectedChanged(bool value) => Editor.OnSelectionChanged();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Stroke))]
    bool _hasProblem;

    /// <summary>The last run's bias check, for a transistor. Null for other parts and before a run.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Stroke), nameof(BiasToolTip))]
    TransistorBias? _bias;

    /// <summary>Hovering a transistor shows its bias verdict. Null shows no tooltip.</summary>
    public string? BiasToolTip => Bias is null ? null : $"{Bias.Summary}\n{Bias.Hint}";

    /// <summary>Red for a netlist problem, amber for a transistor the bias check flagged.</summary>
    public Brush Stroke => HasProblem ? ProblemBrush : Bias?.IsFlagged == true ? BiasWarningBrush : NormalBrush;

    // ----- Drawing -----

    public Geometry SymbolLines => PartSymbols.Place(PartSymbols.For(Model).Lines, Model.Rotation, new Point(Half, Half));
    public Geometry SymbolFill => PartSymbols.Place(PartSymbols.For(Model).Fill, Model.Rotation, new Point(Half, Half));
    public Geometry HitArea => PartSymbols.Place(PartSymbols.HitArea(Model), Model.Rotation, new Point(Half, Half));

    public bool HasLabel => PartSymbols.LabelAnchor(Model) is not null;

    Vector LabelCentre
    {
        get
        {
            var a = PartSymbols.LabelAnchor(Model) ?? default;
            var r = Model.Rotation switch
            {
                90 => new Vector(-a.Y, a.X),
                180 => new Vector(-a.X, -a.Y),
                270 => new Vector(a.Y, -a.X),
                _ => a,
            };
            // A label beside a vertical part needs more room than one under a horizontal part.
            if (r.Y == 0 && r.X != 0) r.X = Math.Sign(r.X) * 46;
            return r;
        }
    }

    /// <summary>Top left of the 64 x 30 label box.</summary>
    public double LabelLeft => Half + LabelCentre.X - 32;
    public double LabelTop => Half + LabelCentre.Y - 15;

    public string ValueLabel => Model switch
    {
        Resistor r => SpiceValue.Format(r.Value),
        Capacitor c => SpiceValue.Format(c.Value) + "F",
        Inductor l => SpiceValue.Format(l.Value) + "H",
        Potentiometer p => SpiceValue.Format(p.Value),
        Semiconductor s => s.PartNumber,
        Battery b => SpiceValue.Format(b.Volts) + "V",
        _ => "",
    };

    public void Rotate()
    {
        Model.RotateClockwise();
        OnPropertyChanged(nameof(SymbolLines));
        OnPropertyChanged(nameof(SymbolFill));
        OnPropertyChanged(nameof(HitArea));
        OnPropertyChanged(nameof(LabelLeft));
        OnPropertyChanged(nameof(LabelTop));
        foreach (var c in Connectors) c.RefreshGeometry();
    }

    // ----- Property panel -----

    public string KindName => Model switch
    {
        Resistor => "Resistor",
        Capacitor => "Capacitor",
        Inductor => "Inductor",
        Potentiometer => "Potentiometer",
        Diode => "Diode",
        NpnTransistor => "NPN transistor",
        PnpTransistor => "PNP transistor",
        Battery => "Battery",
        Ground => "Ground",
        _ => Model.GetType().Name,
    };

    public string RefDes
    {
        get => Model.RefDes;
        set
        {
            var name = value.Trim();
            if (name.Length == 0 || name == Model.RefDes) return;
            Model.RefDes = name;
            OnPropertyChanged();
            foreach (var c in Connectors) c.RefreshTitle();
            Editor.NotifyChanged();
        }
    }

    /// <summary>Resistance, capacitance, inductance or voltage: whatever the part's one number is.</summary>
    public bool HasValue => Model is TwoTerminal or Potentiometer or Battery;

    public string ValueUnit => Model switch
    {
        Resistor or Potentiometer => "ohms",
        Capacitor => "farads",
        Inductor => "henries",
        Battery => "volts",
        _ => "",
    };

    string _valueText;
    [ObservableProperty] string _valueError = "";

    /// <summary>The value as typed: 4k7, 100n, 2.2u. Bad text is kept so it can be fixed, and the part keeps its old value.</summary>
    public string ValueText
    {
        get => _valueText;
        set
        {
            SetProperty(ref _valueText, value);
            if (!SpiceValue.TryParse(value, out var v) || !double.IsFinite(v) || v <= 0)
            {
                ValueError = $"'{value}' isn't a value above zero, like 4.7k, 100n or 9.";
                return;
            }
            ValueError = "";
            switch (Model)
            {
                case TwoTerminal t: t.Value = v; break;
                case Potentiometer p: p.Value = v; break;
                case Battery b: b.Volts = v; break;
            }
            OnPropertyChanged(nameof(ValueLabel));
            Editor.NotifyChanged();
        }
    }

    string FormatValue() => Model switch
    {
        TwoTerminal t => SpiceValue.Format(t.Value),
        Potentiometer p => SpiceValue.Format(p.Value),
        Battery b => SpiceValue.Format(b.Volts),
        _ => "",
    };

    public bool HasPartNumber => Model is Semiconductor;

    public IReadOnlyList<string> PartNumbers => Model switch
    {
        Diode => ModelsOf(ModelKind.Diode),
        NpnTransistor => ModelsOf(ModelKind.Npn),
        PnpTransistor => ModelsOf(ModelKind.Pnp),
        _ => [],
    };

    static IReadOnlyList<string> ModelsOf(ModelKind kind) =>
        ModelLibrary.OfKind(kind).Select(m => m.PartNumber).Order().ToList();

    public string? PartNumber
    {
        get => (Model as Semiconductor)?.PartNumber;
        set
        {
            if (Model is not Semiconductor s || value is null || value == s.PartNumber) return;
            s.PartNumber = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ValueLabel));
            Editor.NotifyChanged();
        }
    }

    public bool HasWiper => Model is Potentiometer;

    /// <summary>Pot wiper, 0 (at lug 1) to 1 (at lug 3).</summary>
    public double Wiper
    {
        get => (Model as Potentiometer)?.WiperPosition ?? 0;
        set
        {
            if (Model is not Potentiometer p) return;
            p.WiperPosition = Math.Clamp(value, 0, 1);
            OnPropertyChanged();
            OnPropertyChanged(nameof(WiperPercent));
            Editor.NotifyChanged();
        }
    }

    public string WiperPercent => $"{Wiper:P0} toward lug 3";

    static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}

/// <summary>A wire between two pins.</summary>
public class WireViewModel(Wire model, ConnectorViewModel source, ConnectorViewModel target)
{
    public Wire Model { get; } = model;
    public ConnectorViewModel Source { get; } = source;
    public ConnectorViewModel Target { get; } = target;
}

/// <summary>The canvas: the circuit being drawn, and every edit to it.</summary>
public partial class EditorViewModel : ObservableObject
{
    public Circuit Circuit { get; private set; } = new();
    public ObservableCollection<PartViewModel> Parts { get; } = [];
    public ObservableCollection<WireViewModel> Wires { get; } = [];

    /// <summary>Raised after any edit that can change the netlist, so the app can tell when the last run is out of date.</summary>
    public event EventHandler? Changed;

    internal void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>The part the property panel shows: the selected part, if exactly one is selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedPart), nameof(HasNoSelectedPart))]
    PartViewModel? _selectedPart;

    public bool HasSelectedPart => SelectedPart is not null;
    public bool HasNoSelectedPart => SelectedPart is null;

    /// <summary>Replaces what's on the canvas with this circuit.</summary>
    public void Load(Circuit circuit)
    {
        Circuit = circuit;
        Wires.Clear();
        Parts.Clear();
        SelectedPart = null;

        var connectors = new Dictionary<Pin, ConnectorViewModel>();
        foreach (var component in circuit.Components)
        {
            var part = new PartViewModel(this, component);
            Parts.Add(part);
            foreach (var c in part.Connectors) connectors[c.Pin] = c;
        }
        foreach (var wire in circuit.Wires)
            Wires.Add(new WireViewModel(wire, connectors[wire.From], connectors[wire.To]));

        RefreshConnections();
        RefreshMarks();
        NotifyChanged();
    }

    /// <summary>Places a new part with its centre on the grid point nearest <paramref name="canvasPoint"/>, and selects it.</summary>
    public PartViewModel AddPart(PartKind kind, Point canvasPoint)
    {
        var position = new GridPoint(
            (int)Math.Round(canvasPoint.X / PartSymbols.Unit),
            (int)Math.Round(canvasPoint.Y / PartSymbols.Unit));
        var part = new PartViewModel(this, kind.AddTo(Circuit, position));
        Parts.Add(part);
        foreach (var p in Parts) p.IsSelected = p == part;
        NotifyChanged();
        return part;
    }

    [RelayCommand]
    void RotateSelected()
    {
        foreach (var p in Parts.Where(p => p.IsSelected)) p.Rotate();
    }

    [RelayCommand]
    void DeleteSelected()
    {
        foreach (var part in Parts.Where(p => p.IsSelected).ToList())
        {
            var gone = Circuit.Remove(part.Model);
            foreach (var w in Wires.Where(w => gone.Contains(w.Model)).ToList()) Wires.Remove(w);
            Parts.Remove(part);
        }
        RefreshConnections();
        RefreshMarks();
        NotifyChanged();
        OnSelectionChanged();
    }

    /// <summary>
    /// Nodify calls this when a wire is dropped. The parameter is (source, target); target is null over empty canvas.
    /// Nodify 7 sends a ValueTuple, although its docs say Tuple, so this accepts either through ITuple.
    /// </summary>
    [RelayCommand]
    void Connect(object? parameter)
    {
        if (parameter is not ITuple { Length: 2 } pair ||
            pair[0] is not ConnectorViewModel a || pair[1] is not ConnectorViewModel b) return;
        if (a == b) return;
        if (Wires.Any(w => (w.Source == a && w.Target == b) || (w.Source == b && w.Target == a))) return;

        Wires.Add(new WireViewModel(Circuit.Connect(a.Pin, b.Pin), a, b));
        a.IsConnected = b.IsConnected = true;
        NotifyChanged();
    }

    [RelayCommand]
    void RemoveWire(WireViewModel? wire)
    {
        if (wire is null) return;
        Circuit.Disconnect(wire.Model);
        Wires.Remove(wire);
        RefreshConnections();
        NotifyChanged();
    }

    /// <summary>Removes every wire on a pin.</summary>
    [RelayCommand]
    public void DisconnectPin(ConnectorViewModel? pin)
    {
        if (pin is null) return;
        foreach (var w in Wires.Where(w => w.Source == pin || w.Target == pin).ToList())
        {
            Circuit.Disconnect(w.Model);
            Wires.Remove(w);
        }
        RefreshConnections();
        NotifyChanged();
    }

    public void MarkInput(ConnectorViewModel pin)
    {
        Circuit.InputPin = pin.Pin;
        if (Circuit.OutputPin == pin.Pin) Circuit.OutputPin = null;
        RefreshMarks();
        NotifyChanged();
    }

    public void MarkOutput(ConnectorViewModel pin)
    {
        Circuit.OutputPin = pin.Pin;
        if (Circuit.InputPin == pin.Pin) Circuit.InputPin = null;
        RefreshMarks();
        NotifyChanged();
    }

    /// <summary>Takes the IN or OUT mark off a pin.</summary>
    public void ClearMark(ConnectorViewModel pin)
    {
        if (Circuit.InputPin == pin.Pin) Circuit.InputPin = null;
        if (Circuit.OutputPin == pin.Pin) Circuit.OutputPin = null;
        RefreshMarks();
        NotifyChanged();
    }

    /// <summary>Turns the parts a netlist problem names red, so the user can see where to look.</summary>
    public void ShowProblems(IEnumerable<NetlistProblem> problems)
    {
        var named = problems.SelectMany(p => p.Components).ToHashSet();
        foreach (var p in Parts) p.HasProblem = named.Contains(p.Model);
    }

    public void ClearProblems()
    {
        foreach (var p in Parts) p.HasProblem = false;
    }

    /// <summary>Show the DC voltage tags on the canvas. The values stay either way.</summary>
    [ObservableProperty] bool _showBias = true;

    partial void OnShowBiasChanged(bool value)
    {
        foreach (var c in Parts.SelectMany(p => p.Connectors)) c.RefreshBiasVisibility();
    }

    /// <summary>True when the circuit changed since the bias was simulated.</summary>
    [ObservableProperty] bool _isBiasStale;

    partial void OnIsBiasStaleChanged(bool value)
    {
        foreach (var c in Parts.SelectMany(p => p.Connectors)) c.IsBiasStale = value;
    }

    /// <summary>Puts a run's DC voltages and bias verdicts on the canvas.</summary>
    public void ShowBiasResult(
        IReadOnlyDictionary<Pin, string> netOf, IReadOnlyDictionary<string, double> dcVoltages, IReadOnlyList<TransistorBias> report)
    {
        var tagPins = BiasCheck.LabelPins(Circuit, netOf).Values.ToHashSet();
        var verdicts = report.ToDictionary(r => (Component)r.Transistor);
        foreach (var part in Parts)
        {
            part.Bias = verdicts.GetValueOrDefault(part.Model);
            foreach (var c in part.Connectors)
            {
                double? v = netOf.TryGetValue(c.Pin, out var net) ? BiasCheck.VoltageOf(net, dcVoltages) : null;
                c.BiasInfo = v is { } dc ? $"net {net}: {FormatVolts(dc)} DC" : null;
                c.BiasText = v is { } t && tagPins.Contains(c.Pin) ? FormatVolts(t) : null;
                c.IsBiasStale = false;
            }
        }
        IsBiasStale = false;
    }

    public void ClearBias()
    {
        foreach (var part in Parts)
        {
            part.Bias = null;
            foreach (var c in part.Connectors) c.BiasText = c.BiasInfo = null;
        }
    }

    static string FormatVolts(double v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " V";

    internal void OnSelectionChanged()
    {
        PartViewModel? only = null;
        int count = 0;
        foreach (var p in Parts)
            if (p.IsSelected) { only = p; count++; }
        SelectedPart = count == 1 ? only : null;
    }

    void RefreshConnections()
    {
        var wired = Wires.SelectMany(w => new[] { w.Source, w.Target }).ToHashSet();
        foreach (var c in Parts.SelectMany(p => p.Connectors)) c.IsConnected = wired.Contains(c);
    }

    void RefreshMarks()
    {
        foreach (var c in Parts.SelectMany(p => p.Connectors))
        {
            c.IsInput = c.Pin == Circuit.InputPin;
            c.IsOutput = c.Pin == Circuit.OutputPin;
        }
    }
}
