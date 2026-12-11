---
name: verify-drivertuner
description: "Verify DriverTuner end-to-end by building and driving the real DriverTuner CLI (non-elevated or elevated) and WPF desktop app (elevated Windows UI Automation) with isolated scratch state and durable proof artifacts. Reach for this skill whenever you need to prove hardware detection, OEM vs Retail INF diffing, drift detection, live snapshots, Extension INF pre-flight checks, or WPF UI behavior."
---

# Verify DriverTuner

DriverTuner has two user-facing surfaces sharing `DriverTuner.Core`:

- **Primary interactive desktop surface:** `DriverTuner.App` (`src/DriverTuner.App/bin/Debug/net10.0-windows/DriverTuner.exe`, WPF-UI Fluent). Declares `requireAdministrator` in `app.manifest`, so unattended Windows UI Automation requires an elevated Administrator shell.
- **Scriptable CLI surface:** `DriverTuner.Cli` (`src/DriverTuner.Cli/bin/Debug/net10.0-windows/DriverTuner.Cli.exe`). Runs cleanly without UAC elevation, reads live Windows Registry and NVAPI DRS, extracts/diffs real OEM and Retail packages, and writes output files to explicit isolated paths.

Read [`features/README.md`](./features/README.md) first, then follow the matching feature recipe under `features/`.

## Helpers

All commands run through the single executable PowerShell harness shipped with this skill:

```powershell
$H = ".agents/skills/verify-drivertuner/scripts/verify-drivertuner.ps1"
$RUN = "verify-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
```

Invoke it with:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File $H <action> -RunId $RUN [options]
```

Actions: `launch`, `doctor`, `cli`, `ui-launch`, `ui-snapshot`, `ui-click`, `ui-screenshot`, `cleanup`.

## Launch

Build the solution once and initialize per-run scratch and evidence directories under `%TEMP%\drivertuner-verify-<RunId>\`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File $H launch -RunId $RUN
```

What `launch` does:
- Resolves the `.NET 10 SDK` automatically (checks `dotnet` on `PATH` first, then falls back to `%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe`, because `C:\Program Files\dotnet\dotnet.exe` may contain only the runtime).
- Runs `dotnet build DriverTuner.sln -c Debug --no-restore` and confirms both `DriverTuner.Cli.exe` and `DriverTuner.exe` exist.
- Creates `%TEMP%\drivertuner-verify-<RunId>\scratch` (disposable profiles/snapshots/PID tracking) and `%TEMP%\drivertuner-verify-<RunId>\evidence` (proof artifacts that survive cleanup).

For WPF UI driving (elevated Administrator shell only):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File $H ui-launch -RunId $RUN
```

`ui-launch` refuses to start if the shell is not elevated (prevents hanging on a UAC prompt / UIPI failure) or if another `DriverTuner.exe` is already running (prevents corrupting an active user session). Ready means the `DriverTuner` window exists in Windows UI Automation and its `Home` heading is rendered.

## Doctor

Run the read-only health check before driving any feature or whenever anything looks off:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File $H doctor -RunId $RUN
```

Doctor checks:
- `.NET 10 SDK` resolution and compiled CLI/WPF binaries exist.
- Live hardware scan succeeds (`DriverTuner.Cli.exe scan` returns exit code `0` and detects active GPUs).
- Repository driver fixtures (`OEM\AMD`, `OEM\NVDIA`, `Retail\*.exe`) are present.
- Whether the shell is elevated (`ReadyForWpfUia = True` only when elevated) and whether a UI process is tracked for this `RunId`.

## Drive

### CLI surface (works in non-elevated and elevated shells)

Always pass explicit scratch paths for `--save-profile` and `--out` so verification never pollutes `%APPDATA%\DriverTuner\`:

```powershell
$SCRATCH = "$env:TEMP\drivertuner-verify-$RUN\scratch"

# Hardware & audio scan
powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact scan -- scan

# OEM vs Retail INF diff + isolated profile write
powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact diff-amd -- diff --vendor amd --oem .\OEM\AMD --retail .\Retail\whql-amd-software-adrenalin-edition-26.11.2-win11-a.exe --save-profile "$SCRATCH\amd-profile.json"

