namespace PedalBoard.Core;

public enum ModelKind { Diode, Npn, Pnp }

/// <summary>A semiconductor model: the part number users pick and the .model line the deck needs.</summary>
public sealed record ModelDef(string PartNumber, ModelKind Kind, string Parameters)
{
    /// <summary>The name used in the deck. It starts with a letter, since part numbers start with a digit.</summary>
    public string SpiceName => (Kind == ModelKind.Diode ? "D" : "Q") + PartNumber;

    string SpiceType => Kind switch
    {
        ModelKind.Diode => "D",
        ModelKind.Npn => "NPN",
        _ => "PNP",
    };

    public string ModelLine => $".model {SpiceName} {SpiceType}({Parameters})";
}

/// <summary>
/// The semiconductor models the app ships with. Parameters are the commonly published
/// SPICE values for each part. The architecture plan moves these to JSON files later.
/// </summary>
public static class ModelLibrary
{
    static readonly Dictionary<string, ModelDef> Models = new ModelDef[]
    {
        // Silicon switching diodes, the usual clipping pair.
        new("1N4148", ModelKind.Diode, "IS=4.352n N=1.906 RS=0.6458 BV=110 IBV=0.0001 CJO=7.048p VJ=0.869 M=0.03 FC=0.5 TT=3.48n"),
        new("1N914", ModelKind.Diode, "IS=2.52n N=1.752 RS=0.568 BV=75 IBV=100u CJO=4p M=0.4 TT=20n"),
        // Germanium: lower forward drop (about 0.3 V), softer clipping.
        new("1N34A", ModelKind.Diode, "IS=2.6u N=1.3 RS=7 BV=60 IBV=15u CJO=0.8p M=0.33 VJ=0.3 TT=144n"),

        new("2N3904", ModelKind.Npn, "IS=6.734f BF=416.4 VAF=74.03 RB=10 RC=1 CJE=4.493p CJC=3.638p TF=301.2p TR=239.5n"),
        new("2N5088", ModelKind.Npn, "IS=5.911f BF=1122 VAF=62.37 NE=1.394 ISE=5.911f IKF=14.92m BR=1.271 NC=2 RB=10 RC=1.61 CJE=4.973p MJE=0.4146 CJC=4.017p MJC=0.3174 TF=821.7p TR=4.673n"),
        new("2N3906", ModelKind.Pnp, "IS=1.41f BF=180.7 VAF=18.7 NE=1.5 IKF=80m BR=4.977 NC=2 RB=10 RC=2.5 CJE=8.063p MJE=0.3677 CJC=9.728p MJC=0.5776 TF=179.3p TR=33.42n"),
    }.ToDictionary(m => m.PartNumber, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyCollection<ModelDef> All => Models.Values;

    public static IEnumerable<ModelDef> OfKind(ModelKind kind) => Models.Values.Where(m => m.Kind == kind);

    public static bool TryGet(string partNumber, out ModelDef model) =>
        Models.TryGetValue(partNumber, out model!);

    public static ModelDef Get(string partNumber) =>
        TryGet(partNumber, out var m) ? m : throw new KeyNotFoundException($"No model named '{partNumber}' in the library.");
}
