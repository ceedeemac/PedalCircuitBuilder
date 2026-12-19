# The Pedal Board Builder

Draw a guitar pedal circuit, simulate it with ngspice, and hear the result.
C# / WPF on .NET 10, Windows only, x64.

## Open and run

1. Open `PedalBoardBuilder.slnx` in Visual Studio 2026.
2. Set **PedalBoard.App** as the startup project (right-click it, *Set as Startup Project*).
3. Press F5. Pick a demo circuit, press **Run**, then **Play Output**.

Tests: *Test > Run All Tests* in Visual Studio, or `dotnet test` from this folder.

## Projects

| Project | What it holds |
|---|---|
| `src/PedalBoard.Core` | Domain model (`FreqDef`, `Signal`, parts, `Circuit`), `SignalRules`, `SignalPresets`, `SignalSynth`, `Netlister`, `DeckWriter`, `SpectrumAnalyzer` (MathNet FFT), `BiasCheck`, demo circuits, `ISimulator` and `IAudioOutput`. No UI, no native code. |
| `src/PedalBoard.Spice` | `NgSpiceEngine`: P/Invoke wrapper around `ngspice.dll`. Copies `lib/ngspice` into the build output. |
| `src/PedalBoard.Audio` | `AudioPlayer` (NAudio playback and WAV export). |
| `src/PedalBoard.App` | WPF app: Nodify canvas with schematic parts, parts palette, property panel, toolbar, freqDef editor, zoomable waveform plot, deck and log tabs. |
| `tests/PedalBoard.Tests` | xUnit tests for values, the netlister and the deck writer, plus real ngspice runs. |

## Where the build plan stands

Done: step 1 (set up), step 2 (hello ngspice), step 3 (hear it), step 4 (component
model and netlister), step 5 (canvas) and step 6 (full loop). Circuits are parts and wires
(`src/PedalBoard.Core/Circuits`): `Netlister` turns a `Circuit` into SPICE lines and
reports wiring problems in plain words before ngspice sees them.

The canvas edits a real `Circuit`. Drag parts in from the palette, drag from pin to pin
to wire them, press R to rotate and Delete to remove, Alt+click a wire to delete it, and
right-click a pin to mark it IN or OUT. The property panel edits the selected part's name,
value, part number or pot wiper. Run simulates what's on the canvas, and parts with
problems turn red. Load demo puts a demo circuit on the canvas to edit.

The input note is set in the freqDef editor along the bottom: 1 to 10 partials (frequency,
amplitude, decay, phase, delay), a note length, and presets such as Low E string and Open E
chord. Bad values turn red with the reason, and Run waits until they're fixed. Play Input plays
the dry note straight away: `SignalSynth` computes it in C# with SPICE's SIN formula, and a test
checks it against ngspice. The waveform plot shows the whole note, input in grey and output in
orange; the mouse wheel zooms, dragging pans and a double-click shows it all again. It says when
the output is out of date with the circuit or the note.

After each run the engine also solves the DC operating point. A Spectrum tab beside the
waveform shows both spectra from 20 Hz to 20 kHz in dB, with a hover readout. "Show DC bias"
puts each net's DC voltage on the canvas (grey when out of date, and in every pin's tooltip).
The bias check flags a transistor that is cut off (Vbe under 0.5 V) or saturated (Vce under
0.3 V): it turns amber, and the Bias check tab says why and what to change.

Next: step 8, polish (save and open, undo and redo, part library growth, auto-run, A/B compare).

## Git workflow

The code lives in the private GitHub repo `ceedeemac/PedalBoardBuilder`.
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
