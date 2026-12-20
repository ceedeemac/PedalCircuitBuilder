# CLAUDE.md

Guidance for Claude (and anyone else) working in this repository.

## What this is

The Pedal Circuit Builder: draw a guitar pedal circuit, simulate it with ngspice,
and hear the result. C# / WPF on .NET 10, Windows only, **x64 only**.
See `README.md` for the build plan and where it stands.

## Build and test

Run from the repository root:

```powershell
dotnet build PedalCircuitBuilder.slnx
dotnet test PedalCircuitBuilder.slnx
```

- Everything builds x64. `Directory.Build.props` forces it because `ngspice.dll`
  is 64-bit. Never add an Any CPU or x86 configuration.
- Run the app from Visual Studio 2026 with **PedalCircuit.App** as the startup project.
- Run the tests before every commit. `NgSpiceEngineTests` run real ngspice
  simulations, so they need the files in `lib/ngspice` to be present.

## Project layout

| Project | Role | References |
|---|---|---|
| `src/PedalCircuit.Core` (net10.0) | Domain model, `DeckWriter`, `SpectrumAnalyzer` (MathNet FFT), `BiasCheck`, `DesignFile` (.pedal files, also used for undo snapshots, and .block files), reusable blocks (`Block`, `BlockMaker`, `BlockLibrary`), demo circuits, `ISimulator`, `IAudioOutput`. The part library is `Library/*.json`, one file per part number, copied to the output as `library\`. No UI, no native code. | none |
| `src/PedalCircuit.Spice` (net10.0) | `NgSpiceEngine`, the P/Invoke wrapper around `ngspice.dll`. Copies `lib/ngspice` into the build output under `ngspice\`. | Core |
| `src/PedalCircuit.Audio` (net10.0-windows) | NAudio playback and WAV export. | Core |
| `src/PedalCircuit.App` (net10.0-windows, WPF) | Nodify canvas, MVVM with CommunityToolkit.Mvvm. | Core, Spice, Audio |
| `tests/PedalCircuit.Tests` (xUnit) | Deck writer tests and real ngspice runs. | Core, Spice |

Rules:
- Keep `PedalCircuit.Core` free of UI, WPF and native code. Everything else depends on it.
- Only `PedalCircuit.Spice` talks to ngspice.
- `lib/ngspice` holds the ngspice 47 runtime and **is committed to git on purpose**,
  so a fresh clone builds and runs. Never add it, `*.dll` or `lib/` to `.gitignore`.
  Keep its folder layout as shipped: `ngspice.dll` finds `spinit` and its code
  models relative to its own location.
- NuGet packages are restored on build and are never committed.

## Git workflow

The repository is the private GitHub repo `ceedeemac/PedalCircuitBuilder`.

- **Never commit or push directly to `main`.** GitHub can't enforce this on the
  free plan for a private repo, so it relies on following these steps.
- Only squash merges are allowed (merge commits and rebase are turned off). A
  branch with any number of commits lands on top of `main` as one commit, so
  `main` stays linear. Commit freely on a branch.
- GitHub deletes the remote branch after the merge. Delete the local one yourself.

Steps, in order (`add-reverb-pedal` is an example name; use a new, descriptive
branch name for each piece of work):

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
