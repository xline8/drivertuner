# Hardware & NVAPI scan

Hardware scan detects installed display adapters, active driver versions, hardware IDs, kernel services, companion AMD ACP audio devices, and live NVIDIA Base Profile DRS settings without modifying the system.

## Sub-features

- `scan-cli` lists Windows build, detected GPUs, matching HWIDs, active services, and AMD ACP audio devices.
- `drs-cli` reads curated NVIDIA Base Profile settings via `nvapi64.dll` (or reports cleanly when unavailable).
- `scan-ui` displays detected GPU cards on Home and NVIDIA DRS settings under Advanced › Optional settings.

## How to get to it (user POV)

- Open DriverTuner (Home runs an automatic scan on load) or click `Refresh` (`F5` / `Ctrl+R`).
- Open `Advanced` › `Optional settings` and click `Refresh` under `NVIDIA global profile (NVAPI)`.
- Run `DriverTuner.Cli.exe scan` or `DriverTuner.Cli.exe drs` in a terminal.

## Driving it with verify-drivertuner.ps1

Preconditions:

- `launch -RunId $RUN` and `doctor -RunId $RUN` succeeded.
- For UI steps, the shell is elevated (`ReadyForWpfUia = True`) and `ui-launch -RunId $RUN` succeeded.

- **Scan hardware (CLI).** Run `powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact hardware-scan -- scan`. Exit code is `0`; stdout reports `Windows Build:`, `=== Detected GPUs ===`, at least one `[0000]`/`[0001]` adapter with `Version`, `MatchHWID`, and `Service`, and `=== Detected AMD ACP Audio ===`.
- **Read NVIDIA DRS (CLI).** Run `powershell -NoProfile -ExecutionPolicy Bypass -File $H cli -RunId $RUN -Artifact drs-dump -- drs`. Exit code is `0`; stdout prints either `Read N NVIDIA DRS Base Profile settings via nvapi64.dll.` followed by hex setting IDs (`0x...`) or `nvapi64.dll not present on this system.` on non-NVIDIA hosts.
- **Inspect Home GPU cards (WPF, elevated).** Run `powershell -NoProfile -ExecutionPolicy Bypass -File $H ui-click -RunId $RUN -Name "Refresh" -ControlType Button`, wait for status to settle, then run `ui-snapshot -RunId $RUN -Artifact home-scan` and `ui-screenshot -RunId $RUN -Artifact home-scan`. The UIA snapshot and screenshot show the `Home` heading and detected GPU model names.
- **Proof.** Confirm `%TEMP%\drivertuner-verify-<RunId>\evidence\hardware-scan.txt` and `drs-dump.txt` (plus `home-scan.uia.txt` / `home-scan.png` when elevated) exist and contain the expected GPU and build details.

## Gotchas

- `DriverTuner.App` requires Administrator elevation (`app.manifest`). If the shell is not elevated, report `scan-ui` as skipped due to missing elevation rather than claiming UI coverage from `scan-cli`.
- On machines without an NVIDIA GPU or `nvapi64.dll`, `drs` still exits `0` with an availability message; verify the message matches the GPUs reported by `scan`.
- `scan` reads live Windows Registry keys under `HKLM\SYSTEM\CurrentControlSet`; results reflect the host machine's actual installed adapters.
