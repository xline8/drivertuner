<div align="center">

<img src="docs/assets/drivertuner-logo.png" alt="DriverTuner" width="440" />

<p><strong>Keep OEM laptop GPU registry tuning intact when upgrading to newer AMD and NVIDIA retail WHQL drivers.</strong></p>

[![Windows 11 x64](https://img.shields.io/badge/Windows%2011-x64-0078D6?style=flat-square&logo=windows11&logoColor=white)](#requirements)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white)](#build-and-run)
[![Tests](https://img.shields.io/badge/xUnit-46%20passing-10B981?style=flat-square)](#testing)

</div>

---

Laptop vendors ship panel timings, DisplayPort/HDMI quirks, Vari-Bright defaults, and hybrid power tweaks inside older OEM drivers and DCH Extension INFs. Upgrading to newer retail WHQL drivers from AMD or NVIDIA often resets or drops those registry values, causing flicker, stutter, or sleep regressions.

DriverTuner diffs your OEM driver package against the retail installer, saves the OEM-specific deltas as a profile, and re-applies them after future driver updates. It only writes to the Windows Registry and NVIDIA's official NVAPI (`nvapi64.dll`). Signed `.inf`, `.sys`, and `.dll` binaries are never modified, so WHQL signatures, Secure Boot, and kernel anti-cheat remain untouched.

> [!IMPORTANT]
> DriverTuner writes under `HKLM` and can restart display adapters live. Every apply writes a JSON backup and a clickable `.reg` revert file first, then opens a 15-second confirmation dialog that automatically rolls back if you do not confirm. Test on new hardware with Windows System Restore enabled.

## What it does

- **OEM vs. Retail INF diffing:** Parses Base INFs and DCH Extension INFs (such as `amduw23e.inf`), picks the highest matching Windows target, normalizes versioned AMD service names, and handles NVIDIA `nvlddmkm` 560+/600+ `Parameters\` path moves.
- **Direct installer extraction:** Reads AMD and NVIDIA `.exe` installers, extracted folders, or live `DriverStore` packages. Uses 7-Zip if installed and falls back to Windows 11's built-in `tar.exe` by slicing the 7-Zip SFX header.
- **Strict key classification:** A hard blocklist rejects binary paths, driver version strings, COM/CLSID entries, and MediaFoundation keys. Curated display, power, and hybrid keys are enabled by default; unclassified OEM keys stay unchecked as explicit opt-in.
- **Drift detection & rollback:** Checks active registry values against your saved profile (`Active`, `Missing`, `Changed`), lets you apply per GPU or per key, and restores any previous backup from History.
- **NVIDIA Global Profile (NVAPI):** Reads and updates curated NVIDIA Base Profile settings via `nvapi64.dll` without touching `nvdrsdb*.bin`.
- **OEM Extension INF pre-flight (experimental):** Verifies `.cat` WHQL signatures, active Hardware ID matches, and `pnputil` `ExtensionId` conflicts before staging or removing OEM display/audio Extension INFs.

## Safety guarantees

1. **No binary edits.** Tuning is strictly Windows Registry + official NVAPI.
2. **Blocklist enforced twice.** Unsafe keys are filtered during diffing and rejected again before apply.
3. **Backup before write.** Every apply saves an atomic JSON manifest and a double-clickable emergency `.reg` rollback script under `%APPDATA%\DriverTuner\backups\`.
4. **15-second watchdog.** After writing and restarting the adapter (`cfgmgr32.dll`), a topmost dialog counts down. `Esc`, `Alt+F4`, clicking **Revert now**, or timeout restores the backup automatically.
5. **Reboot separation.** Keys that require a reboot (`MPO`, `DWM`, service parameters) are kept separate from live-restartable display class (`HKR`) values.
6. **Offline.** No network calls, no telemetry, no background service.

## Requirements

- Windows 11 x64 (`net10.0-windows`)
- [.NET 10 SDK](https://dotnet.microsoft.com/) with the Windows Desktop workload
- Administrator rights for the WPF app (`requireAdministrator`) and any registry write or driver restart. Read-only CLI commands run without elevation.
- Optional: 7-Zip (falls back to built-in `tar.exe`)

## Build and run

```powershell
dotnet restore DriverTuner.sln
dotnet build DriverTuner.sln -c Release -warnaserror
dotnet test DriverTuner.sln
```

### Desktop app

```powershell
dotnet run --project src/DriverTuner.App
```

1. Open **Advanced tools → Build profile**.
2. Pick your OEM driver folder (or a `DriverStore` package) and the newer retail WHQL `.exe` or extracted folder.
3. Run **Compare**, review the settings, and click **Save profile**.
4. After installing a newer retail driver, open **Home** to see drifted or missing keys and re-apply with the watchdog active.

### CLI

```powershell
# List active GPUs, AMD ACP audio, driver versions, and hardware IDs
dotnet run --project src/DriverTuner.Cli -- scan

# Diff an OEM AMD package against a retail Adrenalin installer
dotnet run --project src/DriverTuner.Cli -- diff `
  --vendor amd `
  --oem .\OEM\AMD `
  --retail .\Retail\whql-amd-software-adrenalin-edition-26.11.2-win11-a.exe

# Diff NVIDIA and save a profile
dotnet run --project src/DriverTuner.Cli -- diff `
  --vendor nvidia `
  --oem .\OEM\NVDIA `
  --retail .\Retail\621.47-notebook-win10-win11-64bit-international-dch-whql.exe `
  --save-profile .\profiles\oem-nvidia.json
```

| Command | Purpose |
| :--- | :--- |
| `scan` | Detect active GPUs, AMD ACP audio, hardware IDs, INF sections, and service names. |
| `diff --vendor <amd\|nvidia> --oem <path> --retail <path>` | Extract (if needed) and diff OEM vs. Retail INF tuning deltas. Supports `--hwid` and `--save-profile`. |
| `drift <profile.json>` | Compare a saved profile against live registry values (`Synced`, `Missing`, `Drifted`). |
| `snapshot-save [--label <name>] [--out <file>]` | Save a read-only baseline of live GPU registry keys and NVAPI DRS values. |
| `snapshot-diff <baseline.snapshot.json> [--vendor <amd\|nvidia\|all>]` | Diff a saved snapshot against the current live system. |
| `check-ext <oem-dir>` | Run WHQL `.cat`, HWID, and DriverStore conflict checks on OEM Extension INFs. |
| `drs` | Dump curated NVIDIA Base Profile settings via `nvapi64.dll`. |

Run `dotnet run --project src/DriverTuner.Cli -- help` for full options.

## Repository layout

```text
src/
  DriverTuner.Core/    # INF parser, diff engine, safety policy, applier, NVAPI, workspace facade
  DriverTuner.App/     # WPF-UI Fluent desktop app (Dark Mica, MVVM)
  DriverTuner.Cli/     # CLI frontend sharing DriverTuner.Core
tests/
  DriverTuner.Core.Tests/   # 46 xUnit tests (Core + ViewModels with in-memory fakes)
docs/
  assets/                   # Logo and media
  OEM_VS_RETAIL_DIFF.md     # Hardware diff report (SUBSYS_17581025)
DESIGN.md                   # UI tokens and Dark Mica layout spec
DriverTuner.sln
```

### Local data paths

| Data | Location |
| :--- | :--- |
| Profiles | `%APPDATA%\DriverTuner\profiles\` |
| Backups & `.reg` scripts | `%APPDATA%\DriverTuner\backups\` |
| Live snapshots | `%APPDATA%\DriverTuner\snapshots\` |
| Temp extraction cache | `%TEMP%\DriverTunerExtract\` |

All JSON and backup writes use atomic temp-file replacement.

## Testing

```powershell
dotnet test DriverTuner.sln
```

The xUnit suite runs 46 tests against in-memory registry, process, and system-effect adapters, so running tests does not touch the host OS.

### Verified hardware

Documented in [docs/OEM_VS_RETAIL_DIFF.md](docs/OEM_VS_RETAIL_DIFF.md) on an Acer hybrid laptop (`SUBSYS_17581025`, Windows 11 Build `26300`):

| Device | OEM baseline | Retail driver tested |
| :--- | :--- | :--- |
| AMD Radeon Graphics (Rembrandt) | `32.0.11038.15002` + `amduw23e.inf` | Adrenalin `26.11.2` WHQL |
| AMD Audio Co-Processor (ACP) | `amdacpbusext.inf` (`ACP_6_0`) | Adrenalin `26.11.2` WHQL |
| NVIDIA GeForce RTX 3050 6GB Laptop | `31.0.15.5176` (`551.76`) | Game Ready `621.47` WHQL |

## Limitations

- Windows 11 x64 only (no Windows 10 or ARM64 builds).
- Dark Mica theme only; light and High Contrast themes are not implemented yet.
- Extension INF staging is experimental; always check `.cat` signature and HWID match first.
- Primary hardware testing is on Acer hybrid AMD/NVIDIA hardware (`SUBSYS_17581025`). Verify on other OEM models with backups and System Restore enabled.

## License

No license file is included yet. All rights are reserved by the author until a `LICENSE` file is added.

---

<div align="center">
<sub>Independent utility. Not affiliated with AMD, NVIDIA, Microsoft, or any laptop manufacturer.</sub>
</div>
