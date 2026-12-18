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
| `src/PedalBoard.Core` | Domain model (`FreqDef`, `Signal`), `DeckWriter`, demo circuits, `ISimulator` and `IAudioOutput`. No UI, no native code. |
| `src/PedalBoard.Spice` | `NgSpiceEngine`: P/Invoke wrapper around `ngspice.dll`. Copies `lib/ngspice` into the build output. |
| `src/PedalBoard.Audio` | `AudioPlayer` (NAudio playback and WAV export) and `SpectrumAnalyzer` (MathNet FFT). |
| `src/PedalBoard.App` | WPF app: Nodify canvas, toolbar, waveform preview, deck and log panels. |
| `tests/PedalBoard.Tests` | xUnit tests for the deck writer, plus real ngspice runs. |

## Where the build plan stands

Done in the starter: step 1 (set up), step 2 (hello ngspice), step 3 (hear it).
The canvas currently shows three placeholder blocks to prove Nodify works.
Next: step 4, the component model and netlister, then step 5, real parts on the canvas.

## ngspice

`lib/ngspice` holds the official ngspice 47 shared-library build (`ngspice-47_dll_64.7z`
from SourceForge), plus `sndfile.dll` and `samplerate.dll` from the full ngspice 47
Windows build, which `ngspice.dll` needs at load time.
ngspice is BSD-3-Clause; libsndfile is LGPL-2.1 and libsamplerate is BSD-2-Clause,
both used unmodified as separate DLLs.
