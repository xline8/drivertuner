<div align="center">

<img src="docs/assets/drivertuner-logo.png" alt="DriverTuner Logo" width="128" height="128" />

# DriverTuner

**Preserve OEM laptop GPU calibration across retail WHQL driver upgrades.**

A native Windows 11 desktop application and CLI that extracts manufacturer-specific GPU tuning from OEM driver packages and safely re-applies it to newer AMD and NVIDIA retail drivers—without modifying signed driver binaries.

[![Platform](https://img.shields.io/badge/Platform-Windows%2011%20x64-0078D6?style=flat-square&logo=windows11&logoColor=white)](#prerequisites)
[![Runtime](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet&logoColor=white)](#technology-stack)
[![UI](https://img.shields.io/badge/UI-WPF--UI%20Fluent-68217A?style=flat-square)](#technology-stack)
[![Safety](https://img.shields.io/badge/Safety-Registry%20%26%20NVAPI%20Only-10B981?style=flat-square)](#safety-model)
[![Tests](https://img.shields.io/badge/Tests-46%20Passing%20(xUnit)-0EA5E9?style=flat-square)](#testing)

[Overview](#overview) •
[Capabilities](#capabilities) •
[Safety Model](#safety-model) •
[Quick Start](#quick-start) •
[CLI Reference](#cli-reference) •
[Architecture](#architecture) •
[Documentation](#documentation)

</div>

---

## Overview

Laptop manufacturers ship critical panel timings, DisplayPort/HDMI link workarounds, Vari-Bright curves, and hybrid power profiles inside aging OEM drivers and DCH Extension INFs. Upgrading to a newer retail WHQL driver from AMD or NVIDIA frequently drops or overwrites those values—introducing micro-stutter, panel flicker, black screens, or broken sleep states.

**DriverTuner** bridges the gap between OEM stability and up-to-date retail drivers:

- **Extract once, reuse across upgrades:** Compares OEM driver packages (including DCH Extension INFs) against newer retail WHQL installers and isolates the exact OEM deltas.
- **Plain-English transparency:** Translates raw GPU registry keys into human-readable descriptions alongside exact registry paths and OEM vs. Retail values.
- **Zero binary tampering:** All tuning stays strictly within the Windows Registry and NVIDIA's official NVAPI—preserving WHQL signatures, Secure Boot, and kernel anti-cheat compatibility.

> [!IMPORTANT]
> DriverTuner writes GPU configuration values under `HKLM` and can restart display adapters live. Every write is preceded by an atomic JSON backup and a double-clickable emergency `.reg` rollback script, guarded by an automatic 15-second confirmation watchdog. Always validate on a new laptop model with a System Restore Point enabled.

---

## Capabilities

| Capability | Description |
| :--- | :--- |
| **Signature-Safe Architecture** | Never edits `.inf`, `.sys`, or `.dll` files. Keeps WHQL digital signatures, Secure Boot, and kernel anti-cheat completely intact. |
| **Zero-Dependency Extraction** | Ingests AMD and NVIDIA `.exe` installers, extracted folders, or live Windows `DriverStore` packages. Uses 7-Zip when installed and falls back automatically to built-in Windows 11 `tar.exe` via SFX header slicing. |
| **Dual-Vendor INF Diff Engine** | Merges Base INFs with DCH Extension INFs (e.g., `amduw23e.inf`), selects the highest matching Windows OS target, normalizes versioned AMD service names, and handles NVIDIA `nvlddmkm` 560+/600+ `Parameters\` relocations. |
| **Defense-in-Depth Safety Policy** | Enforces a hard blocklist for binary paths, `CLSID`/COM registrations, `MediaFoundation`, and driver version metadata. Enables only curated whitelist keys by default; unclassified keys require explicit opt-in. |
| **Fail-Safe Apply Pipeline** | Creates a JSON backup manifest and an emergency `.reg` revert file before every write, optionally triggers a Windows System Restore Point, restarts affected display adapters via `cfgmgr32.dll`, and launches a 15-second auto-revert watchdog. |
| **Drift Detection & Dashboard** | Automatically detects when a retail driver update resets OEM settings. Reports per-key `Active`, `Missing`, or `Changed` status with per-GPU selection, search filtering, one-click apply, and rollback. |
| **Official NVAPI DRS Support** | Reads and updates NVIDIA Global Base Profile settings through `nvapi64.dll` without touching binary `nvdrsdb*.bin` databases. |
| **Extension INF Pre-Flight** *(Experimental)* | Validates `.cat` WHQL signatures, active Hardware ID matches, and `pnputil` `ExtensionId` conflicts before staging or removing signed OEM display/audio Extension INFs. |

---

## Safety Model

DriverTuner is engineered around strict, non-negotiable invariants enforced in `DriverTuner.Core`:

```mermaid
flowchart LR
    A["Hardware & Package<br/>Discovery"] --> B["Base + Extension<br/>INF Diff Engine"]
    B --> C["Safety Policy<br/>Blocklist · Whitelist · Opt-In"]
    C --> D["Atomic Backup<br/>JSON + Emergency .reg"]
    D --> E["Registry / NVAPI<br/>Apply"]
    E --> F["Live Adapter Restart<br/>& 15s Auto-Revert Watchdog"]
```

1. **Registry & Official APIs Only:** No driver binary patching, no test-signing mode, and no unsigned INF repacking.
2. **Blocklist-First Enforcement:** High-risk paths (binary locations, driver versions, COM/CLSID, MediaFoundation) are rejected during diffing and re-validated at apply time.
3. **Fail-Closed Backups:** Before modifying any value, DriverTuner performs strict registry reads, writes an atomic JSON manifest, and generates an emergency `.reg` revert script.
4. **15-Second Hardware Watchdog:** After applying changes, a topmost confirmation dialog counts down. Pressing `Esc`, `Alt+F4`, clicking **Revert now**, or letting the timer expire automatically restores the backup and restarts the display driver.
5. **Reboot-Aware Separation:** Keys that require a reboot (MPO, DWM, service-level changes) are clearly separated from live-restartable display class (`HKR`) settings.
6. **Zero Telemetry:** Fully offline by design—no network calls, no telemetry, and no background services.

---

## Quick Start

### Prerequisites

- **OS:** Windows 11 x64 (`net10.0-windows`)
- **SDK:** [.NET 10 SDK](https://dotnet.microsoft.com/) with the Windows Desktop workload
- **Privileges:** Administrator elevation is required for the desktop app (`requireAdministrator`) and any write/restart operation; read-only CLI commands (`scan`, `diff`, `drift`, `snapshot-save`, `snapshot-diff`, `check-ext`, `drs`) run without elevation
- **Optional:** 7-Zip for faster installer extraction (falls back to built-in Windows 11 `tar.exe`)

### Build & Verify

```powershell
# Restore dependencies and build with warnings treated as errors
dotnet restore DriverTuner.sln
dotnet build DriverTuner.sln -c Release -warnaserror

# Run the full unit and presentation test suite
dotnet test DriverTuner.sln
```

### Launch the Desktop Application

```powershell
dotnet run --project src/DriverTuner.App
```

**Recommended First-Run Workflow:**
1. Open **Advanced tools → Build profile**.
2. Select your OEM driver folder (or auto-detect from Windows `DriverStore`) and the newer retail WHQL installer (`.exe` or extracted folder).
3. Click **Compare**, inspect the plain-English delta summary, and click **Save profile**.
4. After installing a newer retail driver, open **Home** to inspect drift (`Missing` / `Changed`) and re-apply your OEM settings with the 15-second watchdog active.

### Run the CLI

```powershell
# Inspect active GPUs, AMD ACP audio, driver versions, and hardware IDs
dotnet run --project src/DriverTuner.Cli -- scan

# Diff an OEM AMD folder against a retail Adrenalin installer
dotnet run --project src/DriverTuner.Cli -- diff `
  --vendor amd `
  --oem .\OEM\AMD `
  --retail .\Retail\whql-amd-software-adrenalin-edition-26.11.2-win11-a.exe

# Diff NVIDIA and export a reusable OEM profile
dotnet run --project src/DriverTuner.Cli -- diff `
  --vendor nvidia `
  --oem .\OEM\NVDIA `
  --retail .\Retail\621.47-notebook-win10-win11-64bit-international-dch-whql.exe `
  --save-profile .\profiles\oem-nvidia.json
```

---

## CLI Reference

| Command | Description |
| :--- | :--- |
| `scan` | Detect active GPUs, AMD ACP audio co-processors, hardware IDs, INF sections, and service names. |
| `diff --vendor <amd\|nvidia> --oem <path> --retail <path>` | Extract (if needed) and compare OEM vs. Retail INF tuning deltas. Supports `--hwid` and `--save-profile`. |
| `drift <profile.json>` | Evaluate a saved OEM profile against the live Windows Registry (`Synced`, `Missing`, `Drifted`). |
| `snapshot-save [--label <name>] [--out <file>]` | Capture a read-only baseline snapshot of live GPU registry keys and NVAPI DRS values. |
| `snapshot-diff <baseline.snapshot.json> [--vendor <amd\|nvidia\|all>]` | Diff a saved live snapshot against the current system state. |
| `check-ext <oem-dir>` | Discover OEM Extension INFs and run WHQL `.cat`, HWID, and DriverStore conflict pre-flight checks. |
| `drs` | Read curated NVIDIA Global Base Profile settings via `nvapi64.dll`. |

Run `dotnet run --project src/DriverTuner.Cli -- help` for full usage details.

---

## Architecture

DriverTuner follows a **Deep Core + Thin Adapters** design: all domain logic, INF parsing, safety classification, atomic persistence, and apply transactions live in `DriverTuner.Core`, shared by both the WPF desktop application and the CLI.

```text
DriverTuner/
├── src/
│   ├── DriverTuner.Core/           # Shared domain & workflow engine
│   │   ├── Applier/                # Safe apply pipeline, watchdog & system effects
│   │   ├── DiffEngine/             # Base + Extension INF & live snapshot diffing
│   │   ├── ExtensionInf/           # WHQL pre-flight checks & pnputil staging
│   │   ├── Extraction/             # 7-Zip / tar.exe SFX & DriverStore extraction
│   │   ├── Hardware/               # GPU & AMD ACP audio detection
│   │   ├── InfParser/              # INF parser & package catalog
│   │   ├── Infrastructure/         # Registry, process, atomic file & selector seams
│   │   ├── Models/                 # Profiles, diffs, backups & live snapshots
│   │   ├── NvidiaDrs/              # Official NVAPI DRS wrapper
│   │   ├── Profiles/               # Profile persistence & drift evaluation
│   │   ├── Registry/               # Backup, restore & strict registry codec
│   │   ├── Safety/                 # Blocklist, whitelist & escalation presets
│   │   └── Workflow/               # DriverTunerWorkspace application facade
│   ├── DriverTuner.App/            # WPF-UI Fluent desktop client (Dark Mica, MVVM)
│   │   ├── Dialogs/                # 15-second auto-revert watchdog dialog
│   │   ├── Infrastructure/         # WPF interaction seam adapter
│   │   ├── ViewModels/             # MainViewModel, DiffWorkspaceViewModel, SnapshotsToolsViewModel
│   │   └── Views/                  # HomeView, HistoryView, AdvancedView
│   └── DriverTuner.Cli/            # Scriptable CLI analyzer sharing DriverTuner.Core
├── tests/
│   └── DriverTuner.Core.Tests/     # xUnit suite (Core + Presentation ViewModels)
├── docs/
│   ├── assets/                     # Brand assets & documentation media
│   └── OEM_VS_RETAIL_DIFF.md       # Real hardware validation report
├── PRODUCT.md                      # Product vision, audience & constraints
├── DESIGN.md                       # Fluent Dark Mica design system & tokens
├── GLOSSARY.md                     # Canonical architecture & domain terminology
└── DriverTuner.sln
```

### Technology Stack

| Layer | Technology |
| :--- | :--- |
| **Runtime & Language** | .NET 10 (`net10.0-windows`, x64), C# with nullable reference types enabled |
| **Desktop UI** | WPF + WPF-UI 3.0.5 (Windows 11 Fluent, Dark Mica) |
| **CLI** | .NET Console Host sharing `DriverTuner.Core` |
| **Windows Integrations** | Win32 Registry, `cfgmgr32.dll`, `srclient.dll`, `nvapi64.dll`, `pnputil` |
| **Testing** | xUnit 2.9.3 with deterministic in-memory Registry, Process, and SystemEffects fakes |

### Local Data Storage

All persistence uses atomic temp-file replacement so an unexpected power loss or crash cannot corrupt profiles or backups.

| Data | Default Path | Format |
| :--- | :--- | :--- |
| OEM Profiles | `%APPDATA%\DriverTuner\profiles\` | JSON (scoped per subsystem/hardware ID) |
| Backups & Rollback | `%APPDATA%\DriverTuner\backups\` | JSON manifest + clickable `.reg` revert script |
| Live Snapshots | `%APPDATA%\DriverTuner\snapshots\` | Read-only baseline (`*.snapshot.json`) |
| Extraction Cache | `%TEMP%\DriverTunerExtract\` | Disposable unpacked driver INFs |

---

## Testing & Hardware Validation

### Automated Test Suite

```powershell
dotnet test DriverTuner.sln
```

The xUnit test suite currently contains **46 deterministic tests** covering INF parsing, Base + Extension merging, OEM vs. Retail diffing, safety classification, dual-GPU targeting, atomic file persistence, fail-closed backup reads, watchdog rollback, and WPF ViewModel orchestration—all executed against in-memory seams with zero side effects on the host OS.

### Real Hardware Validation

Full end-to-end validation has been documented on an Acer hybrid laptop (`SUBSYS_17581025`, Windows 11 Build `26300`) in [docs/OEM_VS_RETAIL_DIFF.md](docs/OEM_VS_RETAIL_DIFF.md):

| Hardware | OEM Baseline | Retail Driver Verified |
| :--- | :--- | :--- |
| **AMD Radeon Graphics (Rembrandt)** | `32.0.11038.15002` + `amduw23e.inf` | Adrenalin `26.11.2` WHQL |
| **AMD Audio Co-Processor (ACP)** | `amdacpbusext.inf` (`ACP_6_0`) | Adrenalin `26.11.2` WHQL |
| **NVIDIA GeForce RTX 3050 6GB Laptop** | `31.0.15.5176` (`551.76`) | Game Ready `621.47` WHQL |

---

## Documentation

| Document | Purpose |
| :--- | :--- |
| [PRODUCT.md](PRODUCT.md) | Product intent, target users, positioning, and binding constraints. |
| [DESIGN.md](DESIGN.md) | Dark Mica design system, color tokens, typography, and layout rules. |
| [GLOSSARY.md](GLOSSARY.md) | Canonical modules, seams, and domain vocabulary. |
| [docs/OEM_VS_RETAIL_DIFF.md](docs/OEM_VS_RETAIL_DIFF.md) | Real-hardware OEM vs. Retail diff report and live registry verification. |

---

## Scope & Limitations

- **Platform:** Targets Windows 11 x64 exclusively (Windows 10 and ARM64 are not supported).
- **Theme:** Ships with a Windows 11 Dark Mica theme; light and High Contrast themes are not yet implemented.
- **Extension INF Staging:** Remains experimental—always verify `.cat` WHQL signatures and Hardware ID matches before staging.
- **OEM Coverage:** Most thoroughly validated on Acer hybrid AMD/NVIDIA hardware (`SUBSYS_17581025`). Other OEMs should be tested with backups and System Restore enabled.

---

## Contributing

Contributions are welcome. Before opening a pull request:

1. Fork the repository and create a focused feature branch.
2. Preserve all [Safety Model](#safety-model) invariants (registry and official APIs only, no binary modification, zero runtime network/telemetry calls).
3. Add or update unit tests in `tests/DriverTuner.Core.Tests` for any behavior change.
4. Verify a clean build and test run:
   ```powershell
   dotnet build DriverTuner.sln -warnaserror
   dotnet test DriverTuner.sln
   ```
5. Include your laptop OEM model, tested driver versions, and safety impact in the pull request description.

---

## License

No open-source license file is currently included in this repository; all rights are reserved by the author unless a `LICENSE` file is added.

---

<div align="center">
<sub>DriverTuner is an independent open-source utility and is not affiliated with AMD, NVIDIA, Microsoft, or any laptop manufacturer.</sub>
</div>
