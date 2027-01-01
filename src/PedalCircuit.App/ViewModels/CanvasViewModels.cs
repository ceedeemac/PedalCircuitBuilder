using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PedalCircuit.Core;

namespace PedalCircuit.App.ViewModels;

// The canvas edits a real PedalCircuit.Core Circuit: each part view model wraps a Component,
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

    /// <summary>Centre of the pin inside the part's box.</summary>
    public double X => Part.Half + Offset.X * PartSymbols.Unit;
    public double Y => Part.Half + Offset.Y * PartSymbols.Unit;

    // ----- A block's pin names, written inside its box next to each pin -----

    const double PortNameWidth = 70;

    /// <summary>The pin's name inside a block's box, such as IN or V+. Null for other parts, whose pins aren't named on the canvas.</summary>
    public string? PortName => Pin.Owner is Block ? Pin.Name : null;
    public bool HasPortName => PortName is not null;

    /// <summary>Top left of the 70 x 14 name box, relative to the pin centre: just inside the box, on the pin's side.</summary>
    public double PortNameLeft => Side switch
    {
        "Left" => 24,
        "Right" => -24 - PortNameWidth,
        _ => -PortNameWidth / 2,
    };

    public double PortNameTop => Side switch
    {
        "Top" => 22,
        "Bottom" => -36,
        _ => -8,
    };

    public TextAlignment PortNameAlignment => Side switch
    {
        "Left" => TextAlignment.Left,
        "Right" => TextAlignment.Right,
        _ => TextAlignment.Center,
    };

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
        OnPropertyChanged(nameof(PortNameLeft));
        OnPropertyChanged(nameof(PortNameTop));
        OnPropertyChanged(nameof(PortNameAlignment));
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
    /// <summary>Most parts are a 120 x 120 box with the part's position at its centre. A block's box grows to hold it.</summary>
    public const double DefaultSize = 120;

    static readonly Brush NormalBrush = Frozen(Color.FromRgb(0xDD, 0xDD, 0xDD));
    static readonly Brush ProblemBrush = Frozen(Color.FromRgb(0xFF, 0x55, 0x55));
    static readonly Brush BiasWarningBrush = Frozen(Color.FromRgb(0xFF, 0xB3, 0x00));

    Point _location;

    public PartViewModel(EditorViewModel editor, Component model)
    {
        Editor = editor;
        Model = model;
        // A whole number of grid units either side, so the part's centre stays on the grid when Nodify snaps the box.
        Half = model is Block b ? (Math.Max(b.HalfWidth, b.HalfHeight) + 2) * PartSymbols.Unit : DefaultSize / 2;
        _location = LocationOf(model.Position);
        foreach (var pin in model.Pins) Connectors.Add(new ConnectorViewModel(this, pin));
        if (model is Block block)
            foreach (var pot in block.Knobs) Knobs.Add(new KnobViewModel(editor, pot));
        _valueText = FormatValue();
        ResetSweep();
    }

    /// <summary>Half the box's width and height, in pixels.</summary>
    public double Half { get; }

    /// <summary>The box's width and height, in pixels.</summary>
    public double Size => 2 * Half;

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
            Editor.NotifyEdited();   // a move changes the saved design, not the netlist
        }
    }

    Point LocationOf(GridPoint position) =>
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

    /// <summary>How far, in grid units along each axis, a label may be dragged from its part's centre.</summary>
    public const int LabelReach = 6;

    /// <summary>The label's centre relative to the part's centre, in pixels, after rotation.</summary>
    public Vector LabelCentre
    {
        get
        {
            if (Model.LabelOffset is { } moved)
            {
                var g = moved.Rotate(Model.Rotation);
                return new Vector(g.X * PartSymbols.Unit, g.Y * PartSymbols.Unit);
            }
            var a = PartSymbols.LabelAnchor(Model) ?? default;
            var r = Model.Rotation switch
            {
                90 => new Vector(-a.Y, a.X),
                180 => new Vector(-a.X, -a.Y),
                270 => new Vector(a.Y, -a.X),
                _ => a,
            };
            // A label beside a vertical part needs more room than one under a horizontal part.
            if (r.Y == 0 && r.X != 0) r.X = Model is Block ? r.X + Math.Sign(r.X) * 24 : Math.Sign(r.X) * 46;
            return r;
        }
    }

    /// <summary>Top left of the 64 x 30 label box.</summary>
    public double LabelLeft => Half + LabelCentre.X - 32;
    public double LabelTop => Half + LabelCentre.Y - 15;

    internal void RefreshLabel()
    {
        OnPropertyChanged(nameof(LabelLeft));
        OnPropertyChanged(nameof(LabelTop));
    }

    public string ValueLabel => Model switch
    {
        Resistor r => SpiceValue.Format(r.Value),
        Capacitor c => SpiceValue.Format(c.Value) + "F",
        Inductor l => SpiceValue.Format(l.Value) + "H",
        Potentiometer p => SpiceValue.Format(p.Value),
        Semiconductor s => s.PartNumber,
        Battery b => SpiceValue.Format(b.Volts) + "V",
        Delay d => SpiceValue.Format(d.Seconds) + "s",
        Lfo l => Plain(l.Hertz) + " Hz",
        Block b => b.BlockName,
        _ => "",
    };

    public void Rotate()
    {
        Model.RotateClockwise();
        OnPropertyChanged(nameof(SymbolLines));
        OnPropertyChanged(nameof(SymbolFill));
        OnPropertyChanged(nameof(HitArea));
        RefreshLabel();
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
        Jfet => "N-channel JFET",
        PJfet => "P-channel JFET",
        OpAmp => "Op-amp",
        Delay => "Delay",
        Lfo => "LFO (slow wave)",
        Battery => "Battery",
        Ground => "Ground",
        Block b => "Block: " + b.BlockName,
        _ => Model.GetType().Name,
    };

    // ----- Blocks -----

    public bool IsBlock => Model is Block;

    public string BlockDescription => (Model as Block)?.Description ?? "";
    public bool HasBlockDescription => BlockDescription.Length > 0;

    /// <summary>The block's outside pins and what each stands for inside, for the property panel.</summary>
    public string BlockPins => Model is Block b
        ? string.Join("\n", b.Ports.Select(p => $"{p.Name}: {p.Inner.Owner.RefDes} pin {p.Inner.Name}"))
        : "";

    /// <summary>What is inside a block, such as "R1 4.7k, C1 100n".</summary>
    public string BlockParts => Model is Block b
        ? string.Join(", ", b.Inner.Components.Where(c => c is not Ground).Select(c => $"{c.RefDes} {Describe(c)}".Trim()))
        : "";

    static string Describe(Component c) => c switch
    {
        Resistor r => SpiceValue.Format(r.Value),
        Capacitor cap => SpiceValue.Format(cap.Value) + "F",
        Inductor l => SpiceValue.Format(l.Value) + "H",
        Potentiometer p => SpiceValue.Format(p.Value) + " pot",
        Semiconductor s => s.PartNumber,
        Battery bat => SpiceValue.Format(bat.Volts) + "V",
        Delay d => SpiceValue.Format(d.Seconds) + "s",
        Lfo lfo => Plain(lfo.Hertz) + " Hz",
        Block blk => blk.BlockName,
        _ => "",
    };

    /// <summary>A block's pots, which can be turned on this block without opening it up.</summary>
    public ObservableCollection<KnobViewModel> Knobs { get; } = [];
    public bool HasKnobs => Knobs.Count > 0;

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

    /// <summary>Resistance, capacitance, inductance, voltage, time or rate: whatever the part's one number is.</summary>
    public bool HasValue => Model is TwoTerminal or Potentiometer or Battery or Delay or Lfo;

    public string ValueUnit => Model switch
    {
        Resistor or Potentiometer => "ohms",
        Capacitor => "farads",
        Inductor => "henries",
        Battery => "volts",
        Delay => "seconds",
        Lfo => "hertz",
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
            SetModelValue(v);
            if (!_sliding) ResetSweep();   // typing a value re-centres the slider on it
        }
    }

    void SetModelValue(double v)
    {
        switch (Model)
        {
            case TwoTerminal t: t.Value = v; break;
            case Potentiometer p: p.Value = v; break;
            case Battery b: b.Volts = v; break;
            case Delay d: d.Seconds = v; break;
            case Lfo l: l.Hertz = v; break;
        }
        OnPropertyChanged(nameof(ValueLabel));
        Editor.NotifyChanged();
    }

    // ----- Value slider: standard (E12) values from a tenth to ten times the value -----

    IReadOnlyList<double> _sweep = [];
    int _sweepIndex;
    bool _sliding;

    /// <summary>Resistors, capacitors, inductors, pots, delays and LFOs get a slider. A battery's voltage doesn't.</summary>
    public bool HasSweep => Model is TwoTerminal or Potentiometer or Delay or Lfo;

    public int SweepMaximum => Math.Max(0, _sweep.Count - 1);

    /// <summary>Where the slider is in the list of standard values.</summary>
    public int SweepIndex
    {
        get => _sweepIndex;
        set
        {
            value = Math.Clamp(value, 0, SweepMaximum);
            if (!SetProperty(ref _sweepIndex, value) || _sweep.Count == 0) return;
            _sliding = true;
            try { ValueText = Show(_sweep[value]); }
            finally { _sliding = false; }
            OnPropertyChanged(nameof(SweepRangeText));
        }
    }

    public string SweepRangeText => _sweep.Count == 0 ? ""
        : $"{Show(_sweep[0])} to {Show(_sweep[^1])} in standard steps";

    void ResetSweep()
    {
        if (!HasSweep) return;
        double v = Model switch { TwoTerminal t => t.Value, Potentiometer p => p.Value, Delay d => d.Seconds, Lfo l => l.Hertz, _ => 0 };
        if (!double.IsFinite(v) || v <= 0) return;
        var (low, high) = Model switch
        {
            Delay => (Delay.MinSeconds, Delay.MaxSeconds),
            Lfo => (Lfo.MinHertz, Lfo.MaxHertz),
            _ => (0, double.PositiveInfinity),
        };
        var steps = PreferredValues.SweepAround(v).Where(x => x >= low && x <= high).ToList();
        _sweep = steps.Count > 0 ? steps : [Math.Clamp(v, low, high)];
        _sweepIndex = PreferredValues.IndexOf(_sweep, v);
        OnPropertyChanged(nameof(SweepMaximum));
        OnPropertyChanged(nameof(SweepIndex));
        OnPropertyChanged(nameof(SweepRangeText));
    }

    string FormatValue() => Model switch
    {
        TwoTerminal t => SpiceValue.Format(t.Value),
        Potentiometer p => SpiceValue.Format(p.Value),
        Battery b => SpiceValue.Format(b.Volts),
        Delay d => SpiceValue.Format(d.Seconds),
        Lfo l => Plain(l.Hertz),
        _ => "",
    };

    /// <summary>A value as the Value box writes it. An LFO's rate reads 0.8, not 800m.</summary>
    string Show(double v) => Model is Lfo ? Plain(v) : SpiceValue.Format(v);

    static string Plain(double v) => v.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

    public bool HasPartNumber => Model is Semiconductor;

    public IReadOnlyList<string> PartNumbers => Model switch
    {
        Diode => ModelsOf(ModelKind.Diode),
        NpnTransistor => ModelsOf(ModelKind.Npn),
        PnpTransistor => ModelsOf(ModelKind.Pnp),
        Jfet => ModelsOf(ModelKind.Njf),
        PJfet => ModelsOf(ModelKind.Pjf),
        OpAmp => ModelsOf(ModelKind.OpAmp),
        _ => [],
    };

    /// <summary>What the selected part number is, from its library file, for the property panel.</summary>
    public string PartDescription =>
        Model is Semiconductor s && ModelLibrary.TryGet(s.PartNumber, out var m) ? m.Description : "";

    /// <summary>Where the selected part number's model came from, and its terms, for the property panel.</summary>
    public string PartSource =>
        Model is Semiconductor s && ModelLibrary.TryGet(s.PartNumber, out var m) && m.Source.Length > 0
            ? $"Model: {m.Source}" + (m.License.Length > 0 ? $" ({m.License})" : "")
            : "";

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
            OnPropertyChanged(nameof(PartDescription));
            OnPropertyChanged(nameof(PartSource));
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

