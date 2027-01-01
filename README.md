# The Pedal Circuit Builder

Draw a guitar pedal circuit, simulate it with ngspice, and hear the result.

Drag parts onto a canvas, wire them up, pick a note or a chord, and press **Run**. Change a
resistor, run it again, and hear the difference. It's a Windows desktop app (64-bit only),
written in C# and WPF on .NET 10.

## Get started

You need Windows and Visual Studio 2026 with the **.NET desktop development** workload.
ngspice is included, so there is nothing else to install.

1. Clone the repository:

   ```powershell
   git clone https://github.com/ceedeemac/PedalCircuitBuilder.git
   ```

2. Open `PedalCircuitBuilder.slnx` in Visual Studio.
3. Right-click **PedalCircuit.App** and choose *Set as Startup Project*.
4. Press F5. The app opens with a transistor boost on the canvas.
5. Press **Run**, then **Play Output**. **Play Input** plays the note without the pedal.

Three more circuits are in the demo list: an op-amp distortion with a Drive knob (RV1), a chorus
with a DEPTH knob, and an RC low-pass filter.

## Draw a circuit

| To do this | Do this |
|---|---|
| Add a part | Click it in the palette, or drag it onto the canvas |
| Wire two pins | Drag from one pin to the other |
| Mark the input or output | Right-click a pin |
| Rotate or remove the selected parts | R, Delete |
| Delete a wire | Alt+click it |
| Bend a wire | Double-click it, then drag the bend. Double-click the bend to remove it |
| Move a part's label | Drag it. Double-click it to put it back |
| Tidy up the drawing | Press **Arrange**. The circuit stays the same, and Undo brings the old drawing back |
| Undo, redo | Ctrl+Z, Ctrl+Y |
| New, open, save | Ctrl+N, Ctrl+O, Ctrl+S |

Every circuit needs a ground, an input and an output. Select a part to change its name, value or
part number in the Properties panel. Resistors, capacitors, inductors, pots, delays and LFOs also
have a slider that steps through standard E12 values.

If something is wired wrong, Run explains the problem in plain words and turns the parts
involved red.

Designs are saved as `.pedal` files, which hold the circuit and the input note as readable JSON.

## Choose what goes in

The **Input Signals** panel sets the note: 1 to 10 partials, each with a frequency, amplitude,
decay, phase and delay, and a note length of up to 10 seconds. Fill it in by hand or start from:

- **Test signal:** a low E string, an A string, an E5 power chord, or a steady 440 Hz tone for
  measuring gain and clipping.
- **Chord:** a strummed guitar chord. Pick the root, type and fingering, open or barre.

## Listen and measure

- **Waveform** shows the input in grey and the output in orange. The mouse wheel zooms, dragging
  pans, and a double-click shows the whole note.
- **Spectrum** shows both from 20 Hz to 20 kHz, so you can see the harmonics a circuit adds.
- **Keep as A** holds on to a result, drawn in green, to compare with the next one.
- **Auto-run** simulates shortly after each change, and **Play after run** plays each result.
- **Match loudness** plays every sound at the same peak level, so quiet circuits are easy to hear.
  Untick it to hear real volume differences, such as a boost or a volume knob. Turn your speakers
  back down before you tick it again. With Auto-run and Play after run both on, ticking or unticking
  it replays the last output right away.
- **Show DC bias** puts each node's DC voltage on the canvas.
- **Bias check** flags an NPN or PNP transistor that is cut off or saturated, and suggests a fix.
- The box with the SPICE deck, log and bias check has a **Minimize** button, which gives the plot more
  room. While it's minimized, its button turns red if a run finds a problem. Click it to read about it.
- **Save WAV** exports the output, at the level you hear.

## Parts

The palette has resistors, capacitors, inductors, potentiometers, diodes and LEDs, NPN and PNP
transistors, N- and P-channel JFETs, op-amps, a delay, an LFO, a 9 V battery and ground.

The built-in part numbers are:

- **Diodes and LEDs:** 1N4148, 1N914, 1N34A, and red, yellow, green and blue LEDs
- **Transistors:** 2N2222, 2N3904, 2N5088, BC548C and MPSA18 (NPN), and 2N3906 (PNP)
- **JFETs:** J201 (N-channel) and 2N5460 (P-channel)
- **Op-amps:** TL072, JRC4558, NE5532 and LM741

An op-amp part is a single amplifier. Wire its V+ and V- pins to the battery and ground.

Each part number is a JSON file in `src/PedalCircuit.Core/Library` that records where its numbers
came from and on what terms. The Properties panel shows both.

### Delay and LFO

These two make echo, chorus, flanger and vibrato. They are ideal parts, not models of a real chip,
so they need no battery and add no noise or dullness.

