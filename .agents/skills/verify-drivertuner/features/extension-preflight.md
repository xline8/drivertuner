# OEM Extension INF pre-flight checks

Extension INF pre-flight discovers signed OEM DCH Extension INFs (display and companion audio) inside an extracted OEM driver directory and verifies catalog presence, WHQL Authenticode signature, live HWID match, and DriverStore conflicts without installing anything.

## Sub-features

- `ext-preflight-cli` scans an OEM folder and prints per-extension `SafeToStage`, `Catalog`, `HWID Match`, and `Conflict` status.
- `ext-preflight-ui` scans an OEM folder inside Advanced › Snapshots & tools › Maintenance tools › OEM Extension INF packages and enables `Install` only when pre-flight passes.

## How to get to it (user POV)

- Open `Advanced` › `Snapshots & tools`, expand `OEM Extension INF packages (experimental)` under `Maintenance tools`, enter an extracted OEM folder in `OEM folder for Extension INF scan`, and click `Scan folder`.
- Run `DriverTuner.Cli.exe check-ext <oem-dir>` in a terminal.

## Driving it with verify-drivertuner.ps1

Preconditions:

- `launch -RunId $RUN` and `doctor -RunId $RUN` succeeded.
- `OEM\AMD` exists in the repository with extracted `.inf` and `.cat` files.

- **Run Extension INF pre-flight checks (CLI).** Run `powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact check-ext -- check-ext .\OEM\AMD`. Exit code is `0`; stdout reports `Discovered N OEM Extension INF(s):` and lists each extension's `ExtensionId`, `Catalog (Exists=..., SigValid=...)`, `HWID Match`, and `Conflict` notes.
- **Inspect Extension INF UI (WPF, elevated).** Navigate to `Advanced tools`, select `Snapshots & tools`, expand `OEM Extension INF packages (experimental)`, click `Scan folder`, and capture `ui-snapshot` and `ui-screenshot`. The rendered cards match the extensions reported by `check-ext`.
- **Proof.** Confirm `check-ext.txt` exists in `evidence\` showing real `.cat` Authenticode verification and DriverStore conflict status.

## Gotchas

- `check-ext` invokes `pnputil.exe /enum-drivers /class Extension` and `powershell.exe Get-AuthenticodeSignature` for each discovered `.cat` file, so a directory with multiple extensions takes several seconds.
- `check-ext` is strictly read-only, whereas WPF `Install` and `Remove` invoke `pnputil.exe /add-driver` and `/delete-driver` against the live Windows DriverStore — never click `Install` or `Remove` during routine verification.
- Passing a raw `.exe` installer instead of an extracted OEM folder discovers `0` extensions; point `check-ext` at an extracted directory like `.\OEM\AMD`.
