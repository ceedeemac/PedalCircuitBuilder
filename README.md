# The Pedal Circuit Builder

Draw a guitar pedal circuit, simulate it with ngspice, and hear the result.
C# / WPF on .NET 10, Windows only, x64.

## Open and run

1. Open `PedalCircuitBuilder.slnx` in Visual Studio 2026.
2. Set **PedalCircuit.App** as the startup project (right-click it, *Set as Startup Project*).
3. Press F5. Pick a demo circuit, press **Run**, then **Play Output**.

Tests: *Test > Run All Tests* in Visual Studio, or `dotnet test` from this folder.

## Projects

| Project | What it holds |
|---|---|
| `src/PedalCircuit.Core` | Domain model (`FreqDef`, `Signal`, parts, `Circuit`), `SignalRules`, `SignalPresets`, `SignalSynth`, `Netlister`, `DeckWriter`, `SpectrumAnalyzer` (MathNet FFT), `BiasCheck`, `DesignFile` (.pedal save and open), `UndoHistory`, `PreferredValues` (E12), the JSON part library in `Library/`, demo circuits, `ISimulator` and `IAudioOutput`. No UI, no native code. |
| `src/PedalCircuit.Spice` | `NgSpiceEngine`: P/Invoke wrapper around `ngspice.dll`. Copies `lib/ngspice` into the build output. |
| `src/PedalCircuit.Audio` | `AudioPlayer` (NAudio playback and WAV export). |
| `src/PedalCircuit.App` | WPF app: Nodify canvas with schematic parts, parts palette, property panel, toolbar, freqDef editor, zoomable waveform plot, deck and log tabs. |
| `tests/PedalCircuit.Tests` | xUnit tests for values, the netlister and the deck writer, plus real ngspice runs. |

## Where the build plan stands

Done: step 1 (set up), step 2 (hello ngspice), step 3 (hear it), step 4 (component
model and netlister), step 5 (canvas), step 6 (full loop), step 7 (analysis) and step 8 (polish). Circuits are parts and wires
(`src/PedalCircuit.Core/Circuits`): `Netlister` turns a `Circuit` into SPICE lines and
reports wiring problems in plain words before ngspice sees them.

The canvas edits a real `Circuit`. Drag parts in from the palette, drag from pin to pin
to wire them, press R to rotate and Delete to remove, Alt+click a wire to delete it, and
right-click a pin to mark it IN or OUT. The property panel edits the selected part's name,
value, part number or pot wiper. Run simulates what's on the canvas, and parts with
problems turn red. Load demo puts a demo circuit on the canvas to edit.

The input note is set in the freqDef editor along the bottom: 1 to 10 partials (frequency,
amplitude, decay, phase, delay), a note length, and test signals such as Low E string and a
440 Hz test tone. The Chord row fills the partials with a strummed guitar chord from chords-db
(MIT): pick a root, type and fingering, open or barre. Bad values turn red with the reason, and
Run waits until they're fixed. Play Input plays the dry note straight away: `SignalSynth`
computes it in C# with SPICE's SIN formula, and a test checks it against ngspice. The waveform plot shows the whole note, input in grey and output in
orange; the mouse wheel zooms, dragging pans and a double-click shows it all again. It says when
the output is out of date with the circuit or the note.

After each run the engine also solves the DC operating point. A Spectrum tab beside the
waveform shows both spectra from 20 Hz to 20 kHz in dB, with a hover readout. "Show DC bias"
puts each net's DC voltage on the canvas (grey when out of date, and in every pin's tooltip).
The bias check flags a transistor that is cut off (Vbe under 0.5 V) or saturated (Vce under
0.3 V): it turns amber, and the Bias check tab says why and what to change.

Step 8 added the rest of the editing loop. New, Open, Save and Save As keep designs in readable
JSON `.pedal` files (parts, wires and their bends, IN and OUT marks, the partials and the note
length); the title shows a * for unsaved changes, and the app asks before losing them. Undo and
redo (Ctrl+Z, Ctrl+Y) cover every edit, including the partials: each step is a snapshot of the
design in the same format as a saved file, and a whole drag is one step. Double-click a wire to
add a bend, drag a bend to move it, double-click it to remove it. Auto-run runs half a second
after each change, and Play after run plays each result. Resistors, capacitors, inductors and
pots get a slider that steps through standard E12 values from a tenth to ten times the value.
Keep as A stores a result as A, drawn in green on both plots, with Play A beside Play Output.

