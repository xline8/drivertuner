# DriverTuner verification map

This directory is the maintained source for verifying the user-facing behavior of DriverTuner. Read this index before driving the app, then use the matching feature file as the recipe.

## Baseline preconditions

- Choose a unique `$RUN` ID (for example `verify-20261211-174500`) so scratch and evidence stay isolated under `%TEMP%\drivertuner-verify-<RunId>\`.
- Run `launch -RunId $RUN` to build `DriverTuner.sln` with the `.NET 10 SDK` and create disposable `scratch` and durable `evidence` directories.
- Run `doctor -RunId $RUN` and require `ReadyForCli = True` and `LiveScanOk = True`.
- For WPF desktop UI recipes, run from an elevated Administrator shell (`ReadyForWpfUia = True`) with no pre-existing `DriverTuner.exe` session open, and start the app via `ui-launch -RunId $RUN`.
- Never drive a `DriverTuner.exe` instance that was not started by this verification run.

## Driving conventions

- Start every recipe from a clean `scratch` directory unless its preconditions build on a prior step.
- Pass explicit scratch paths for `--save-profile` and `--out` so verification never mutates `%APPDATA%\DriverTuner\`.
- Run CLI actions through `verify-drivertuner.ps1 cli -RunId $RUN -Artifact <name> -- <args>`.
- Run WPF actions through `verify-drivertuner.ps1 ui-click`, `ui-snapshot`, and `ui-screenshot` using stable `AutomationProperties.Name` handles rather than coordinates or tab order.
- Never trigger destructive HKLM registry writes (`Apply OEM settings`, `Apply selected`, `Restore`, `Install`, `Remove`) against a developer machine during routine verification; use `Preview` (dry-run) and read-only commands.
- Always run `cleanup -RunId $RUN` after every run (including failed runs); cleanup removes scratch state and tracked UI processes without touching `evidence`.

## Proof and skip reporting

- Capture both the user action and the resulting state, not only a final status message.
- CLI proof includes the command, stdout, stderr, and exit code saved in `%TEMP%\drivertuner-verify-<RunId>\evidence\<artifact>.txt`.
- File-creating recipes (profile save, snapshot save) require a read-only second view of the saved file (e.g., running `drift` or `snapshot-diff` against it).
- WPF UI proof includes both a UIA accessibility snapshot (`.uia.txt`) and a window screenshot (`.png`) with the `DriverTuner` window identity visible.
- Report any skipped entry point (such as WPF UIA when the shell is non-elevated) with the exact attempted command and unmet precondition. Never report a skipped UI path as verified through the CLI.

## Feature entry contract

Each feature file starts with an H1 title and one paragraph describing the user-visible behavior, followed by exactly four H2 sections in this order:

1. `Sub-features` lists short IDs with one line for each behavior.
2. `How to get to it (user POV)` lists every user entry point.
3. `Driving it with verify-drivertuner.ps1` starts with `Preconditions:` and pairs each user action with an exact command and observable result.
4. `Gotchas` lists traps that can waste or invalidate a verification run.

## Features

- [Hardware & NVAPI scan](./hardware-scan.md) covers GPU/audio detection, Windows build reporting, and NVIDIA Base Profile DRS reads via CLI and WPF.
- [OEM vs Retail INF diff & profile creation](./oem-retail-diff.md) covers extracting real OEM and Retail packages, categorizing deltas, saving a profile, and verifying no `%APPDATA%` side effects.
- [Profile drift evaluation](./drift-evaluation.md) covers evaluating live registry sync/missing/drifted counts and driver version changes against a saved profile.
- [Live registry snapshot & diff](./live-snapshot.md) covers capturing a read-only live registry + NVAPI DRS baseline and diffing it against live state.
- [OEM Extension INF pre-flight checks](./extension-preflight.md) covers discovering OEM DCH Extension INFs and verifying `.cat` signatures, HWID matches, and DriverStore conflicts.
