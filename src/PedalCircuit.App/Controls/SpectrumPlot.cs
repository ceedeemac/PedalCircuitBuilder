using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PedalCircuit.Core;

namespace PedalCircuit.App.Controls;

/// <summary>
/// The input and output spectra on one plot: log frequency from 20 Hz to 20 kHz, level in dB
/// (0 dB = 1 V peak). Hovering shows the frequency and both levels under the pointer.
/// The FFTs run only when the plot is drawn and the data has changed, so a hidden tab costs nothing.
/// Each pixel column draws the loudest bin it covers, so narrow harmonic peaks never disappear.
/// </summary>
public sealed class SpectrumPlot : FrameworkElement
{
    public static readonly DependencyProperty InputProperty = Register(nameof(Input), typeof(double[]), null);
    public static readonly DependencyProperty OutputProperty = Register(nameof(Output), typeof(double[]), null);
    public static readonly DependencyProperty ReferenceProperty = Register(nameof(Reference), typeof(double[]), null);
    public static readonly DependencyProperty SampleRateProperty = Register(nameof(SampleRate), typeof(int), 48_000);

    static DependencyProperty Register(string name, Type type, object? fallback) =>
        DependencyProperty.Register(name, type, typeof(SpectrumPlot), new FrameworkPropertyMetadata(fallback,
            FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((SpectrumPlot)d).Invalidate()));

    public double[]? Input { get => (double[]?)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    public double[]? Output { get => (double[]?)GetValue(OutputProperty); set => SetValue(OutputProperty, value); }
    /// <summary>A/B compare: the output kept as A, drawn in green. Null for none.</summary>
    public double[]? Reference { get => (double[]?)GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }
    public int SampleRate { get => (int)GetValue(SampleRateProperty); set => SetValue(SampleRateProperty, value); }

    public const double MinHz = 20, MaxHz = 20_000;
    const double RangeDb = 100;   // the plot shows this many dB below its top line

    static readonly Brush Background = Frozen(Color.FromRgb(0x16, 0x16, 0x16));
    static readonly Brush InputBrush = Frozen(Color.FromRgb(0x99, 0x99, 0x99));
    static readonly Brush OutputBrush = Frozen(Colors.Orange);
    static readonly Brush LabelBrush = Frozen(Color.FromRgb(0xAA, 0xAA, 0xAA));
    static readonly Pen GridPen = FrozenPen(Color.FromRgb(0x33, 0x33, 0x33), 1);
    static readonly Pen MajorGridPen = FrozenPen(Color.FromRgb(0x48, 0x48, 0x48), 1);
    static readonly Pen InputPen = FrozenPen(Color.FromRgb(0x99, 0x99, 0x99), 1);
    static readonly Pen OutputPen = FrozenPen(Colors.Orange, 1.3);
    static readonly Brush ReferenceBrush = Frozen(Color.FromRgb(0x5C, 0xD6, 0x5C));
    static readonly Pen ReferencePen = FrozenPen(Color.FromRgb(0x5C, 0xD6, 0x5C), 1);
    static readonly Pen CursorPen = FrozenPen(Color.FromRgb(0x77, 0x77, 0x77), 1);
    static readonly Typeface Font = new("Segoe UI");

    const double LeftMargin = 52, RightMargin = 16, TopMargin = 18, BottomMargin = 18;

    Spectrum? _in, _out, _ref;
    bool _dirty = true;
    double? _hoverX;

    public SpectrumPlot()
    {
        ClipToBounds = true;
        Focusable = false;
        Cursor = Cursors.Cross;
    }

    void Invalidate()
    {
        _dirty = true;
        InvalidateVisual();
    }

    void Recompute()
    {
        if (!_dirty) return;
        _in = Input is { Length: > 1 } i ? SpectrumAnalyzer.Analyze(i, SampleRate) : null;
        _out = Output is { Length: > 1 } o ? SpectrumAnalyzer.Analyze(o, SampleRate) : null;
        _ref = Reference is { Length: > 1 } r ? SpectrumAnalyzer.Analyze(r, SampleRate) : null;
        _dirty = false;
    }

    Rect PlotArea => new(LeftMargin, TopMargin,
        Math.Max(1, ActualWidth - LeftMargin - RightMargin), Math.Max(1, ActualHeight - TopMargin - BottomMargin));

    double XOf(double hz, Rect a) => a.Left + Math.Log(hz / MinHz) / Math.Log(MaxHz / MinHz) * a.Width;
    double HzAt(double x, Rect a) => MinHz * Math.Pow(MaxHz / MinHz, (x - a.Left) / a.Width);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var x = e.GetPosition(this).X;
        var a = PlotArea;
        _hoverX = x >= a.Left && x <= a.Right ? x : null;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hoverX = null;
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        InvalidateVisual();
    }

    /// <summary>The loudest bin between two frequencies, or the nearest bin when the range falls between bins.</summary>
    static double LevelBetween(Spectrum s, double fromHz, double toHz)
    {
        double bin = s.BinHz;
        if (bin <= 0) return 0;
        int k0 = (int)Math.Ceiling(fromHz / bin);
        int k1 = (int)Math.Floor(toHz / bin);
        int n = s.Magnitude.Length;
        if (k1 < k0)
        {
            int k = Math.Clamp((int)Math.Round((fromHz + toHz) / 2 / bin), 0, n - 1);
            return s.Magnitude[k];
        }
        double best = 0;
        for (int k = Math.Max(0, k0); k <= Math.Min(n - 1, k1); k++) best = Math.Max(best, s.Magnitude[k]);
        return best;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Background, null, new Rect(RenderSize));
        var area = PlotArea;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        Recompute();
        if (_in is null && _out is null && _ref is null)
        {
            dc.DrawText(Text("Nothing to show yet.", LabelBrush, dpi), new Point(area.Left + 8, area.Top + 8));
            return;
        }

