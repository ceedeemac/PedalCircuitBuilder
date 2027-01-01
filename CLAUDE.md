# CLAUDE.md

Guidance for Claude (and anyone else) working in this repository.

## What this is

The Pedal Circuit Builder: draw a guitar pedal circuit, simulate it with ngspice,
and hear the result. C# / WPF on .NET 10, Windows only, **x64 only**.
`README.md` describes what the app does for its users. This file holds what you need to change it.

This is a free hobby project with no plans to sell it, so every dependency must be free and
open source. The repository is **public**: see "What must not be committed".

## Build and test

Run from the repository root:

```powershell
dotnet build PedalCircuitBuilder.slnx
dotnet test PedalCircuitBuilder.slnx
```

- Everything builds x64, because `ngspice.dll` is 64-bit. Never add an Any CPU or x86
  configuration. `Directory.Build.props` and the platform entries in the `.slnx` are both
  needed: without either one, Visual Studio warns about missing project configurations.
- Run the app from Visual Studio 2026 with **PedalCircuit.App** as the startup project.
- Run the tests before every commit. Many of them run real ngspice simulations, so they need
  the files in `lib/ngspice`.
- A running copy of the app locks the build output. If the build fails on a locked file, ask
  for the app to be closed, or build to another output folder. Don't kill the process.
- The tests cover Core, Spice and the AI helper, not the WPF app. Say so when a UI change has only been
  built and not tried in the running app.

## Project layout