/// <summary>A pot inside a block, turned from the property panel without opening the block up.</summary>
public partial class KnobViewModel(EditorViewModel editor, Potentiometer pot) : ObservableObject
{
    public string Name => $"{pot.RefDes} ({SpiceValue.Format(pot.Value)})";

    /// <summary>Wiper, 0 (at lug 1) to 1 (at lug 3).</summary>
    public double Wiper
    {
        get => pot.WiperPosition;
        set
        {
            value = Math.Clamp(value, 0, 1);
            if (value == pot.WiperPosition) return;
            pot.WiperPosition = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(WiperPercent));
            editor.NotifyChanged();
        }
    }

    public string WiperPercent => $"{Wiper:P0} toward lug 3";
}

/// <summary>
/// A wire between two pins. With no bends Nodify draws it, in right angles. With bends it runs
/// from the source pin through each bend to the target pin, in right angles, drawn by <see cref="Route"/>.
/// </summary>
public partial class WireViewModel : ObservableObject
{
    public WireViewModel(EditorViewModel editor, Wire model, ConnectorViewModel source, ConnectorViewModel target)
    {
        Editor = editor;
        Model = model;
        Source = source;
        Target = target;
        source.PropertyChanged += OnEndChanged;
        target.PropertyChanged += OnEndChanged;
        RebuildBends();
    }

