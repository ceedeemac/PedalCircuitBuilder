using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace PedalCircuit.App.Controls;

/// <summary>
/// The input and output waveforms on one plot. Opens on the whole note; the mouse wheel zooms
/// around the pointer, dragging pans, and a double-click shows the whole note again.
/// Draws one min/max bar per pixel column, so a 10 s note at 48 kHz stays fast.
/// </summary>
public sealed class WaveformPlot : FrameworkElement
{
    public static readonly DependencyProperty InputProperty = Register(nameof(Input), typeof(double[]), null, resetView: true);
    public static readonly DependencyProperty OutputProperty = Register(nameof(Output), typeof(double[]), null, resetView: true);
    public static readonly DependencyProperty ReferenceProperty = Register(nameof(Reference), typeof(double[]), null, resetView: true);
    public static readonly DependencyProperty SampleRateProperty = Register(nameof(SampleRate), typeof(int), 48_000, resetView: true);
    public static readonly DependencyProperty SameScaleProperty = Register(nameof(SameScale), typeof(bool), false, resetView: false);

    static DependencyProperty Register(string name, Type type, object? fallback, bool resetView) =>
        DependencyProperty.Register(name, type, typeof(WaveformPlot), new FrameworkPropertyMetadata(fallback,
            FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => ((WaveformPlot)d).OnDataChanged(resetView)));

    public double[]? Input { get => (double[]?)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    public double[]? Output { get => (double[]?)GetValue(OutputProperty); set => SetValue(OutputProperty, value); }
    /// <summary>A/B compare: the output kept as A, drawn in green on the output's scale. Null for none.</summary>
    public double[]? Reference { get => (double[]?)GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }
    public int SampleRate { get => (int)GetValue(SampleRateProperty); set => SetValue(SampleRateProperty, value); }

    /// <summary>False: each trace fills the height. True: both share one volts axis, so gain is visible.</summary>
    public bool SameScale { get => (bool)GetValue(SameScaleProperty); set => SetValue(SameScaleProperty, value); }

    static readonly Brush Background = Frozen(Color.FromRgb(0x16, 0x16, 0x16));
    static readonly Brush InputBrush = Frozen(Color.FromRgb(0x99, 0x99, 0x99));
    static readonly Brush OutputBrush = Frozen(Colors.Orange);
    static readonly Brush LabelBrush = Frozen(Color.FromRgb(0xAA, 0xAA, 0xAA));
    static readonly Pen GridPen = FrozenPen(Color.FromRgb(0x33, 0x33, 0x33), 1);
    static readonly Pen ZeroPen = FrozenPen(Color.FromRgb(0x50, 0x50, 0x50), 1);
    static readonly Pen InputPen = FrozenPen(Color.FromRgb(0x99, 0x99, 0x99), 1);
    static readonly Pen OutputPen = FrozenPen(Colors.Orange, 1.3);
    static readonly Brush ReferenceBrush = Frozen(Color.FromRgb(0x5C, 0xD6, 0x5C));
    static readonly Pen ReferencePen = FrozenPen(Color.FromRgb(0x5C, 0xD6, 0x5C), 1);
    static readonly Typeface Font = new("Segoe UI");

    const double LeftMargin = 52, RightMargin = 52, TopMargin = 18, BottomMargin = 18;

    // Visible window, in seconds.
    double _viewStart, _viewLength;
    Point? _dragFrom;
    double _dragViewStart;
    int? _lastClickTime;   // null: no click waiting for a second one
    Point _lastClickAt;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int GetDoubleClickTime();

    public WaveformPlot()
    {
        ClipToBounds = true;
        Focusable = false;
        Cursor = Cursors.SizeWE;
    }

    double Duration
    {
        get
        {
            int n = Math.Max(Math.Max(Input?.Length ?? 0, Output?.Length ?? 0), Reference?.Length ?? 0);
            return n > 1 ? (n - 1) / (double)SampleRate : 0;
        }
    }

    double _lastDuration = -1;

    /// <summary>New data keeps the zoom if the note is the same length (so reruns compare in place), otherwise shows it all.</summary>
    void OnDataChanged(bool resetView)
    {
        if (!resetView) return;
        double d = Duration;
        if (Math.Abs(d - _lastDuration) > 1e-9 || _viewLength <= 0) ShowAll();
        _lastDuration = d;
    }

    /// <summary>Zooms out to the whole note.</summary>
    public void ShowAll()
    {
        _viewStart = 0;
        _viewLength = Duration;
        InvalidateVisual();
    }

    void ClampView()
    {
        double d = Duration;
        double minLength = Math.Min(d, 200.0 / SampleRate);   // never zoom past ~200 samples across
        _viewLength = Math.Clamp(_viewLength, minLength, d);
        _viewStart = Math.Clamp(_viewStart, 0, Math.Max(0, d - _viewLength));
    }

    Rect PlotArea => new(LeftMargin, TopMargin,
        Math.Max(1, ActualWidth - LeftMargin - RightMargin), Math.Max(1, ActualHeight - TopMargin - BottomMargin));

    double TimeAt(double x) => _viewStart + (x - PlotArea.Left) / PlotArea.Width * _viewLength;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Duration <= 0) return;
        double pivot = TimeAt(e.GetPosition(this).X);
        double factor = e.Delta > 0 ? 0.8 : 1.25;
        double newLength = _viewLength * factor;
        _viewStart = pivot - (pivot - _viewStart) * (newLength / _viewLength);
        _viewLength = newLength;
        ClampView();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        // Double-click is timed here rather than read from e.ClickCount, which did not reach 2
        // in testing (the first click captures the mouse for dragging).
        var at = e.GetPosition(this);
        bool doubleClick = _lastClickTime is { } prev && unchecked(e.Timestamp - prev) is >= 0 and var gap && gap <= GetDoubleClickTime() &&
                           Math.Abs(at.X - _lastClickAt.X) <= SystemParameters.MinimumHorizontalDragDistance &&
                           Math.Abs(at.Y - _lastClickAt.Y) <= SystemParameters.MinimumVerticalDragDistance;
        _lastClickTime = doubleClick ? null : e.Timestamp;   // a third click starts over
        _lastClickAt = at;
        if (doubleClick) { ShowAll(); e.Handled = true; return; }

