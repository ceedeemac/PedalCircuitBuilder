using PedalCircuit.Core;

namespace PedalCircuit.Tests;

/// <summary>Every part number says where its model came from and on what terms.</summary>
public class PartSourceTests
{
    [Fact]
    public void Every_library_part_records_its_source_and_license()
    {
        foreach (var m in ModelLibrary.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(m.Source), $"{m.PartNumber} has no \"source\".");
            Assert.False(string.IsNullOrWhiteSpace(m.License), $"{m.PartNumber} has no \"license\".");
        }
    }

    [Fact]
    public void Source_and_license_are_read_from_the_part_file()
    {
        var m = ModelLibrary.Parse(
            """{"partNumber":"X1","kind":"Npn","model":"IS=1f","source":" Datasheet fit ","license":"Project's own"}""", "x.json");
        Assert.Equal("Datasheet fit", m.Source);
        Assert.Equal("Project's own", m.License);
    }

    [Fact]
    public void Source_and_license_are_optional_in_a_part_file()
    {
        var m = ModelLibrary.Parse("""{"partNumber":"X1","kind":"Diode","model":"IS=1n"}""", "x.json");
        Assert.Equal("", m.Source);
        Assert.Equal("", m.License);
    }
}