        // Top line: the loudest level shown, rounded up to 10 dB.
        double peak = Math.Max(Math.Max(Peak(_in), Peak(_out)), Peak(_ref));
        double topDb = Math.Ceiling(Spectrum.ToDb(peak) / 10) * 10;
        if (!double.IsFinite(topDb) || topDb < -150) topDb = 0;
        double YOf(double mag) => area.Top + Math.Clamp((topDb - Spectrum.ToDb(mag)) / RangeDb, 0, 1) * area.Height;

        DrawGrid(dc, area, dpi, topDb);

        dc.PushClip(new RectangleGeometry(area));
        DrawTrace(dc, area, _in, InputPen, YOf);
        DrawTrace(dc, area, _ref, ReferencePen, YOf);
        DrawTrace(dc, area, _out, OutputPen, YOf);
        dc.Pop();

        // Legend, or the readout under the pointer.
        if (_hoverX is { } hx)
        {
            dc.DrawLine(CursorPen, new Point(hx, area.Top), new Point(hx, area.Bottom));
            // Half a pixel either side, the same span a column draws.
            double lo = HzAt(hx - 0.5, area), hi = HzAt(hx + 0.5, area);
            double x = area.Left + 6;
            x += DrawText(dc, Hz(HzAt(hx, area)), LabelBrush, new Point(x, 1), dpi) + 14;
            if (_in is not null)
                x += DrawText(dc, $"In {Db(LevelBetween(_in, lo, hi))}", InputBrush, new Point(x, 1), dpi) + 14;
            if (_out is not null)
                x += DrawText(dc, $"Out {Db(LevelBetween(_out, lo, hi))}", OutputBrush, new Point(x, 1), dpi) + 14;
            if (_ref is not null)
                DrawText(dc, $"A {Db(LevelBetween(_ref, lo, hi))}", ReferenceBrush, new Point(x, 1), dpi);
        }
        else
        {
            double x = area.Left + 6;
            if (_in is not null) x += DrawText(dc, "In", InputBrush, new Point(x, 1), dpi) + 14;
            if (_out is not null) x += DrawText(dc, "Out", OutputBrush, new Point(x, 1), dpi) + 14;
            if (_ref is not null) x += DrawText(dc, "A", ReferenceBrush, new Point(x, 1), dpi) + 14;
            var hint = Text("dB re 1 V peak.   Hover to read a level.", LabelBrush, dpi, 10);
            if (area.Right - hint.Width > x + 16) dc.DrawText(hint, new Point(area.Right - hint.Width, 2));
        }
    }

    static double Peak(Spectrum? s)
    {
        if (s is null) return 0;
        double best = 0;
        for (int k = 0; k < s.Magnitude.Length; k++)
            if (s.FrequencyHz[k] >= MinHz && s.FrequencyHz[k] <= MaxHz) best = Math.Max(best, s.Magnitude[k]);
        return best;
    }

    void DrawGrid(DrawingContext dc, Rect area, double dpi, double topDb)
    {
        // Frequency: lines on 1-2-5 steps, labels on the ones that fit.
        foreach (var decade in new[] { 10.0, 100, 1000, 10000 })
            foreach (var m in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 })
            {
                double hz = decade * m;
                if (hz < MinHz || hz > MaxHz) continue;
                double x = XOf(hz, area);
                bool labelled = m is 1 or 2 or 5;
                dc.DrawLine(m == 1 ? MajorGridPen : GridPen, new Point(x, area.Top), new Point(x, area.Bottom));
                if (!labelled) continue;
                var ft = Text(Hz(hz), LabelBrush, dpi, 10);
                double left = Math.Clamp(x - ft.Width / 2, area.Left - 10, area.Right - ft.Width);
                dc.DrawText(ft, new Point(left, area.Bottom + 2));
            }

        // Level: a line every 10 dB, labelled every 20.
        for (int i = 0; i <= RangeDb / 10; i++)
        {
            double db = topDb - i * 10;
            double y = area.Top + i * 10 / RangeDb * area.Height;
            dc.DrawLine(GridPen, new Point(area.Left, y), new Point(area.Right, y));
            if (i % 2 != 0) continue;
            var ft = Text($"{db:0} dB", LabelBrush, dpi, 10);
            dc.DrawText(ft, new Point(area.Left - ft.Width - 4, y - ft.Height / 2));
        }
    }

    void DrawTrace(DrawingContext dc, Rect area, Spectrum? s, Pen pen, Func<double, double> yOf)
    {
        if (s is null || s.Magnitude.Length < 2) return;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            int columns = (int)Math.Ceiling(area.Width);
            for (int c = 0; c <= columns; c++)
            {
                double x = area.Left + c;
                double level = LevelBetween(s, HzAt(x - 0.5, area), HzAt(x + 0.5, area));
                var p = new Point(x, yOf(level));
                if (c == 0) ctx.BeginFigure(p, false, false);
                else ctx.LineTo(p, true, false);
            }
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }

    static string Hz(double hz) => hz >= 1000 ? $"{hz / 1000:0.##} kHz" : $"{hz:0.#} Hz";
    static string Db(double mag) => $"{Spectrum.ToDb(mag):0.0} dB";

    static FormattedText Text(string s, Brush brush, double dpi, double size = 11) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Font, size, brush, dpi);

    static double DrawText(DrawingContext dc, string s, Brush brush, Point at, double dpi)
    {
        var ft = Text(s, brush, dpi);
        dc.DrawText(ft, at);
        return ft.Width;
    }

    static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    static Pen FrozenPen(Color c, double thickness)
    {
        var p = new Pen(Frozen(c), thickness);
        p.Freeze();
        return p;
    }
}