Part numbers live in `src/PedalCircuit.Core/Library`, one JSON file each, copied next to the app as
`library\`: add a file to add a part number. New parts: an N-channel JFET (J201) and an op-amp
(TL072 and JRC4558 as subcircuits, one amplifier per part, with V+ and V- pins to wire to the
battery and ground), plus the 2N2222 and a red LED. The op-amps are Boyle macromodels built from
their datasheet figures (the TL072 from TI's current datasheet, in place of TI's own 1989 model).
They use B sources in place of POLY. The engine now loads ngspice's `spice2poly` and `analog` code models itself at
startup (the shipped `spinit` points at C:/Spice64), so vendor models with POLY sources also run as
published. Each part file also records a `source` (where its numbers came from) and a `license`
(on what terms it can be shipped), and the property panel shows them under the description.
Built-in parts follow one rule: either a vendor file that carries no restrictive notice, or a
model fitted for this project to a datasheet's published figures and checked in ngspice against
them. Added that way: a P-channel JFET kind (2N5460, Fairchild's file), the MPSA18 and BC548C
(a stand-in for the BC109C), the NE5532 and LM741 op-amps, a refitted TL072, and yellow, green
and blue LEDs.

**Import SPICE models...** (under the parts palette) adds part numbers of your own from a vendor's
model file. Open a `.lib`, `.mod` or `.cir` file, or paste its text: `SpiceModelParser` finds every
`.model` (diode, NPN, PNP, N- and P-channel JFET) and `.subckt` in it, handling comments, `+`
continuation lines and LTspice's part-picker parameters. A subcircuit with five or more pins imports
as an op-amp: pick which pin is in+, in-, V+, V- and out (guessed from the pin names), and the
vendor's subcircuit is kept as published, nested in a five-pin wrapper, with spare pins left
unconnected. Import tries each part in a small test circuit in ngspice and saves the ones that run as
JSON files in Documents\Pedal Circuit Builder\Parts, in the same format as the built-in library;
they load alongside it, and **Parts folder** opens that folder. A built-in part number can't be
replaced. Imported parts stay on that computer, so a design that uses one needs it imported to open
elsewhere.

Reusable blocks save a group of parts that do one job, such as a tone stack, a clipping stage or
an input buffer, and put it in the palette under Blocks like a single part. Select the parts and
press **Save as block...** (Ctrl+B). Every net that leaves the selection becomes one of the block's
pins: IN and OUT where the marks were, V+ for a wire to the battery, P1, P2... for the rest, each
of which can be renamed and moved to another side of the box. A wire to ground needs no pin: the
block gets a ground of its own. The selected parts are swapped for the block, wired the same way,
unless you untick that. Each block on the canvas holds its own copy of the parts inside, so its
pots show as knobs in the property panel and turn on that block alone; **Unpack into parts** opens
it back up to edit. A design saves its blocks' insides, so it opens anywhere. `BlockMaker` makes,
places and unpacks blocks, and `Netlister` opens each block up into its parts (named B1_R1 for R1
inside block B1) before writing the deck, so every check and the bias check see inside it; a
problem inside a block turns the block red. Saved blocks are `.block` files (the same JSON as a
part in a `.pedal` file) in Documents\Pedal Circuit Builder\Blocks: **Folder** opens it to copy
blocks between computers, and right-clicking a block in the palette removes it.

## Git workflow

The code lives in the private GitHub repo `ceedeemac/PedalCircuitBuilder`.
All work happens on a branch, goes in through a pull request, and is
squash-merged: however many commits the branch has, it lands on top of `main`
as a single commit, with no merge commit. GitHub deletes the branch after the merge.

Run these in order from the project folder. `add-reverb-pedal` is an example
branch name: use a new, descriptive name for each piece of work.

1. Make sure `main` is up to date:

   ```powershell
   git switch main
   git pull
   ```

2. Create the branch and switch to it:

   ```powershell
   git switch -c add-reverb-pedal
   ```

3. Make your changes, then commit them. Commit as often as you like; the commits
   are combined into one when the branch is merged:

   ```powershell
   git add .
   git commit -m "Add reverb pedal"
   ```

4. Push the branch to GitHub:

   ```powershell
   git push -u origin add-reverb-pedal
   ```

5. Open a pull request, then squash-merge it. GitHub combines the branch's
   commits into one, adds it on top of `main`, and deletes its copy of the
   branch automatically. Your local copy stays until step 7:

   ```powershell
   gh pr create --fill
   gh pr merge --squash
   ```

6. Go back to `main` and pull the merged work:

   ```powershell
   git switch main
   git pull
   ```

7. Remove the local branch and clear out references to deleted remote branches:

   ```powershell
   git branch -D add-reverb-pedal
   git fetch --prune
   ```

   This is the step that deletes your local copy of the branch. It uses `-D`
   (capital) because a squash merge puts a new commit on `main`, so
   `git branch -d` would always refuse with "not fully merged". Only run it once
   the pull request shows as merged on GitHub.

The repo allows squash merges only and deletes merged branches on GitHub automatically.
`main` is not locked against direct pushes (that needs GitHub Pro or a public
repo), so always follow the steps above rather than pushing to `main`.

## ngspice

`lib/ngspice` holds the official ngspice 47 shared-library build (`ngspice-47_dll_64.7z`
from SourceForge), plus `sndfile.dll` and `samplerate.dll` from the full ngspice 47
Windows build, which `ngspice.dll` needs at load time.
ngspice is BSD-3-Clause; libsndfile is LGPL-2.1 and libsamplerate is BSD-2-Clause,
both used unmodified as separate DLLs.
