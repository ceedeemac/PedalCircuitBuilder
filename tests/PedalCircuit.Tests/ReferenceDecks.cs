namespace PedalCircuit.Tests;

/// <summary>
/// The demo circuits as they were typed by hand before the netlister existed (build plan
/// step 2). Kept as known-good decks to check the netlister's output against.
/// </summary>
public static class ReferenceDecks
{
    public static IEnumerable<string> RcLowPass() =>
    [
        "R1 in out 4.7k",
        "C1 out 0 100n",
    ];

    public static IEnumerable<string> TransistorBoost() =>
    [
        "VBAT vcc 0 DC 9",
        "C1 in b 100n",
        "R1 vcc b 390k",
        "R2 b 0 47k",
        "Q1 c b e Q2N3904",
        "RC vcc c 10k",
        "RE e 0 680",
        "C2 c out 1u",
        "RL out 0 100k",
        ".model Q2N3904 NPN(IS=6.734f BF=416.4 VAF=74.03 RB=10 RC=1 CJE=4.493p CJC=3.638p TF=301.2p TR=239.5n)",
    ];
}