    public EditorViewModel Editor { get; }
    public Wire Model { get; }
    public ConnectorViewModel Source { get; }
    public ConnectorViewModel Target { get; }

    public ObservableCollection<BendViewModel> Bends { get; } = [];

    public bool HasBends => Bends.Count > 0;
    public bool HasNoBends => Bends.Count == 0;

    /// <summary>True when Nodify draws the wire: it has no bends and isn't a plain straight line.</summary>
    public bool IsStep => HasNoBends && !WireRoute.IsStraight(Model);
    public bool IsDrawnHere => !IsStep;

    void OnEndChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ConnectorViewModel.Anchor) or nameof(ConnectorViewModel.Side))
            RefreshRoute();   // a wire can become, or stop being, a straight line
    }

    /// <summary>Stops following the pins, once the wire is off the canvas.</summary>
    internal void Detach()
    {
        Source.PropertyChanged -= OnEndChanged;
        Target.PropertyChanged -= OnEndChanged;
    }

    /// <summary>Makes the bend handles match the model's bends.</summary>
    internal void RebuildBends()
    {
        Bends.Clear();
        for (int i = 0; i < Model.Bends.Count; i++) Bends.Add(new BendViewModel(this, i));
        OnPropertyChanged(nameof(HasBends));
        OnPropertyChanged(nameof(HasNoBends));
        RefreshRoute();
    }

    internal void RefreshRoute()
    {
        OnPropertyChanged(nameof(IsStep));
        OnPropertyChanged(nameof(IsDrawnHere));
        OnPropertyChanged(nameof(Route));
    }

    /// <summary>The corner points the wire passes through, in canvas coordinates: pin, corners and bends, pin.</summary>
    public IReadOnlyList<Point> RoutePoints() => WireRoute.Points(Model).Select(BendViewModel.LocationOf).ToList();

    /// <summary>The wire's path through its bends. Empty when Nodify draws the wire.</summary>
    public Geometry Route
    {
        get
        {
            if (IsStep) return Geometry.Empty;
            var pts = RoutePoints();
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(pts[0], false, false);
                ctx.PolyLineTo(pts.Skip(1).ToList(), true, true);
            }
            geo.Freeze();
            return geo;
        }
    }

    /// <summary>
    /// Where a new bend clicked at <paramref name="p"/> goes in the bend list: between the two
    /// stops whose stretch of wire passes nearest the click.
    /// </summary>
    public int IndexForNewBend(Point p)
    {
        var pts = RoutePoints();
        int best = 0;
        double bestDistance = double.MaxValue;
        // Each stretch between stops is two segments: points 2i..2i+1 and 2i+1..2i+2.
        for (int i = 0; 2 * i + 2 < pts.Count; i++)
        {
            double d = Math.Min(Distance(p, pts[2 * i], pts[2 * i + 1]), Distance(p, pts[2 * i + 1], pts[2 * i + 2]));
            if (d < bestDistance) { bestDistance = d; best = i; }
        }
        return best;
    }

    static double Distance(Point p, Point a, Point b)
    {
        var ab = b - a;
        double len2 = ab.LengthSquared;
        double t = len2 == 0 ? 0 : Math.Clamp(Vector.Multiply(p - a, ab) / len2, 0, 1);
        return (p - (a + t * ab)).Length;
    }

    /// <summary>Nodify's split gesture (double-click) on a wire with no bends, or a double-click on a bent wire.</summary>
    [RelayCommand]
    void AddBend(Point canvasPoint) => Editor.AddBend(this, canvasPoint);
}

