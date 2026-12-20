using PedalCircuit.Core;

namespace PedalCircuit.Tests;

/// <summary>The chords-db chord library and the strummed notes it makes.</summary>
public class ChordLibraryTests
{
    [Fact]
    public void Library_loads_twelve_roots_and_thousands_of_fingerings()
    {
        Assert.Equal(["C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"], ChordLibrary.Roots);
        Assert.True(ChordLibrary.AllShapes.Count > 3000);
        Assert.All(ChordLibrary.CommonTypes, t => Assert.Contains(t, ChordLibrary.AllTypes));
    }

    [Fact]
    public void Fret_math_matches_the_notes_the_library_lists_for_every_fingering()
    {
        // Wherever the file lists its notes, they must be exactly the open strings raised by our frets.
        var checkedShapes = ChordLibrary.AllShapes.Where(s => s.FileMidi.Count > 0).ToList();
        Assert.True(checkedShapes.Count > 3000);
        foreach (var shape in checkedShapes)
            Assert.True(ChordLibrary.SoundingMidi(shape).SequenceEqual(shape.FileMidi),
                $"{shape.Root} {shape.Type} {shape.Label}: frets {string.Join(",", shape.Frets)}");
    }

    [Fact]
    public void Open_E_major_is_the_familiar_shape_and_its_pitches()
    {
        var e = Assert.Single(ChordLibrary.Shapes("E", "major", ChordShapeKind.Open));
        Assert.Equal([0, 2, 2, 1, 0, 0], e.Frets);
        Assert.Equal("Open", e.Label);

        var signal = ChordLibrary.ToSignal(e);
        double[] expected = [82.41, 123.47, 164.81, 207.65, 246.94, 329.63];
        Assert.Equal(expected, signal.Partials.Select(p => p.FrequencyHz));
        Assert.Equal([0, 0.01, 0.02, 0.03, 0.04, 0.05], signal.Partials.Select(p => p.DelaySec));
    }

    [Fact]
    public void Muted_strings_are_left_out_and_the_strum_still_steps_10_ms()
    {
        // Open C: x32010, five sounding strings.
        var c = Assert.Single(ChordLibrary.Shapes("C", "major", ChordShapeKind.Open));
        var signal = ChordLibrary.ToSignal(c);
        Assert.Equal(5, signal.Partials.Count);
        Assert.Equal(130.81, signal.Partials[0].FrequencyHz);   // C3 on the A string, 3rd fret
        Assert.Equal([0, 0.01, 0.02, 0.03, 0.04], signal.Partials.Select(p => p.DelaySec));
    }

    [Fact]
    public void Open_shapes_ring_an_open_string_and_barre_shapes_name_their_fret()
    {
        foreach (var s in ChordLibrary.AllShapes.Where(s => s.Kind == ChordShapeKind.Open))
            Assert.Contains(0, s.Frets);

        var fBarres = ChordLibrary.Shapes("F", "major", ChordShapeKind.Barre);
        Assert.NotEmpty(fBarres);
        Assert.Equal("Barre, 1st fret, 6 strings", fBarres[0].Label);
        Assert.Equal("Barre, 1st fret, 4 strings", fBarres[1].Label);
        Assert.Equal("Barre, 5th fret", fBarres[2].Label);
        Assert.Equal(fBarres.Select(s => s.BarreFret).Order(), fBarres.Select(s => s.BarreFret));
    }

    [Fact]
    public void F_and_Bb_have_no_open_major_shape_but_C_D_E_G_A_do()
    {
        foreach (var root in new[] { "C", "D", "E", "G", "A" })
            Assert.True(ChordLibrary.Has(root, "major", ChordShapeKind.Open), root);
        foreach (var root in new[] { "F", "Bb" })
            Assert.False(ChordLibrary.Has(root, "major", ChordShapeKind.Open), root);
    }

    [Fact]
    public void Every_open_and_barre_fingering_is_a_valid_note()
    {
        foreach (var s in ChordLibrary.AllShapes.Where(s => s.Kind != ChordShapeKind.Other))
            Assert.Empty(ChordLibrary.ToSignal(s).Problems());
    }

    [Fact]
    public void Labels_are_unique_within_a_chord()
    {
        foreach (var group in ChordLibrary.AllShapes.GroupBy(s => (s.Root, s.Type)))
            Assert.Equal(group.Count(), group.Select(s => s.Label).Distinct().Count());
    }
}