        _dragFrom = at;
        _dragViewStart = _viewStart;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragFrom is not { } from || !IsMouseCaptured) return;
        double dx = e.GetPosition(this).X - from.X;
        _viewStart = _dragViewStart - dx / PlotArea.Width * _viewLength;
        ClampView();
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _dragFrom = null;
        ReleaseMouseCapture();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        InvalidateVisual();
    }

    /// <summary>Mean (the DC level) and the largest swing away from it.</summary>
    static (double Mean, double Peak) Level(double[]? y)
    {
        if (y is null || y.Length == 0) return (0, 0);
        double mean = y.Average();
        double peak = 0;
        foreach (var v in y) peak = Math.Max(peak, Math.Abs(v - mean));
        return (mean, peak);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Background, null, new Rect(RenderSize));
        var area = PlotArea;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        if (Duration <= 0)
        {
            DrawText(dc, "Nothing to show yet.", LabelBrush, new Point(area.Left + 8, area.Top + 8), dpi);
            return;
        }
        if (_viewLength <= 0) _viewLength = Duration;
        ClampView();

        var (inMean, inPeak) = Level(Input);
        var (outMean, outPeak) = Level(Output);
        var (refMean, refPeak) = Level(Reference);
        bool same = SameScale;
        double outSide = Math.Max(outPeak, refPeak);   // A and B always share a scale, so they compare
        double shared = Math.Max(inPeak, outSide);
        double inScale = Math.Max(1e-12, same ? shared : inPeak);
        double outScale = Math.Max(1e-12, same ? shared : outSide);

        DrawGrid(dc, area, dpi, inScale, outScale, same);

        dc.PushClip(new RectangleGeometry(area));
        DrawTrace(dc, area, Input, inMean, inScale, InputPen);
        DrawTrace(dc, area, Reference, refMean, outScale, ReferencePen);
        DrawTrace(dc, area, Output, outMean, outScale, OutputPen);
        dc.Pop();

        // Legend: each trace's real peak swing, DC removed.
        double x = area.Left + 6;
        if (Input is { Length: > 0 })
            x += DrawText(dc, $"In  {Volts(inPeak)} peak", InputBrush, new Point(x, 1), dpi) + 16;
        if (Output is { Length: > 0 })
        {
            string gain = inPeak > 1e-12 ? $"  ({20 * Math.Log10(outPeak / inPeak):+0.0;-0.0} dB)" : "";
            x += DrawText(dc, $"Out  {Volts(outPeak)} peak{gain}", OutputBrush, new Point(x, 1), dpi) + 16;
        }
        if (Reference is { Length: > 0 })
        {
            string gain = inPeak > 1e-12 ? $"  ({20 * Math.Log10(refPeak / inPeak):+0.0;-0.0} dB)" : "";
            x += DrawText(dc, $"A  {Volts(refPeak)} peak{gain}", ReferenceBrush, new Point(x, 1), dpi);
        }
        var hint = "Wheel: zoom   Drag: pan   Double-click: whole note";
        var ht = Text(hint, LabelBrush, dpi, 10);
        if (area.Right - ht.Width > x + 16) dc.DrawText(ht, new Point(area.Right - ht.Width, 2));   // only if it fits beside the legend
    }

    void DrawGrid(DrawingContext dc, Rect area, double dpi, double inScale, double outScale, bool same)
    {
        // Time: about one tick per 90 px, on a 1-2-5 step.
        double step = NiceStep(_viewLength / Math.Max(2, area.Width / 90));
        bool ms = _viewLength < 2;
        for (double t = Math.Ceiling(_viewStart / step) * step; t <= _viewStart + _viewLength + 1e-12; t += step)
        {
            double x = area.Left + (t - _viewStart) / _viewLength * area.Width;
            dc.DrawLine(GridPen, new Point(x, area.Top), new Point(x, area.Bottom));
            string label = ms ? $"{t * 1000:0.###} ms" : $"{t:0.###} s";
            var ft = Text(label, LabelBrush, dpi, 10);
            dc.DrawText(ft, new Point(x - ft.Width / 2, area.Bottom + 2));
        }

        // Volts: the zero line and ±half and ±full of the trace's peak (DC removed).
        foreach (var f in new[] { -0.9, -0.45, 0, 0.45, 0.9 })
        {
            double y = area.Top + area.Height / 2 - f * area.Height / 2;
            dc.DrawLine(f == 0 ? ZeroPen : GridPen, new Point(area.Left, y), new Point(area.Right, y));
            var left = Text(Volts(f / 0.9 * inScale), same ? LabelBrush : InputBrush, dpi, 10);
            dc.DrawText(left, new Point(area.Left - left.Width - 4, y - left.Height / 2));
            if (!same && (Output is { Length: > 0 } || Reference is { Length: > 0 }))
            {
                var right = Text(Volts(f / 0.9 * outScale), OutputBrush, dpi, 10);
                dc.DrawText(right, new Point(area.Right + 4, y - right.Height / 2));
            }
        }
    }

    /// <summary>One vertical min-to-max line per pixel column, joined into one path.</summary>
    void DrawTrace(DrawingContext dc, Rect area, double[]? y, double mean, double scale, Pen pen)
    {
        if (y is null || y.Length < 2) return;
        int sr = SampleRate;
        int first = Math.Max(0, (int)Math.Floor(_viewStart * sr));
        int last = Math.Min(y.Length - 1, (int)Math.Ceiling((_viewStart + _viewLength) * sr));
        if (last <= first) return;

        double YOf(double v) => area.Top + area.Height / 2 - (v - mean) / scale * 0.9 * area.Height / 2;
        double XOf(int i) => area.Left + (i / (double)sr - _viewStart) / _viewLength * area.Width;

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            int columns = (int)Math.Ceiling(area.Width);
            double samplesPerColumn = (last - first) / (double)columns;
            if (samplesPerColumn <= 2)
            {
                // Zoomed in: draw the samples themselves.
                ctx.BeginFigure(new Point(XOf(first), YOf(y[first])), false, false);
                for (int i = first + 1; i <= last; i++) ctx.LineTo(new Point(XOf(i), YOf(y[i])), true, false);
            }
            else
            {
                bool started = false;
                for (int c = 0; c < columns; c++)
                {
                    int a = first + (int)(c * samplesPerColumn);
                    int b = Math.Min(last, first + (int)((c + 1) * samplesPerColumn));
                    double lo = double.MaxValue, hi = double.MinValue;
                    for (int i = a; i <= b; i++) { lo = Math.Min(lo, y[i]); hi = Math.Max(hi, y[i]); }
                    double x = area.Left + c + 0.5;
                    if (!started) { ctx.BeginFigure(new Point(x, YOf(hi)), false, false); started = true; }
                    else ctx.LineTo(new Point(x, YOf(hi)), true, false);
                    ctx.LineTo(new Point(x, YOf(lo)), true, false);
                }
            }
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }

    static double NiceStep(double raw)
    {
        if (raw <= 0 || !double.IsFinite(raw)) return 1;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double n = raw / mag;
        return (n < 1.5 ? 1 : n < 3.5 ? 2 : n < 7.5 ? 5 : 10) * mag;
    }

    static string Volts(double v)
    {
        double a = Math.Abs(v);
        if (a < 1e-9) return "0";
        return a < 1 ? $"{v * 1000:0.##} mV" : $"{v:0.##} V";
    }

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
