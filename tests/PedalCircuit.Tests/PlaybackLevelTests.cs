using PedalCircuit.Core;

namespace PedalCircuit.Tests;

public class PlaybackLevelTests
{
    /// <summary>A sine of the given peak on top of a DC offset, over whole cycles.</summary>
    static double[] Sine(double volts, double offset = 0) =>
        Enumerable.Range(0, 4800).Select(i => offset + volts * Math.Sin(2 * Math.PI * i / 48)).ToArray();

    static double PeakOf(float[] sound) => sound.Max(s => Math.Abs((double)s));

    [Theory]
    [InlineData(0.001)]
    [InlineData(0.1)]
    [InlineData(4)]
    public void Matched_sounds_all_peak_at_the_same_level(double volts) =>
        Assert.Equal(0.9, PeakOf(PlaybackLevel.ToSpeakers(Sine(volts, offset: 4.5), matchLoudness: true)), 4);

    [Theory]
    [InlineData(0.1, 0.045)]
    [InlineData(1, 0.45)]
    [InlineData(2, 0.9)]
    public void On_the_fixed_scale_a_sound_plays_in_proportion_to_its_volts(double volts, double expected) =>
        Assert.Equal(expected, PeakOf(PlaybackLevel.ToSpeakers(Sine(volts, offset: 4.5), matchLoudness: false)), 4);

    [Fact]
    public void A_sound_over_the_limit_is_turned_down_without_changing_its_shape()
    {
        var atLimit = PlaybackLevel.ToSpeakers(Sine(2), matchLoudness: false);
        var over = PlaybackLevel.ToSpeakers(Sine(8), matchLoudness: false);
        for (int i = 0; i < over.Length; i++) Assert.Equal(atLimit[i], over[i], 1e-5f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Silence_and_an_empty_sound_stay_silent(bool matchLoudness)
    {
        Assert.Empty(PlaybackLevel.ToSpeakers([], matchLoudness));
        Assert.All(PlaybackLevel.ToSpeakers([4.5, 4.5, 4.5], matchLoudness), s => Assert.Equal(0f, s));
    }

    [Theory]
    [InlineData(0.1, "The output peaks at 100 mV.")]
    [InlineData(1.5, "The output peaks at 1.5 V.")]
    [InlineData(2, "The output peaks at 2 V.")]
    [InlineData(4, "The output peaks at 4 V, over the 2 V limit, so it was turned down by 6 dB.")]
    public void Describe_gives_the_level_and_any_cut(double volts, string expected) =>
        Assert.Equal(expected, PlaybackLevel.Describe("The output", Sine(volts, offset: 4.5)));
}