/// <summary>One bend of a wire: a small handle that can be dragged, or double-clicked to remove.</summary>
public partial class BendViewModel(WireViewModel wire, int index) : ObservableObject
{
    public const double HandleSize = 8;

    public WireViewModel Wire { get; } = wire;
    public int Index { get; } = index;

    public GridPoint Point => Wire.Model.Bends[Index];

    public static Point LocationOf(GridPoint g) => new(g.X * PartSymbols.Unit, g.Y * PartSymbols.Unit);

    /// <summary>Top left of the handle, centred on the bend.</summary>
    public double Left => LocationOf(Point).X - HandleSize / 2;
    public double Top => LocationOf(Point).Y - HandleSize / 2;

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Point));
        OnPropertyChanged(nameof(Left));
        OnPropertyChanged(nameof(Top));
    }
}

/// <summary>The canvas: the circuit being drawn, and every edit to it.</summary>
public partial class EditorViewModel : ObservableObject
{
    public Circuit Circuit { get; private set; } = new();
    public ObservableCollection<PartViewModel> Parts { get; } = [];
    public ObservableCollection<WireViewModel> Wires { get; } = [];

    /// <summary>Raised after any edit that can change the netlist, so the app can tell when the last run is out of date.</summary>
    public event EventHandler? Changed;