| Project | Role | References |
|---|---|---|
| `src/PedalCircuit.Core` (net10.0) | Domain model, netlister, file formats, part library, signal and analysis code. No UI, no native code. | none |
| `src/PedalCircuit.Spice` (net10.0) | `NgSpiceEngine`, the P/Invoke wrapper around `ngspice.dll`. Copies `lib/ngspice` into the build output under `ngspice\`. | Core |
| `src/PedalCircuit.Audio` (net10.0-windows) | NAudio playback and WAV export. | Core |
| `src/PedalCircuit.Mcp` (net10.0) | The helper an AI app starts: an MCP server with three tools, and the `.mcpb` package for Claude Desktop. | Core, Spice |
| `src/PedalCircuit.App` (net10.0-windows, WPF) | Nodify canvas, MVVM with CommunityToolkit.Mvvm. | Core, Spice, Audio |
| `tests/PedalCircuit.Tests` (xUnit) | Core tests, real ngspice runs, and the helper driven by a real MCP client. | Core, Spice, Mcp |

Rules:
- Keep `PedalCircuit.Core` free of UI, WPF and native code. Everything else depends on it.
- Only `PedalCircuit.Spice` talks to ngspice, and only `PedalCircuit.Audio` talks to NAudio.
  The app uses them through `ISimulator` and `IAudioOutput`, plus the static `AudioPlayer.SaveWav`.
- `lib/ngspice` holds the ngspice 47 runtime and **is committed to git on purpose**,
  so a fresh clone builds and runs. Never add it, `*.dll` or `lib/` to `.gitignore`.
  Keep its folder layout as shipped.
- NuGet packages are restored on build and are never committed.

## How a run works

1. The canvas edits a `Circuit` (`Core/Circuits`): `Component`s with `Pin`s, `Wire`s between
   pins, and one pin marked IN and one marked OUT.
2. `Netlister.Build` opens blocks up into plain parts, works out the nets, checks the wiring
   and writes the SPICE lines. Nets are named `0` (ground), `in`, `out`, `vcc`, then `n1`, `n2`...
3. `DeckWriter` adds the input note (one SIN source per partial) and the `.tran` line, on a
   48 kHz grid.
4. `NgSpiceEngine.RunAsync` returns a `SimResult`: time, input, output, the log, and each
   net's DC voltage from an `op` run after the transient.
   Decks with a Delay also use `DelayRunner`, which works out each delay's output step by step.
5. The app plots, plays, and analyzes that result (`SpectrumAnalyzer`, `BiasCheck`).

The simulation finishes before anything plays. There is no real-time audio.

All of this except step 5's plots and playback works without the UI. `DemoCircuits.cs` shows
how to build a complete circuit in code.

## Design decisions to keep

- **IN and OUT are marks on pins**, not jack parts. Ground is a part.
- **Wiring mistakes are reported in plain words before ngspice runs**, naming the parts so the
  canvas can turn them red. A new way to break a circuit deserves a new `NetlistProblem`, not a
  raw ngspice error. "No DC path to ground" is the check that prevents "singular matrix".
- **`.pedal` files are readable JSON** (`DesignFile`). Undo snapshots use the same text, so
  anything saved is also undoable, and anything not saved is lost on undo. Raise
  `FormatVersion` only for a change that older versions can't read.
- **An AI describes a circuit as named parts and lists of joined pins** (`CircuitDescription`), never
  as grid positions. `AutoLayout` draws it. The `.pedal` format stays the one for saved designs.
- **Arranging never changes the circuit**: the deck is the same before and after, and tests check
  it. The layout's random numbers are seeded, so the same circuit always gives the same drawing.
- **The user's own AI app does the thinking.** The app holds no AI keys and calls no AI service. The
  helper (`PedalCircuit.Mcp`) gives that AI three tools: `list_parts`, `test_circuit` and `show_circuit`.
- **The helper reaches the app over a named pipe** (`AppLink`) that only the same Windows user can open.
  No request may open or save a file. A circuit from the AI becomes an untitled design, so Save can't
  write over the user's file, and Undo goes back to the old design and its file (`UndoHistory.Document`).
- **`CircuitTester` is how the AI "hears" a circuit**: gain, distortion, frequency response and DC
  voltages, as plain text. Its measuring tones are multiples of 4 Hz so each fits its window exactly.
- **Blocks hold their own copy of their parts.** A design that uses a block opens anywhere, and
  a knob turned on one copy doesn't affect the others.
- **An op-amp part is one amplifier**, not a whole dual chip, with its own V+ and V- pins.
- **`SignalSynth` must match SPICE's SIN source**, so Play Input works before a run. A test
  compares it with ngspice.
- **Playback and WAV export fade in over 5 ms and out over 10 ms** (`PlaybackFade`) to remove
  clicks. The plots show the waveform without the fades.
- **Match loudness is on at every start.** Off, input, output and A share one fixed scale
  (`PlaybackLevel`): 2 V peak plays at 0.9 of full scale. A louder sound is turned down as a whole,
  never clipped, because clipping would add distortion the circuit didn't make. The status bar says
  so. Save WAV follows the checkbox. The helper's instructions mention it, so keep them in step.
- **The strum in the chord picker is 10 ms per string**, low to high.
- **Delay and LFO are ideal parts**, not models of a chip. ngspice has no delay whose time can change
  during a run, so a Delay is an `external` source that `DelayRunner` feeds from the input's history.
  The deck names it in a `*delay` comment line. Its output rests at GND, so bias on IN never thumps.
- The bias check covers NPN and PNP transistors only, not JFETs or op-amps.

## Adding parts

**A new part number** of an existing kind is one JSON file in `src/PedalCircuit.Core/Library`,
with no code change. Edit the files there, not the copies in the build output. Every file needs
a `source` and a `license`. The numbers must come from one of these:

- a vendor file that carries no restrictive notice, or
- a model fitted for this project to a datasheet's published figures, checked in ngspice
  against those figures, with the figures listed in `source`.

Never copy in a vendor model whose terms restrict redistribution. TI's and onsemi's model files
do. Users can bring those in themselves with the importer, which saves them outside the repo.
Some of the earliest parts are marked "Unverified" because nobody recorded where their numbers
came from. Don't add more like that.

**A new kind of part** needs changes in several places:

- `Core/Circuits/Parts.cs`: the class, its pins, SPICE lines and DC paths
- `Core/Circuits/PartCatalog.cs`: the palette entry
- `Core/DesignFile.cs`: `KindOf`, `Create` and, if it has a value, `ValueOf`
- `Core/Circuits/CircuitDescription.cs`: `Kinds`, and whether it needs a value or a part number
- `Mcp/PedalTools.cs`: what `About` tells the AI about it, and the pedals `Instructions` says can't be built
- `Core/Circuits/AutoLayout.cs`: its body and label in `GridBox`, and which ways it may be turned
- `Core/Circuits/ModelLibrary.cs`: a `ModelKind`, if it has part numbers
- `App/ViewModels/PartSymbols.cs`: the symbol, hit area and label position
- `App/ViewModels/CanvasViewModels.cs`: its display name and part number list

## Things that have caught us out

- **ngspice starts once per process.** `NgSpiceEngine` is a singleton, and one lock runs
  simulations one at a time. Its callback delegates must stay in fields, or the garbage
  collector frees them and the app crashes at random.
- **ngspice's code models are loaded by the engine itself**, because the shipped `spinit` points
  at `C:/Spice64`. Without them, vendor models with POLY sources fail. The `codemodel` command
  returns 0 even when it fails, so the engine reads the log.
- **ngspice sends no step data unless `SendInitData` is set as well as `SendData`.** A Delay needs it.
- **ngspice must never see `.options INTERP`.** With it, a Delay gets interpolated values instead of
  the real steps. One run with it also switches it on for every later run, and nothing turns it off. So the
  engine takes the line out of the deck and puts the results on the 48 kHz grid itself.
- **`ngspice.dll` needs `sndfile.dll` and `samplerate.dll`**, which its shared-library download
  doesn't include. They came from the full Windows build.
- **The helper's standard output belongs to MCP.** Anything else written there, even one
  `Console.WriteLine`, breaks the connection to the AI app.
- **The helper opens the app through Explorer**, not directly. A program Claude Desktop starts can be
  closed along with it, and unsaved work would go too.
- **Claude Desktop runs its own copy of the helper**, from when the `.mcpb` was installed. After changing
  the helper or Core, build and install the `.mcpb` again, or the old code keeps running.
- **Nodify 7**: `ConnectionCompletedCommand` passes a `ValueTuple`, although its docs say
  `Tuple`. Its default item template also makes a part's whole box clickable, so the app
  replaces it.

## Working with Cecil

- **Agree on the design first** for anything sizeable: post a short plan and wait for a yes.
  When Cecil is asking questions or says to hold off, change nothing.
- **Work in the local repository, on a local branch**, so the change can be tried in
  Visual Studio before it is merged.
- **Cecil tests each change by hand.** Say what to try and what you couldn't check yourself,
  then wait for the go-ahead to merge. "Do your git thing" means the whole routine below,
  including the merge.
- Update `README.md` in the same branch when a change affects what users see, and this file
  when it affects a rule or decision here.

## What must not be committed

Everything here, including history and commit details, is visible to anyone.

- No email addresses other than GitHub no-reply ones, no other personal details, and no links
  to private documents or chats. Check `git config user.email` before the first commit: it
  should end in `@users.noreply.github.com`.
- No passwords, tokens or keys.
- No vendor text whose terms restrict redistribution (see "Adding parts"). That includes tests
  and commit messages. Deleting it later doesn't remove it from history.

## Git workflow

- `main` is protected on GitHub: changes reach it only through a pull request, and force-pushes
  are blocked. No approval is needed to merge.
- Only squash merges are allowed, so a branch with any number of commits lands on `main` as one
  commit. Commit freely on a branch.
- GitHub deletes the remote branch after the merge. Delete the local one yourself.
- Give each branch a new, descriptive name, such as `add-reverb-pedal`, from the start. GitHub
  only deletes the branch the pull request came from, so a renamed one leaves the old name behind.

Steps, in order:

```powershell
git switch main
git pull
git switch -c add-reverb-pedal
# make changes, build, run the tests
git add .
git commit -m "Add reverb pedal"
git push -u origin add-reverb-pedal
gh pr create --fill
gh pr merge --squash
git switch main
git pull
git branch -D add-reverb-pedal   # -D: after a squash merge, -d always says "not fully merged"
git fetch --prune
```

Check the order before running any Git step. For example: pull `main` before
branching, commit before pushing, and push the branch before opening a pull request.
Say plainly if a requested step is out of order.

## Where it's going

The original eight-step build plan is finished, and so are reusable blocks, the chord picker and
the SPICE model importer.

The current goal is an AI interface: users ask the AI app they already have for a pedal in words. The
agreed steps, each on its own branch:

1. Circuit descriptions and automatic layout. Done.
2. The helper, with tools to list parts, test a circuit and show it. Claude Desktop comes first.
3. Reading the canvas, so follow-up requests build on the user's own edits, and setup for other AI apps.
4. Delay and LFO parts, so "Build me an echo pedal with delay control" works, and chorus too. Done.

The main risk is how good the AI's circuits sound. If they are poor, add tested building blocks for it
to combine before going further.
