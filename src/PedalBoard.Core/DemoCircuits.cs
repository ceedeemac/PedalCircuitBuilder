namespace PedalBoard.Core;

/// <summary>Hand-written circuits used until the canvas can draw them.</summary>
public static class DemoCircuits
{
    /// <summary>A low E string: fundamental plus two harmonics, 2 seconds.</summary>
    public static Signal LowEString() => new(
    [
        new FreqDef(82.41, 0.10, 1.5),
        new FreqDef(164.8, 0.05, 2.5),
        new FreqDef(247.2, 0.03, 3.5),
    ], NoteLengthSec: 2.0);

    /// <summary>RC low-pass, corner near 340 Hz (4.7k, 100n). Build plan step 2.</summary>
    public static IEnumerable<string> RcLowPass() =>
    [
        "R1 in out 4.7k",
        "C1 out 0 100n",
    ];

    /// <summary>One-transistor boost on a 9 V battery, from the architecture doc.</summary>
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
