using PedalCircuit.Core;

namespace PedalCircuit.Tests;

public class DeckWriterTests
{
    [Fact]
    public void Partials_become_stacked_sin_sources()
    {
        var signal = new Signal([new FreqDef(110, 0.10, 3.0), new FreqDef(220, 0.05, 4.5)]);
        var lines = DeckWriter.InputSources(signal).ToArray();

        Assert.Equal("V1 in_1 0 SIN(0 0.1 110 0 3 0)", lines[0]);
        Assert.Equal("V2 in in_1 SIN(0 0.05 220 0 4.5 0)", lines[1]);
    }

    [Fact]
    public void Single_partial_goes_straight_to_in()
    {
        var lines = DeckWriter.InputSources(new Signal([new FreqDef(440, 0.1, 0)])).ToArray();
        Assert.Equal("V1 in 0 SIN(0 0.1 440 0 0 0)", Assert.Single(lines));
    }

    [Fact]
    public void Tran_uses_48k_step_and_note_length()
    {
        var lines = DeckWriter.Analysis(new Signal([new FreqDef(110, 0.1, 0)], 1.5)).ToArray();
        Assert.Equal(".options INTERP", lines[0]);
        Assert.Equal(".tran 2.08333E-05 1.5", lines[1]);
    }

    [Fact]
    public void Too_many_partials_is_rejected()
    {
        var eleven = Enumerable.Range(1, 11).Select(i => new FreqDef(100 * i, 0.01, 0)).ToList();
        Assert.Throws<ArgumentException>(() => DeckWriter.InputSources(new Signal(eleven)).ToList());
    }
}
