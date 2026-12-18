namespace PedalBoard.Core;

/// <summary>
/// One partial of the input note: a decaying sine. Maps 1:1 to SPICE's SIN source.
/// </summary>
public record FreqDef(
    double FrequencyHz,     // e.g. 110.0
    double Amplitude,       // volts peak, e.g. 0.1 for a guitar pickup
    double DecayPerSec,     // SPICE THETA: amplitude * e^(-THETA * t)
    double PhaseDeg = 0,
    double DelaySec = 0);

/// <summary>The input note: 1 to 10 partials and how long to simulate.</summary>
public record Signal(
    IReadOnlyList<FreqDef> Partials,
    double NoteLengthSec = 2.0)
{
    public const int MaxPartials = 10;

    public void Validate()
    {
        if (Partials.Count is < 1 or > MaxPartials)
            throw new ArgumentException($"A signal needs 1 to {MaxPartials} partials, not {Partials.Count}.");
        if (NoteLengthSec <= 0)
            throw new ArgumentException("Note length must be greater than zero.");
    }
}
