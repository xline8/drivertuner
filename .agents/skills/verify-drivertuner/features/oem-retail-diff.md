# OEM vs Retail INF diff & profile creation

OEM vs Retail diff extracts a retail WHQL installer (or folder), merges OEM Base and Extension INFs, computes safety-categorized tuning deltas, and saves a reusable JSON profile to an isolated path.

## Sub-features

- `diff-amd-cli` extracts and diffs OEM AMD packages against a retail AMD `.exe` installer and saves a profile JSON.
- `diff-nvidia-cli` extracts and diffs OEM NVIDIA packages against a retail NVIDIA `.exe` installer (normalizing `Parameters\` service paths).
- `diff-invalid-vendor` rejects unknown `--vendor` arguments with exit code `1` and an actionable error.
- `diff-ui-preview` runs comparison and dry-run `Preview` in WPF Advanced › Build profile without writing to the Registry.

## How to get to it (user POV)

- Open `Advanced` › `Build profile`, select `AMD` or `NVIDIA`, choose `OEM driver` and `Newer driver`, click `Compare`, then click `Preview` or `Save profile`.
- Run `DriverTuner.Cli.exe diff --vendor <amd|nvidia> --oem <path> --retail <path> [--hwid <id>] [--save-profile <file.json>]` in a terminal.

## Driving it with verify-drivertuner.ps1

Preconditions:

- `launch -RunId $RUN` and `doctor -RunId $RUN` succeeded.
- `OEM\AMD`, `OEM\NVDIA`, and at least one `.exe` under `Retail\` exist in the repo (or supply explicit test package folders plus `--hwid`).
- `$SCRATCH = "$env:TEMP\drivertuner-verify-$RUN\scratch"`.

- **Diff AMD OEM vs Retail & save profile (CLI).** Run `powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact diff-amd -- diff --vendor amd --oem .\OEM\AMD --retail .\Retail\whql-amd-software-adrenalin-edition-26.11.2-win11-a.exe --save-profile "$SCRATCH\amd-profile.json"`. Exit code is `0`; stdout shows `================ Amd OEM vs RETAIL DIFF ================`, `Summary : Recommended=..., Advanced=..., Blocked=...`, `--- RECOMMENDED ---`, and `Saved OEM profile to: <scratch>\amd-profile.json`.
- **Confirm saved profile via second view (CLI).** Run `powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact diff-amd-readback -- drift "$SCRATCH\amd-profile.json"`. Exit code is `0`; stdout loads the saved profile name and reports `Synced=..., Missing=..., Drifted=...`.
- **Verify error path (CLI).** Run `powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact diff-bad-vendor -- diff --vendor bogus --oem .\OEM\AMD --retail .\OEM\AMD`. Exit code is `1` and stderr reports `Invalid --vendor 'bogus'. Expected 'amd' or 'nvidia'.`.
- **Dry-run Preview (WPF, elevated).** Navigate with `ui-click -RunId $RUN -Name "Advanced tools" -ControlType Button`, click `Compare` (using auto-suggested workspace paths), wait for results, then click `Preview` and capture `ui-snapshot` and `ui-screenshot`. The preview notice shows ready/skipped counts without mutating the Registry.
- **Proof.** Confirm `diff-amd.txt`, `diff-amd-readback.txt`, and `diff-bad-vendor.txt` exist in `evidence\` and verify the file timestamp/count in `%APPDATA%\DriverTuner\profiles` was not modified by the CLI run.

## Gotchas

- Passing `--vendor amd` or `--vendor nvidia` without `--hwid` requires a matching GPU on the host; on a single-vendor or headless CI host, pass an explicit `--hwid` (e.g. `PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9`) and record that precondition.
- First-time extraction of a large `.exe` installer uses `7z.exe` or Windows `tar.exe` and writes to `%TEMP%\DriverTunerExtract`; avoid running two concurrent `diff` processes against the same installer file.
- Notice the repo folder name is `OEM\NVDIA` (without the second `I`). Pass the exact existing path.
- Never omit `--save-profile "$SCRATCH\..."` when testing saves, or the profile will write into the user's `%APPDATA%\DriverTuner\profiles\`.
