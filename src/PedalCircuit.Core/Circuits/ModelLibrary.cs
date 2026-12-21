using System.Text.Json;
using System.Text.Json.Serialization;

namespace PedalCircuit.Core;

public enum ModelKind { Diode, Npn, Pnp, Njf, OpAmp, Pjf }

/// <summary>
/// A part number users pick and the SPICE text the deck needs for it: a .model line for a
/// diode or transistor, or a .subckt block for an op-amp. <see cref="Source"/> says where the
/// numbers came from and <see cref="License"/> on what terms they can be shipped.
/// </summary>
public sealed record ModelDef(
    string PartNumber, ModelKind Kind, string Parameters,
    IReadOnlyList<string>? Subcircuit = null, string Description = "",
    string Source = "", string License = "")
{
    /// <summary>
    /// The name used in the deck. It starts with a letter (part numbers often start with a digit)
    /// and has only letters, digits and underscores, so "Red LED" becomes DRed_LED.
    /// </summary>
    public string SpiceName => Prefix + new string(PartNumber.Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : '_').ToArray());

    string Prefix => Kind switch
    {
        ModelKind.Diode => "D",
        ModelKind.Njf or ModelKind.Pjf => "J",
        ModelKind.OpAmp => "OA_",
        _ => "Q",
    };

    string SpiceType => Kind switch
    {
        ModelKind.Diode => "D",
        ModelKind.Npn => "NPN",
        ModelKind.Pnp => "PNP",
        ModelKind.Pjf => "PJF",
        _ => "NJF",
    };

    /// <summary>The .model line. Op-amps have a subcircuit instead: see <see cref="ModelLines"/>.</summary>
    public string ModelLine => Kind == ModelKind.OpAmp
        ? throw new InvalidOperationException($"{PartNumber} is an op-amp: it has a subcircuit, not a .model line.")
        : $".model {SpiceName} {SpiceType}({Parameters})";

    /// <summary>
    /// Every deck line this part number needs. An op-amp's subcircuit pins are, in order:
    /// non-inverting input, inverting input, positive supply, negative supply, output.
    /// </summary>
    public IEnumerable<string> ModelLines => Kind == ModelKind.OpAmp
        ? [$".subckt {SpiceName} 1 2 3 4 5", .. Subcircuit ?? [], ".ends"]
        : [ModelLine];
}

/// <summary>
/// The parts the app knows by part number. Each one is a JSON file in the <c>library</c> folder
/// next to the app, so adding a part number means adding a file, with no code change.
/// </summary>
public static class ModelLibrary
{
    /// <summary>The folder name, under the app's own folder.</summary>
    public const string FolderName = "library";

    static readonly Lazy<Dictionary<string, ModelDef>> Models = new(() => LoadFolder(DefaultFolder));

    public static string DefaultFolder => Path.Combine(AppContext.BaseDirectory, FolderName);

    public static IReadOnlyCollection<ModelDef> All => Models.Value.Values;

    public static IEnumerable<ModelDef> OfKind(ModelKind kind) => Models.Value.Values.Where(m => m.Kind == kind);

    public static bool TryGet(string partNumber, out ModelDef model) =>
        Models.Value.TryGetValue(partNumber, out model!);

    public static ModelDef Get(string partNumber) =>
        TryGet(partNumber, out var m) ? m : throw new KeyNotFoundException($"No model named '{partNumber}' in the library.");

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    sealed record ModelFile(
        string? PartNumber, ModelKind? Kind, string? Description, string? Model, List<string>? Subcircuit,
        string? Source, string? License);

    /// <summary>Reads every *.json file in a folder. A file that can't be used stops the load and says which file and why.</summary>
    public static Dictionary<string, ModelDef> LoadFolder(string folder)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException($"The part library folder is missing: {folder}");

        var models = new Dictionary<string, ModelDef>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            var def = Parse(File.ReadAllText(path), Path.GetFileName(path));
            if (!models.TryAdd(def.PartNumber, def))
                throw new InvalidDataException($"{Path.GetFileName(path)}: part number {def.PartNumber} is already in another file.");
        }
        return models;
    }

    /// <summary>Reads one part file. <paramref name="fileName"/> is only for the error message.</summary>
    public static ModelDef Parse(string json, string fileName)
    {
        ModelFile? f;
        try { f = JsonSerializer.Deserialize<ModelFile>(json, Json); }
        catch (JsonException ex) { throw new InvalidDataException($"{fileName}: {ex.Message}", ex); }

        if (f is null || string.IsNullOrWhiteSpace(f.PartNumber))
            throw new InvalidDataException($"{fileName}: needs a \"partNumber\".");
        if (f.Kind is not { } kind)
            throw new InvalidDataException($"{fileName}: needs a \"kind\": Diode, Npn, Pnp, Njf, Pjf or OpAmp.");

        if (kind == ModelKind.OpAmp)
        {
            if (f.Subcircuit is not { Count: > 0 })
                throw new InvalidDataException($"{fileName}: an op-amp needs \"subcircuit\" lines.");
            return new ModelDef(f.PartNumber.Trim(), kind, "", f.Subcircuit, f.Description ?? "",
                f.Source?.Trim() ?? "", f.License?.Trim() ?? "");
        }

        if (string.IsNullOrWhiteSpace(f.Model))
            throw new InvalidDataException($"{fileName}: needs \"model\" parameters, such as \"IS=1f BF=200\".");
        return new ModelDef(f.PartNumber.Trim(), kind, f.Model.Trim(), null, f.Description ?? "",
            f.Source?.Trim() ?? "", f.License?.Trim() ?? "");
    }
}