- **Delay** repeats at OUT what went into IN. Its value is the time in seconds, from `0.5m` (half a
  millisecond) to `2`. Each volt on MOD makes the time 10% longer, and each volt below ground 10%
  shorter. MOD can be left unwired.
- **LFO** is a slow sine wave that swings 3 V each way. Its value is the rate in hertz, from 0.05 to
  20. Wire it to a delay's MOD pin through a pot, and the pot is a depth knob.

Load the chorus from the demo list to see them wired up. Use a note of 2 seconds or longer, so you
can hear the sweep.

### Import your own

**Import SPICE models...** adds part numbers from a vendor's `.lib`, `.mod` or `.cir` file, or
from pasted text. It reads diodes, NPN and PNP transistors, JFETs, and op-amp subcircuits. For an
op-amp, you confirm which pin is which.

Each model is tried in ngspice, and the ones that run are saved in
`Documents\Pedal Circuit Builder\Parts`. They stay on your computer, so anyone who opens a design
that uses one needs to import it too.

### Reusable blocks

A block is a group of parts, such as a tone stack or a clipping stage, that you can use like a
single part. Select the parts and press **Save as block...** (Ctrl+B). The block appears in the
palette, and any pots inside it show up as knobs in the Properties panel. **Unpack into parts**
opens it up again.

Blocks are saved in `Documents\Pedal Circuit Builder\Blocks`. A design keeps its own copy of the
blocks it uses, so it opens on any computer.

## Ask an AI for a pedal

Connect Claude Desktop, and you can type "Build me a fuzz with volume and tone knobs". It picks the
parts, simulates the circuit, fixes its mistakes, and puts the result on your canvas. You need the
[Claude Desktop](https://claude.com/download) app for Windows, signed in to your account.

1. In Visual Studio, choose *Build > Build Solution*.
2. Start the Pedal Circuit Builder once, so the helper can find it later.
3. In Claude Desktop, open *Settings > Extensions*. Drag in `PedalCircuitBuilder.mcpb` from
   `src\PedalCircuit.Mcp\bin\x64\Debug\net10.0`, then choose *Install*.
4. Start a new chat and ask for a pedal. Claude may ask before it uses each tool.

The circuit arrives as a new, unsaved design, so it never overwrites your files. **Undo** brings
back what was on the canvas. Claude works from measurements and can't hear the result, so the tone
is yours to judge. It can't see changes you make on the canvas yet.

It can build boosts, fuzzes, overdrives, distortions, filters, tone controls, echoes, choruses,
flangers and vibratos. Reverb needs parts the library doesn't have. The circuits it works on are sent to Anthropic as part
of your chat, and each request uses some of your Claude allowance.

After you update the Pedal Circuit Builder, build it and install the new `.mcpb` file again.

## For developers

| Project | What it holds |
|---|---|
| `src/PedalCircuit.Core` | Circuits, the netlister, file formats, the part library, signals and analysis. No UI, no native code. |
| `src/PedalCircuit.Spice` | The wrapper around `ngspice.dll`. |
| `src/PedalCircuit.Audio` | Playback and WAV export, using NAudio. |
| `src/PedalCircuit.Mcp` | The helper that Claude Desktop runs, and its `.mcpb` package. |
| `src/PedalCircuit.App` | The WPF app, with a Nodify canvas. |
| `tests/PedalCircuit.Tests` | xUnit tests, including real ngspice runs. |

Run the tests with *Test > Run All Tests* in Visual Studio, or from this folder:

```powershell
dotnet test PedalCircuitBuilder.slnx
```

[CLAUDE.md](CLAUDE.md) covers how a run works, the design decisions, how to add parts, and the
Git workflow.

## What's next

Next, the AI will be able to read what is on the canvas, so you can ask for changes such as "less
harsh" after editing a circuit yourself. After that come other AI apps.

## Third-party software

- **ngspice 47** (BSD-3-Clause) is in `lib/ngspice`. It is the official shared-library build
  (`ngspice-47_dll_64.7z` from SourceForge), plus `sndfile.dll` and `samplerate.dll` from the full
  Windows build, which `ngspice.dll` needs at load time.
- **libsndfile** (LGPL-2.1) and **libsamplerate** (BSD-2-Clause) are used unmodified, as separate
  DLLs.
- **chords-db** (MIT) supplies the chord fingerings. Its license is in
  `src/PedalCircuit.Core/Chords/LICENSE-chords-db.txt`.
- **Nodify**, **NAudio**, **CommunityToolkit.Mvvm** and **Math.NET Numerics** (all MIT) are
  restored from NuGet.
- The **MCP C# SDK** (Apache-2.0) connects the helper to AI apps. It is restored from NuGet too.
