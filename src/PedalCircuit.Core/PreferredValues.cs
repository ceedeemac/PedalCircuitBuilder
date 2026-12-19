namespace PedalCircuit.Core;

/// <summary>
/// Standard part values: the E12 series (1.0, 1.2, 1.5 ... 8.2 in every decade), the values
/// resistors and capacitors are actually sold in. The property panel's slider steps through them.
/// </summary>
public static class PreferredValues
{
    public static IReadOnlyList<double> E12 { get; } = [1.0, 1.2, 1.5, 1.8, 2.2, 2.7, 3.3, 3.9, 4.7, 5.6, 6.8, 8.2];

    /// <summary>
    /// Every E12 value from a tenth of <paramref name="value"/> to ten times it, in order, with
    /// <paramref name="value"/> itself included even when it isn't an E12 value (such as 4.3k),
    /// so the slider starts exactly where the part is.
    /// </summary>
    public static IReadOnlyList<double> SweepAround(double value)
    {
        if (!double.IsFinite(value) || value <= 0)
            throw new ArgumentOutOfRangeException(nameof(value), value, "The value must be above zero.");

        double lo = value / 10 * (1 - 1e-9), hi = value * 10 * (1 + 1e-9);
        var list = new List<double>();
        for (int decade = (int)Math.Floor(Math.Log10(lo)); Math.Pow(10, decade) <= hi; decade++)
        {
            double scale = Math.Pow(10, decade);
            foreach (var m in E12)
            {
                double v = Round(m * scale);
                if (v >= lo && v <= hi) list.Add(v);
            }
        }
        if (!list.Any(v => SameValue(v, value))) list.Add(value);
        list.Sort();
        return list;
    }

    /// <summary>The index of <paramref name="value"/> in a sweep list (the nearest entry).</summary>
    public static int IndexOf(IReadOnlyList<double> sweep, double value)
    {
        int best = 0;
        for (int i = 1; i < sweep.Count; i++)
            if (Math.Abs(Math.Log(sweep[i] / value)) < Math.Abs(Math.Log(sweep[best] / value))) best = i;
        return best;
    }

    static bool SameValue(double a, double b) => Math.Abs(a - b) <= 1e-9 * Math.Max(Math.Abs(a), Math.Abs(b));

    // 4.7 * 1e3 is 4699.999...; 3 significant figures is all E12 needs.
    static double Round(double v) => double.Parse(v.ToString("G3", System.Globalization.CultureInfo.InvariantCulture),
        System.Globalization.CultureInfo.InvariantCulture);
}
