namespace PedalCircuit.Tests;

/// <summary>Circuits written as descriptions, the way an AI would write them.</summary>
static class DescribedCircuits
{
    /// <summary>A two-transistor silicon fuzz with feedback bias and FUZZ and VOL knobs.</summary>
    public const string Fuzz = """
        {
          "parts": [
            { "name": "BAT", "kind": "Battery", "value": "9V" },
            { "name": "C1", "kind": "Capacitor", "value": "2.2u" },
            { "name": "Q1", "kind": "NPN", "partNumber": "BC548C" },
            { "name": "Q2", "kind": "NPN", "partNumber": "BC548C" },
            { "name": "R1", "kind": "Resistor", "value": "33k" },
            { "name": "R2", "kind": "Resistor", "value": 470 },
            { "name": "R3", "kind": "Resistor", "value": "8k2" },
            { "name": "RF", "kind": "Resistor", "value": "100k" },
            { "name": "FUZZ", "kind": "Pot", "value": "1k", "turn": 1 },
            { "name": "C2", "kind": "Capacitor", "value": "22u" },
            { "name": "C3", "kind": "Capacitor", "value": "10n" },
            { "name": "VOL", "kind": "Potentiometer", "value": "500k", "turn": 0.8 }
          ],
          "nets": [
            ["C1.2", "Q1.B", "RF.1"], ["Q1.C", "R1.2", "Q2.B"], ["Q2.E", "RF.2", "FUZZ.3"],
            ["FUZZ.W", "C2.1"], ["Q2.C", "R3.2", "C3.1"], ["R3.1", "R2.2"],
            ["R2.1", "R1.1", "BAT.+"], ["C3.2", "VOL.3"]
          ],
          "ground": ["BAT.-", "Q1.E", "FUZZ.1", "C2.2", "VOL.1"],
          "input": "C1.1", "output": "VOL.W"
        }
        """;

    /// <summary>An overdrive with two op-amps, clipping diodes in the feedback loop, and DRIVE, TONE and VOL knobs.</summary>
    public const string Overdrive = """
        {
          "parts": [
            { "name": "BAT", "kind": "Battery" },
            { "name": "C1", "kind": "Capacitor", "value": "47n" },
            { "name": "R1", "kind": "Resistor", "value": "1M" },
            { "name": "RA", "kind": "Resistor", "value": "10k" },
            { "name": "RB", "kind": "Resistor", "value": "10k" },
            { "name": "CV", "kind": "Capacitor", "value": "47u" },
            { "name": "U1", "kind": "op-amp", "partNumber": "JRC4558" },
            { "name": "U2", "kind": "op-amp", "partNumber": "JRC4558" },
            { "name": "R2", "kind": "Resistor", "value": "4.7k" },
            { "name": "C2", "kind": "Capacitor", "value": "47n" },
            { "name": "R3", "kind": "Resistor", "value": "51k" },
            { "name": "DRIVE", "kind": "Pot", "value": "500k", "turn": 0.5 },
            { "name": "C3", "kind": "Capacitor", "value": "51p" },
            { "name": "D1", "kind": "Diode", "partNumber": "1N914" },
            { "name": "D2", "kind": "Diode", "partNumber": "1N914" },
            { "name": "R4", "kind": "Resistor", "value": "1k" },
            { "name": "C4", "kind": "Capacitor", "value": "220n" },
            { "name": "R5", "kind": "Resistor", "value": "10k" },
            { "name": "TONE", "kind": "Pot", "value": "20k", "turn": 0.5 },
            { "name": "R6", "kind": "Resistor", "value": "220" },
            { "name": "C5", "kind": "Capacitor", "value": "220n" },
            { "name": "R7", "kind": "Resistor", "value": "1k" },
            { "name": "C6", "kind": "Capacitor", "value": "1u" },
            { "name": "VOL", "kind": "Pot", "value": "100k", "turn": 0.7 }
          ],
          "nets": [
            ["BAT.+", "RA.1", "U1.V+", "U2.V+"], ["RA.2", "RB.1", "CV.1", "R1.2", "R5.2"],
            ["C1.2", "R1.1", "U1.+"], ["U1.-", "R2.1", "DRIVE.1", "C3.1", "D1.A", "D2.K"], ["R2.2", "C2.1"],
            ["DRIVE.3", "DRIVE.W", "R3.1"], ["R3.2", "C3.2", "D1.K", "D2.A", "U1.OUT", "R4.1"],
            ["R4.2", "C4.1", "R5.1", "U2.+", "TONE.1"], ["TONE.W", "R6.1"], ["R6.2", "C5.1"],
            ["TONE.3", "U2.-", "R7.1"], ["R7.2", "U2.OUT", "C6.1"], ["C6.2", "VOL.3"]
          ],
          "ground": ["BAT.-", "RB.2", "CV.2", "U1.V-", "U2.V-", "C2.2", "C4.2", "C5.2", "VOL.1"],
          "input": "C1.1", "output": "VOL.W"
        }
        """;
}
