# Live registry snapshot & diff

Live registry snapshot captures a read-only JSON baseline of live GPU Display Class keys, normalized kernel service keys, system display keys, and NVAPI DRS settings, then diffs a saved baseline against current live state.

## Sub-features

- `snapshot-save-cli` writes a live baseline `.snapshot.json` file to an explicit `--out` path and reports captured counts.
- `snapshot-self-diff-cli` diffs a freshly captured baseline against the live system and confirms zero unexpected drift.
- `snapshot-missing-file` returns exit code `1` when `snapshot-diff` receives a nonexistent path.
- `snapshot-ui` exposes `Capture snapshot`, `Saved base snapshot`, `Compare snapshots`, and `Browse…` under Advanced › Snapshots & tools.

## How to get to it (user POV)

- Open `Advanced` › `Snapshots & tools` and click `Capture snapshot`, choose a `Saved base snapshot` and click `Compare snapshots`, or click `Browse…`.
- Run `DriverTuner.Cli.exe snapshot-save [--label <name>] [--out <file.json>]` and `DriverTuner.Cli.exe snapshot-diff <baseline.snapshot.json> [--vendor <amd|nvidia|all>]` in a terminal.

## Driving it with verify-drivertuner.ps1

Preconditions:

- `launch -RunId $RUN` and `doctor -RunId $RUN` succeeded.
- `$SCRATCH = "$env:TEMP\drivertuner-verify-$RUN\scratch"`.

- **Capture live baseline (CLI).** Run `powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact snapshot-save -- snapshot-save --label "Verify Baseline" --out "$SCRATCH\baseline.snapshot.json"`. Exit code is `0`; stdout reports `Captured Live Registry Snapshot 'Verify Baseline':`, non-zero `GPUs` and `Reg Entries`, and `Saved To : <scratch>\baseline.snapshot.json`.
- **Confirm saved snapshot via read-only self-diff (CLI).** Run `powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact snapshot-diff -- snapshot-diff "$SCRATCH\baseline.snapshot.json" --vendor all`. Exit code is `0`; stdout prints `=== LIVE SNAPSHOT DIFF (Verify Baseline -> Current Live, Filter=Unknown) ===` and `Summary: Recommended=0, Advanced=0, Blocked=0` (when no driver changed between calls).
- **Verify missing snapshot error path (CLI).** Run `powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact snapshot-missing -- snapshot-diff "$SCRATCH\missing.snapshot.json"`. Exit code is `1` and stderr reports `Snapshot not found:`.
- **Inspect Snapshots & tools tab (WPF, elevated).** Navigate to `Advanced tools`, select the `Snapshots & tools` tab, and capture `ui-snapshot` and `ui-screenshot` showing `Capture snapshot`, `Saved base snapshot`, `Compare snapshots`, and `Run safety test`.
- **Proof.** Confirm `snapshot-save.txt`, `snapshot-diff.txt`, and `snapshot-missing.txt` exist in `evidence\` and that `%APPDATA%\DriverTuner\snapshots\` was untouched.

## Gotchas

- Always pass `--out "$SCRATCH\..."` to `snapshot-save`; omitting `--out` writes into `%APPDATA%\DriverTuner\snapshots\`.
- In WPF, `Capture snapshot` writes directly into `%APPDATA%\DriverTuner\snapshots\`; remove only the file created by the test if you trigger it in elevated UI mode.
- Volatile runtime keys changed by the GPU driver between `snapshot-save` and `snapshot-diff` can occasionally appear under `Advanced`; `Recommended` should remain `0` on an unchanged system.
