using PedalCircuit.Core;

namespace PedalCircuit.Tests;

/// <summary>The Core pieces the canvas relies on: rotation, naming, removing parts, the parts palette.</summary>
public class CanvasModelTests
{
    [Theory]
    [InlineData(0, 2, 1)]
    [InlineData(90, -1, 2)]
    [InlineData(180, -2, -1)]
    [InlineData(270, 1, -2)]
    public void Rotation_turns_points_clockwise_on_screen(int degrees, int x, int y) =>
        Assert.Equal(new GridPoint(x, y), new GridPoint(2, 1).Rotate(degrees));

    [Fact]
    public void Pin_location_follows_position_and_rotation()
    {
        var r = new Resistor("R1", 1e3) { Position = new(10, 5) };
        Assert.Equal(new GridPoint(8, 5), r.PinLocation(r.A));
        Assert.Equal(new GridPoint(12, 5), r.PinLocation(r.B));

        r.RotateClockwise();
        Assert.Equal(90, r.Rotation);
        Assert.Equal(new GridPoint(10, 3), r.PinLocation(r.A));
        Assert.Equal(new GridPoint(10, 7), r.PinLocation(r.B));
    }

    [Fact]
    public void Four_quarter_turns_come_back_to_zero()
    {
        var q = new NpnTransistor("Q1");
        for (int i = 0; i < 4; i++) q.RotateClockwise();
        Assert.Equal(0, q.Rotation);
    }

    [Fact]
    public void Pin_offset_rejects_another_parts_pin()
    {
        var r1 = new Resistor("R1", 1e3);
        var r2 = new Resistor("R2", 1e3);
        Assert.Throws<ArgumentException>(() => r1.PinOffset(r2.A));
    }

    [Fact]
    public void Next_ref_des_fills_the_first_gap()
    {
        var c = new Circuit();
        Assert.Equal("R1", c.NextRefDes("R"));
        c.Add(new Resistor("R1", 1e3));
        c.Add(new Resistor("R3", 1e3));
        Assert.Equal("R2", c.NextRefDes("R"));
        Assert.Equal("C1", c.NextRefDes("C"));
    }

    [Fact]
    public void Removing_a_part_removes_its_wires_and_marks()
    {
        var c = DemoCircuits.RcLowPass();
        var r1 = c.Components.Single(p => p.RefDes == "R1");

        var removed = c.Remove(r1);

        Assert.DoesNotContain(r1, c.Components);
        Assert.Single(removed);
        Assert.Single(c.Wires);                      // C1 to ground is left
        Assert.Null(c.InputPin);
        Assert.Null(c.OutputPin);
    }

    [Fact]
    public void Disconnect_removes_one_wire()
    {
        var c = DemoCircuits.RcLowPass();
        var wire = c.Wires[0];
        Assert.True(c.Disconnect(wire));
        Assert.False(c.Disconnect(wire));
        Assert.Single(c.Wires);
    }

    [Fact]
    public void Every_palette_part_is_valid_and_named_in_order()
    {
        var c = new Circuit();
        foreach (var kind in PartCatalog.All)
        {
            var part = kind.AddTo(c, new GridPoint(3, 4));
            Assert.Empty(part.Validate());
            Assert.Equal(new GridPoint(3, 4), part.Position);
        }

        Assert.Equal(["R1", "C1", "L1", "RV1", "D1", "Q1", "Q2", "Q3", "Q4", "U1", "DLY1", "LFO1", "BAT1", "GND1"], c.Components.Select(p => p.RefDes));
    }

    [Fact]
    public void Demo_layouts_put_no_two_parts_on_the_same_spot()
    {
        foreach (var circuit in new[] { DemoCircuits.RcLowPass(), DemoCircuits.TransistorBoost(), DemoCircuits.OpAmpDistortion(), DemoCircuits.Chorus() })
        {
            var spots = circuit.Components.Select(p => p.Position).ToList();
            Assert.Equal(spots.Count, spots.Distinct().Count());
        }
    }
}
