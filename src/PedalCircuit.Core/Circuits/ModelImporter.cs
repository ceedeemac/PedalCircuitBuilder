namespace PedalCircuit.Core;

/// <summary>
/// Turns a model found in a SPICE file into a part number of the user's own, saved as a JSON
/// file in the user's part folder in the same format as the built-in library.
/// </summary>
public static class ModelImporter
{
    /// <summary>
    /// The part definition for <paramref name="model"/>. An op-amp needs <paramref name="pinMap"/>:
    /// which of its subcircuit pins is in+, in-, V+, V- and out, as indexes into its pin list.
    /// </summary>
    public static ModelDef ToDefinition(FoundModel model, string partNumber, string description,
        string sourceFile, IReadOnlyList<int>? pinMap = null)
    {
        if (!model.CanImport || model.Kind is not { } kind)
            throw new InvalidOperationException(model.Problem ?? $"{model.Name} can't be imported.");

        var source = $"Imported from {sourceFile} (model {model.Name})";
        const string license = "Imported by you; it stays on this computer and isn't shipped with the app";
        return kind == ModelKind.OpAmp
            ? new ModelDef(partNumber.Trim(), kind, "",
                SpiceModelParser.OpAmpWrapper(model, pinMap ?? SpiceModelParser.GuessOpAmpPins(model.SubcircuitPins)),
                description.Trim(), source, license)
            : new ModelDef(partNumber.Trim(), kind, model.Parameters, null, description.Trim(), source, license);
    }

    /// <summary>
    /// Why this part number can't be used, or null if it can. A part the user imported before
    /// may be replaced; a built-in one may not.
    /// </summary>
    public static string? CheckPartNumber(string partNumber)
    {
        var n = partNumber.Trim();
        if (n.Length == 0) return "Give it a part number.";
        if (ModelLibrary.TryGet(n, out _) && !ModelLibrary.IsUserPart(n))
            return $"{n} is already a built-in part. Pick another part number, such as {n}-imported.";
        return null;
    }

    /// <summary>Writes the part file into <paramref name="folder"/> and returns its path. Reload the library afterwards.</summary>
    public static string Save(ModelDef def, string folder)
    {
        Directory.CreateDirectory(folder);
        var path = ModelLibrary.UserPathFor(folder, def.PartNumber);
        File.WriteAllText(path, ModelLibrary.ToJson(def));
        return path;
    }

    /// <summary>
    /// A small circuit that uses the part, to try it in ngspice before saving: a diode across
    /// the input, a common-emitter or common-source stage, or a gain-of-11 op-amp stage on a 9 V
    /// battery. The output node is "out".
    /// </summary>
    public static IEnumerable<string> TestDeck(ModelDef def)
    {
        var name = def.SpiceName;
        IEnumerable<string> body = def.Kind switch
        {
            ModelKind.Diode => ["R1 in out 10k", $"D1 out 0 {name}"],
            ModelKind.Npn => ["VBAT vcc 0 DC 9", "C1 in b 100n", "R1 vcc b 1Meg", "R2 b 0 100k", $"Q1 out b e {name}", "RC vcc out 10k", "RE e 0 1k"],
            ModelKind.Pnp => ["VBAT vcc 0 DC 9", "C1 in b 100n", "R1 b 0 1Meg", "R2 vcc b 100k", $"Q1 out b e {name}", "RC out 0 10k", "RE vcc e 1k"],
            ModelKind.Njf => ["VBAT vcc 0 DC 9", "C1 in g 100n", "RG g 0 1Meg", $"J1 out g s {name}", "RD vcc out 10k", "RS s 0 1k"],
            ModelKind.Pjf => ["VBAT vcc 0 DC 9", "C1 in g 100n", "RG g vcc 1Meg", $"J1 out g s {name}", "RD out 0 10k", "RS vcc s 1k"],
            _ => ["VBAT vcc 0 DC 9", "RA vcc ref 10k", "RA2 ref 0 10k", "CREF ref 0 10u", "CIN in p 1u", "RB p ref 1Meg",
                  $"XU1 p n vcc 0 out {name}", "RF out n 100k", "RG n g 10k", "CG g 0 100u"],
        };
        return [.. body, .. def.ModelLines];
    }
}
