using System.Globalization;
using PedalCircuit.Core;

namespace PedalCircuit.App.ViewModels;

/// <summary>One transistor in the Bias check tab.</summary>
public sealed class BiasRowViewModel(TransistorBias bias)
{
    public TransistorBias Bias { get; } = bias;

    public BiasState State => Bias.State;

    public string Heading => $"{Bias.Transistor.RefDes} ({Bias.Transistor.PartNumber}): " + State switch
    {
        BiasState.Ok => "OK",
        BiasState.CutOff => "cut off",
        BiasState.Saturated => "saturated",
        _ => "not checked",
    };

    public string Numbers => State == BiasState.Unknown
        ? ""
        : $"Vb {V(Bias.Vb)}   Vc {V(Bias.Vc)}   Ve {V(Bias.Ve)}   Vbe {V(Bias.Vbe)}   Vce {V(Bias.Vce)}";

    public string Summary => Bias.Summary;
    public string Hint => Bias.Hint;

    static string V(double v) => v.ToString("0.00", CultureInfo.InvariantCulture) + " V";
}
