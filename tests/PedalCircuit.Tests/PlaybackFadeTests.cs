using PedalCircuit.Core;

namespace PedalCircuit.Tests;

public class PlaybackFadeTests
{
    [Fact]
    public void Fades_start_and_end_at_silence_and_leave_the_middle_alone()
    {
        var buf = Enumerable.Repeat(1f, 48_000).ToArray();
        PlaybackFade.Apply(buf, 48_000);

        Assert.Equal(0f, buf[0]);
        Assert.True(buf[^1] < 0.001f);
        Assert.True(buf[120] is > 0.1f and < 0.9f);     // partway through the 5 ms fade-in
        Assert.Equal(1f, buf[240]);                      // fade-in done
        Assert.Equal(1f, buf[24_000]);
        Assert.Equal(1f, buf[^481]);                     // fade-out not started yet
        Assert.True(buf[^240] < 1f);                     // partway through the 10 ms fade-out
    }

    [Fact]
    public void Fades_fit_a_very_short_sound()
    {
        var buf = Enumerable.Repeat(1f, 100).ToArray();
        PlaybackFade.Apply(buf, 48_000);
        Assert.Equal(0f, buf[0]);
        Assert.All(buf, v => Assert.InRange(v, 0f, 1f));
    }
}
