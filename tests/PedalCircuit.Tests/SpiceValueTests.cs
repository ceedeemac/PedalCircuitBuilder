using PedalCircuit.Core;

namespace PedalCircuit.Tests;

public class SpiceValueTests
{
    [Theory]
    [InlineData("4.7k", 4700)]
    [InlineData("4k7", 4700)]
    [InlineData("4K7", 4700)]
    [InlineData("100n", 100e-9)]
    [InlineData("100nF", 100e-9)]
    [InlineData("100nf", 100e-9)]
    [InlineData("2.2u", 2.2e-6)]
    [InlineData("2u2", 2.2e-6)]
    [InlineData("2.2µF", 2.2e-6)]
    [InlineData("1M", 1e6)]          // mega, not SPICE's milli
    [InlineData("1Meg", 1e6)]
    [InlineData("1meg", 1e6)]
    [InlineData("10m", 10e-3)]
    [InlineData("4R7", 4.7)]
    [InlineData("100R", 100)]
    [InlineData("680", 680)]
    [InlineData("10kohm", 10e3)]
    [InlineData("10kΩ", 10e3)]
    [InlineData("1f", 1e-15)]        // lower-case f is femto
    [InlineData("1F", 1)]            // upper-case F is farads
    [InlineData("1e3", 1000)]
    [InlineData("  47p  ", 47e-12)]
    [InlineData("-9", -9)]
    public void Parses_engineering_values(string text, double expected)
    {
        Assert.Equal(expected, SpiceValue.Parse(text), Math.Abs(expected) * 1e-12 + 1e-30);
    }

    [Theory]
    [InlineData("")]
    [InlineData("k")]
    [InlineData("4.7x")]
    [InlineData("4.7k7")]
    [InlineData("1e")]
    [InlineData("abc")]
    [InlineData(null)]
    public void Rejects_nonsense(string? text)
    {
        Assert.False(SpiceValue.TryParse(text, out _));
    }

    [Theory]
    [InlineData(4700, "4.7k")]
    [InlineData(100e-9, "100n")]
    [InlineData(1e-6, "1u")]
    [InlineData(2.2e-6, "2.2u")]
    [InlineData(1e6, "1Meg")]
    [InlineData(390e3, "390k")]
    [InlineData(680, "680")]
    [InlineData(9, "9")]
    [InlineData(0, "0")]
    [InlineData(1e-3, "1m")]
    [InlineData(-9, "-9")]
    public void Formats_the_way_spice_reads(double value, string expected)
    {
        Assert.Equal(expected, SpiceValue.Format(value));
    }

    [Theory]
    [InlineData("4.7k")] [InlineData("100n")] [InlineData("1Meg")] [InlineData("33p")] [InlineData("2.2u")]
    public void Format_and_parse_round_trip(string text)
    {
        Assert.Equal(text, SpiceValue.Format(SpiceValue.Parse(text)));
    }
}