    internal void NotifyChanged()
    {
        Changed?.Invoke(this, EventArgs.Empty);
        Edited?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Raised after any edit that changes the saved design, including moves and wire bends,
    /// which don't change the netlist. Undo and the unsaved-changes mark follow this.
    /// </summary>
    public event EventHandler? Edited;

    internal void NotifyEdited() => Edited?.Invoke(this, EventArgs.Empty);

    /// <summary>True while parts or a wire bend are being dragged, so a whole drag becomes one undo step.</summary>
    [ObservableProperty] bool _isDragging;

    partial void OnIsDraggingChanged(bool value)
    {
        if (!value) NotifyEdited();   // the drag is over: now it counts
    }

    [RelayCommand] void ItemsDragStarted() => IsDragging = true;
    [RelayCommand] void ItemsDragCompleted() => IsDragging = false;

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
        foreach (var w in Wires) w.Detach();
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
            Wires.Add(new WireViewModel(this, wire, connectors[wire.From], connectors[wire.To]));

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

    // ----- Blocks -----

    /// <summary>The selected parts, in the circuit's order.</summary>
    public IReadOnlyList<Component> SelectedComponents() => Parts.Where(p => p.IsSelected).Select(p => p.Model).ToList();

    /// <summary>Raised when the selection changes, so commands that need a selection can turn on and off.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Puts a block where the planned parts were, wired as they were, and selects it.</summary>
    public void ReplaceWithBlock(BlockPlan plan, Block block)
    {
        var placed = BlockMaker.Replace(Circuit, plan, block);
        Load(Circuit);
        foreach (var p in Parts) p.IsSelected = p.Model == placed;
    }

    /// <summary>Opens the selected block back up into its parts, and selects them.</summary>
    [RelayCommand(CanExecute = nameof(CanUnpack))]
    void UnpackSelected()
    {
        if (SelectedPart?.Model is not Block block) return;
        var parts = BlockMaker.Unpack(Circuit, block).ToHashSet();
        Load(Circuit);
        foreach (var p in Parts) p.IsSelected = parts.Contains(p.Model);
    }
    bool CanUnpack() => SelectedPart?.Model is Block;

    partial void OnSelectedPartChanged(PartViewModel? value) => UnpackSelectedCommand.NotifyCanExecuteChanged();

    [RelayCommand]
    void RotateSelected()
    {
        var turned = Parts.Where(p => p.IsSelected).ToList();
        foreach (var p in turned) p.Rotate();
        if (turned.Count > 0) NotifyEdited();
    }

    [RelayCommand]
    void DeleteSelected()
    {
        foreach (var part in Parts.Where(p => p.IsSelected).ToList())
        {
            var gone = Circuit.Remove(part.Model);
            foreach (var w in Wires.Where(w => gone.Contains(w.Model)).ToList()) RemoveWireView(w);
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

        Wires.Add(new WireViewModel(this, Circuit.Connect(a.Pin, b.Pin), a, b));
        a.IsConnected = b.IsConnected = true;
        NotifyChanged();
    }

    [RelayCommand]
    void RemoveWire(WireViewModel? wire)
    {
        if (wire is null) return;
        Circuit.Disconnect(wire.Model);
        RemoveWireView(wire);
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
            RemoveWireView(w);
        }
        RefreshConnections();
        NotifyChanged();
    }

    void RemoveWireView(WireViewModel w)
    {
        w.Detach();
        Wires.Remove(w);
    }

    // ----- Wire bends -----

    static GridPoint Snap(Point p) =>
        new((int)Math.Round(p.X / PartSymbols.Unit), (int)Math.Round(p.Y / PartSymbols.Unit));

    /// <summary>Adds a bend at the grid point nearest <paramref name="canvasPoint"/>, in the stretch of wire nearest it.</summary>
    public void AddBend(WireViewModel wire, Point canvasPoint)
    {
        var g = Snap(canvasPoint);
        if (wire.Model.Bends.Contains(g)) return;
        wire.Model.Bends.Insert(wire.IndexForNewBend(canvasPoint), g);
        wire.RebuildBends();
        NotifyEdited();
    }

    /// <summary>Moves a bend to the grid point nearest <paramref name="canvasPoint"/>, while it's dragged.</summary>
    public void MoveBend(BendViewModel bend, Point canvasPoint)
    {
        var g = Snap(canvasPoint);
        if (bend.Point == g) return;
        bend.Wire.Model.Bends[bend.Index] = g;
        bend.Refresh();
        bend.Wire.RefreshRoute();
        if (!IsDragging) NotifyEdited();
    }

    public void RemoveBend(BendViewModel bend)
    {
        bend.Wire.Model.Bends.RemoveAt(bend.Index);
        bend.Wire.RebuildBends();
        NotifyEdited();
    }

    // ----- Part labels -----

    /// <summary>
    /// Moves a part's label so its centre is on the grid point nearest <paramref name="centre"/>,
    /// given relative to the part's centre in pixels, while it's dragged. It stays within reach of the part.
    /// </summary>
    public void MoveLabel(PartViewModel part, Vector centre)
    {
        int Clamp(double pixels) => Math.Clamp((int)Math.Round(pixels / PartSymbols.Unit), -PartViewModel.LabelReach, PartViewModel.LabelReach);
        // Undo the part's rotation, so the stored offset turns with the part.
        var offset = new GridPoint(Clamp(centre.X), Clamp(centre.Y)).Rotate((360 - part.Model.Rotation) % 360);
        if (part.Model.LabelOffset == offset) return;
        part.Model.LabelOffset = offset;
        part.RefreshLabel();
        if (!IsDragging) NotifyEdited();
    }

    /// <summary>Puts a part's label back in its default spot.</summary>
    public void ResetLabel(PartViewModel part)
    {
        if (part.Model.LabelOffset is null) return;
        part.Model.LabelOffset = null;
        part.RefreshLabel();
        NotifyEdited();
    }

    // ----- Selection, kept across undo by each part's place in the list -----

    public IReadOnlyList<int> SelectedIndices() =>
        Parts.Select((p, i) => (p, i)).Where(x => x.p.IsSelected).Select(x => x.i).ToList();

    public void Select(IEnumerable<int> indices)
    {
        foreach (var i in indices)
            if (i >= 0 && i < Parts.Count) Parts[i].IsSelected = true;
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

    /// <summary>
    /// Puts a run's DC voltages and bias verdicts on the canvas. A transistor inside a block is
    /// shown on its block: amber when one inside is flagged.
    /// </summary>
    public void ShowBiasResult(Netlist netlist, IReadOnlyDictionary<string, double> dcVoltages, IReadOnlyList<TransistorBias> report)
    {
        var netOf = netlist.NetOf;
        var tagPins = BiasCheck.LabelPins(Circuit, netOf).Values.ToHashSet();
        var verdicts = report
            .GroupBy(r => netlist.TopOf(r.Transistor))
            .ToDictionary(g => g.Key, g => g.FirstOrDefault(r => r.IsFlagged) ?? g.First());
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
        SelectionChanged?.Invoke(this, EventArgs.Empty);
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
