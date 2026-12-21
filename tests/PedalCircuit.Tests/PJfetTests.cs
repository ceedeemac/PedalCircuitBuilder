using PedalCircuit.Core;

namespace PedalCircuit.Tests;

/// <summary>The P-channel JFET kind (2N5460).</summary>
public class PJfetTests
{
    [Fact]
    public void A_p_channel_jfet_writes_a_j_line_and_a_pjf_model()
    {
        var j = new PJfet("Q1");
        Assert.Equal("2N5460", j.PartNumber);
        Assert.Empty(j.Validate());
        Assert.Equal("JQ1 d g s J2N5460", j.ToSpiceLines(p => p.Name.ToLowerInvariant()).Single());
        Assert.StartsWith(".model J2N5460 PJF(", ModelLibrary.Get("2N5460").ModelLine);
    }

    [Fact]
    public void An_n_channel_part_number_on_a_p_channel_jfet_is_flagged()
    {
        var error = Assert.Single(new PJfet("Q1", "J201").Validate());
        Assert.Contains("P-channel JFET", error);
    }

    [Fact]
    public void A_p_channel_jfet_survives_save_and_open()
    {
        var c = new Circuit();
        c.Add(new PJfet("Q1", "2N5460"));
        var back = DesignFile.FromJson(DesignFile.ToJson(c, new Signal([new FreqDef(440, 0.1, 0)], 0.1)));
        var j = Assert.IsType<PJfet>(Assert.Single(back.Circuit.Components));
        Assert.Equal("2N5460", j.PartNumber);
    }
}
