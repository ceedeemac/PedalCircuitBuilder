using System.Globalization;

namespace PedalCircuit.Core;

/// <summary>
/// Reads and writes component values with engineering suffixes: 4.7k, 4k7, 100n, 2.2uF, 1M.
/// </summary>
/// <remarks>
/// SPICE itself reads "M" as milli, which surprises everyone who writes 1M for a pot.
/// Here "M" means mega and "m" means milli, and <see cref="Format"/> always writes mega
/// as "Meg", so the deck is never ambiguous.
/// </remarks>
public static class SpiceValue
{
    static readonly (string Suffix, double Scale)[] Multipliers =
    [
        // Longest first, so "meg" wins over "m".
        ("meg", 1e6), ("Meg", 1e6), ("MEG", 1e6),
        ("T", 1e12), ("t", 1e12),
        ("G", 1e9), ("g", 1e9),
        ("M", 1e6),
        ("k", 1e3), ("K", 1e3),
        ("R", 1), ("r", 1),          // 4R7 = 4.7 ohms, 100R = 100 ohms
        ("m", 1e-3),
        ("u", 1e-6), ("U", 1e-6), ("µ", 1e-6), ("μ", 1e-6),
        ("n", 1e-9), ("N", 1e-9),
        ("p", 1e-12), ("P", 1e-12),
        ("f", 1e-15),                // lower case only: "F" is farads
    ];

    static readonly string[] Units = ["ohms", "ohm", "Ω", "F", "H", "V", "A", "s", "Hz"];

    static readonly (double Scale, string Suffix)[] FormatGroups =
    [
        (1e12, "T"), (1e9, "G"), (1e6, "Meg"), (1e3, "k"), (1, ""),
        (1e-3, "m"), (1e-6, "u"), (1e-9, "n"), (1e-12, "p"), (1e-15, "f"),
    ];

    /// <summary>Parses a value such as "4.7k", "4k7", "100nF" or "1M". Throws <see cref="FormatException"/> if it can't.</summary>
    public static double Parse(string text) =>
        TryParse(text, out var value) ? value : throw new FormatException($"'{text}' is not a value like 4.7k, 100n or 1M.");

    public static bool TryParse(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();

        // Leading number: digits, optional point, optional exponent.
        int i = 0;
        if (i < s.Length && s[i] is '+' or '-') i++;
        int digitsStart = i;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        if (i < s.Length && s[i] == '.') { i++; while (i < s.Length && char.IsAsciiDigit(s[i])) i++; }
        if (i == digitsStart || (i == digitsStart + 1 && s[digitsStart] == '.')) return false;
        if (i < s.Length && s[i] is 'e' or 'E')
        {
            int j = i + 1;
            if (j < s.Length && s[j] is '+' or '-') j++;
            int expStart = j;
            while (j < s.Length && char.IsAsciiDigit(s[j])) j++;
            if (j > expStart) i = j;     // otherwise the "e" wasn't an exponent
        }
        var number = s[..i];
        var rest = s[i..];

        double scale = 1;
        var multiplier = Multipliers.FirstOrDefault(m => rest.StartsWith(m.Suffix, StringComparison.Ordinal));
        if (multiplier.Suffix is not null)
        {
            scale = multiplier.Scale;
            rest = rest[multiplier.Suffix.Length..];

            // "4k7" style: digits after the multiplier are the decimals.
            int k = 0;
            while (k < rest.Length && char.IsAsciiDigit(rest[k])) k++;
            if (k > 0)
            {
                if (number.Contains('.') || number.Contains('e') || number.Contains('E')) return false;
                number = $"{number}.{rest[..k]}";
                rest = rest[k..];
            }
        }

        if (rest.Length > 0 && !Units.Any(u => rest.Equals(u, StringComparison.OrdinalIgnoreCase)))
            return false;

        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var mantissa)) return false;
        value = mantissa * scale;
        return double.IsFinite(value);
    }

    /// <summary>Writes a value the way SPICE reads it: 4700 → "4.7k", 1e-7 → "100n", 1e6 → "1Meg".</summary>
    public static string Format(double value)
    {
        if (value == 0) return "0";
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value), value, "Value must be finite.");

        double abs = Math.Abs(value);
        var (scale, suffix) = FormatGroups.FirstOrDefault(g => abs >= g.Scale * (1 - 1e-9));
        if (suffix is null) (scale, suffix) = FormatGroups[^1];   // below a femto: keep the smallest suffix

        double mantissa = Math.Round(value / scale, 6);
        return mantissa.ToString("0.######", CultureInfo.InvariantCulture) + suffix;
    }
}