# Drift evaluation against the saved profile
powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact drift-amd -- drift "$SCRATCH\amd-profile.json"

# Live read-only registry + NVAPI DRS snapshot & self-diff
powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact snap-save -- snapshot-save --label "Verify Baseline" --out "$SCRATCH\baseline.snapshot.json"
powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact snap-diff -- snapshot-diff "$SCRATCH\baseline.snapshot.json" --vendor all

# Extension INF WHQL pre-flight checks
powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact check-ext -- check-ext .\OEM\AMD

# NVIDIA Base Profile DRS dump
powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact drs -- drs
```

### WPF surface (elevated Administrator shell only)

Drive by stable `AutomationProperties.Name` handles defined in `MainWindow.xaml`, `HomeView.xaml`, `HistoryView.xaml`, and `AdvancedView.xaml` — never by screen coordinates or tab order:

- Left navigation buttons: `Home`, `History and backups`, `Advanced tools`
- Home buttons/inputs: `Refresh`, `Search OEM settings`
- Advanced Build Profile controls: `OEM driver path`, `Newer driver path`, `Compare`, `Preview`, `Save profile`, `Filter comparison results`, `Included OEM settings`, `Unclassified opt-in settings`, `Protected skipped keys`, `Selected setting full details`
- Advanced Optional Settings & Snapshots/Maintenance: `NVIDIA global profile settings`, `Capture snapshot`, `Saved base snapshot`, `Compare snapshots`, `Run safety test`, `OEM folder for Extension INF scan`

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File $H ui-click -RunId $RUN -Name "Advanced tools" -ControlType Button
powershell -NoProfile -ExecutionPolicy Bypass -File $H ui-snapshot -RunId $RUN -Artifact advanced-view
powershell -NoProfile -ExecutionPolicy Bypass -File $H ui-screenshot -RunId $RUN -Artifact advanced-view
```

**Isolation & safety rules:**
- Never run two `DriverTuner.App` instances side by side: `DriverTuner.App` shares `%APPDATA%\DriverTuner\{profiles,snapshots,backups}` and live HKLM display keys.
- Never click live `Apply OEM settings`, `Apply selected`, `Restore`, `Install`, or `Remove` on a developer workstation during routine verification — use `Preview` (dry-run) or read-only CLI commands, and verify live apply/rollback logic through `dotnet test DriverTuner.sln` (`InMemoryRegistryStore` + `FakeSystemEffects`).
- Avoid running two concurrent `diff` commands against the exact same `.exe` installer because `DriverTunerWorkspace` caches extracted INFs in `%TEMP%\DriverTunerExtract`.

## Evidence

Proof artifacts are saved under `%TEMP%\drivertuner-verify-<RunId>\evidence\` and survive `cleanup`:

- **CLI proof:** `<artifact>.txt` (exact command, exit code, stdout, stderr) + `<artifact>.meta.json` (runId, UTC timestamp, command, exit code).
- **WPF UI proof (when elevated):** `<artifact>.uia.txt` (UIA accessibility snapshot showing `DriverTuner` named controls and state) + `<artifact>.png` (window screenshot).
- **Proof standards:**
  - Exercise real compiled binaries and real user paths, never internal setters or test-only hooks.
  - Capture both the triggering action and the resulting observable state (e.g., for profile creation, verify the JSON file on disk AND feed it into `drift` as a second read-only view).
  - Verify dry-run / read-only claims by checking that `%APPDATA%\DriverTuner\` was not modified when isolated scratch paths were passed.
  - Report any skipped entry point (such as WPF UIA when the shell is non-elevated) explicitly with the unmet precondition — never claim WPF UI is verified based on a CLI run.

## Cleanup

Always run cleanup at the end of every run (including failed runs):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File $H cleanup -RunId $RUN
```

Cleanup stops **only** the `DriverTuner.exe` PID recorded in `<scratch>\ui.pid` (never kills by process name) and removes `%TEMP%\drivertuner-verify-<RunId>\scratch\`. It **never** deletes `%TEMP%\drivertuner-verify-<RunId>\evidence\`.
