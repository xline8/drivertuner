<div align="center">

# DriverTuner

**Keep your laptop's OEM GPU tuning when you upgrade to newer retail WHQL drivers.**

A native Windows 11 desktop app and CLI that extracts OEM-specific GPU tuning and safely re-applies it to newer AMD and NVIDIA drivers without modifying signed driver binaries.

[![Platform: Windows 11](https://img.shields.io/badge/platform-Windows%2011-0078D6?logo=windows11&logoColor=white)](#)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)](#)
[![C#](https://img.shields.io/badge/C%23-latest-239120?logo=csharp&logoColor=white)](#)
[![WPF](https://img.shields.io/badge/WPF-WPF--UI%203.0.5-68217A?logo=windows&logoColor=white)](#)
[![Safety: registry only](https://img.shields.io/badge/safety-registry%20only-2EA043)](#safety-model)
[![Tests: xUnit](https://img.shields.io/badge/tests-xUnit-512BD4)](#testing)

[Features](#features) |
[Safety model](#safety-model) |
[How it works](#how-it-works) |
[Getting started](#getting-started) |
[CLI reference](#cli-reference) |
[Documentation](#documentation)

</div>

---

Laptop manufacturers ship panel timings, DisplayPort and HDMI quirks, Vari-Bright defaults, and hybrid power settings inside outdated OEM drivers or DCH Extension INFs. Installing a newer retail WHQL driver can silently drop or reset those values, which leads to stutter, flicker, or display glitches.

DriverTuner extracts those OEM-specific deltas once, lets you review every setting in plain English, and helps you safely re-apply them after each driver update. All tuning stays inside the Windows Registry and official vendor APIs, so signed driver files remain untouched and Secure Boot stays enabled.

> [!IMPORTANT]
> DriverTuner writes Windows GPU registry values and may restart display adapters. Use it at your own risk. Every apply creates a backup and an emergency `.reg` revert script, and the app offers a 15-second auto-revert watchdog. Keep a recovery path available when testing on new hardware.

## Table of Contents

- [Features](#features)
- [Safety model](#safety-model)
- [How it works](#how-it-works)
- [Project structure](#project-structure)
- [Tech stack](#tech-stack)
- [Getting started](#getting-started)
  - [Prerequisites](#prerequisites)
  - [Build](#build)
  - [Run the desktop app](#run-the-desktop-app)
  - [Run the CLI](#run-the-cli)
- [CLI reference](#cli-reference)
- [Data locations](#data-locations)
- [Testing](#testing)
- [Real hardware validation](#real-hardware-validation)
- [Documentation](#documentation)
- [Roadmap and limitations](#roadmap-and-limitations)
- [Contributing](#contributing)
- [License](#license)
- [Acknowledgments](#acknowledgments)

## Features

| Area | What it does |
| :--- | :--- |
| **Signature-safe by design** | Never modifies `.inf`, `.sys`, or `.dll` files and never breaks WHQL digital signatures. Tuning stays in the Windows Registry and NVIDIA's official NVAPI. Secure Boot and kernel anti-cheat remain intact. |
| **Extraction without extra dependencies** | Accepts AMD and NVIDIA `.exe` installers directly, extracted folders, and `DriverStore` packages. Uses 7-Zip when available and falls back to the built-in Windows 11 `tar.exe` by slicing the 7-Zip SFX header. |
| **OEM vs Retail diff engine** | Merges the Base INF with DCH Extension INFs such as Acer's `amduw23e.inf`. Picks the highest matching OS target, normalizes versioned AMD service names, and handles NVIDIA `nvlddmkm` 560+ and 600+ `Parameters\` relocations. |
| **Paranoid-default safety engine** | A strict blocklist rejects binary paths, `CLSID`, `MediaFoundation`, and driver version metadata. A curated whitelist is enabled by default. Unclassified OEM keys stay unchecked under *Unclassified (opt-in)*. |
| **Fail-safe apply pipeline** | Writes a JSON backup and a clickable emergency `.reg` revert script before every change, optionally creates a Windows System Restore Point, restarts the display adapter live when possible, and opens a 15-second auto-revert confirmation dialog. |
| **Home dashboard and drift detection** | Detects when a newer retail driver overwrites OEM settings. Shows `Active`, `Missing`, or `Changed` per item, supports per-GPU select and clear actions, search filtering, one-click apply, and rollback. |
| **NVIDIA Global Profile via NVAPI** | Reads and updates NVIDIA Base Profile settings through `nvapi64.dll` without touching binary `nvdrsdb*.bin` files. |
| **OEM Extension INF support (experimental)** | Pre-flight checks for `.cat` WHQL signatures, hardware ID matches, and `pnputil` `ExtensionId` conflicts, plus one-click install and remove for signed OEM display and audio Extension INFs. |

## Safety model

DriverTuner is built around a small set of non-negotiable safety rules.

- **Registry and official APIs only.** No binary patching, no test signing, no modified driver packages.
- **Blocklist first.** Driver binary paths, build metadata, COM and CLSID registrations, and MediaFoundation keys are rejected and re-checked at apply time.
- **Whitelist by default.** Only curated Display and Panel, Power and Clocks, and Hybrid and OEM keys are enabled initially. Everything else is explicit opt-in.
- **Backup before write.** Each apply stores a JSON manifest with the previous values plus an emergency `.reg` file that can be double-clicked to revert.
- **Optional restore point.** The app can create a Windows System Restore Point before applying changes.
- **Live display restart when possible.** `cfgmgr32.dll` is used to restart the affected display adapter so many changes take effect without a reboot.
- **15-second watchdog.** After applying, a topmost dialog counts down and automatically reverts the backup if you do not confirm stability. `Esc`, `Alt+F4`, timeout, or `Revert now` all roll back immediately.
- **Reboot-aware.** Keys that require a reboot (`MPO`, `DWM`, service changes) are separated from keys that can be restarted live (`HKR`).

## How it works

1. **Detect hardware.** Reads active display adapters, audio co-processors, hardware IDs, driver versions, INF paths, and service names.
2. **Extract packages.** Unpacks retail installers when needed, scans folders, or reads `DriverStore` packages.
3. **Parse INF files.** Walks the Base INF and any DCH Extension INF, selects the best OS target, and resolves registry scopes (`HKR`, `HKLM`, `DEV`, `SYS`, `SVC:`).
4. **Compare OEM against Retail.** Produces normalized deltas for values that are missing or changed in the newer driver.
5. **Classify risk.** Assigns each delta to `Recommended`, `Advanced`, or `Blocked` using the safety policy.
6. **Review and apply.** The app shows readable descriptions alongside the raw registry path and OEM/Retail values.
7. **Back up, apply, and verify.** Writes the backup, applies selected values, restarts the adapter when safe, and runs the watchdog countdown.

## Project structure

```text
DriverTuner/
├── src/
│   ├── DriverTuner.App/                 # WPF-UI desktop app (MVVM, Dark Mica)
│   │   ├── Dialogs/                     # Watchdog confirmation dialog
│   │   ├── Infrastructure/              # WPF interaction adapter
│   │   ├── ViewModels/
│   │   └── Views/                       # Home, History, Advanced
│   ├── DriverTuner.Cli/                 # Command-line analyzer
│   │   └── Program.cs
│   └── DriverTuner.Core/                # Shared domain and workflow layer
│       ├── Applier/                     # Safe apply pipeline and system effects
│       ├── DiffEngine/                  # INF and live snapshot diffing
│       ├── ExtensionInf/                # OEM Extension INF checks and staging
│       ├── Extraction/                  # EXE, folder, and DriverStore extraction
│       ├── Hardware/                    # GPU and audio detection
│       ├── InfParser/                   # INF document and package catalog
│       ├── Infrastructure/              # Registry, process, file, and ID seams
│       ├── Models/                      # Profiles, backups, diffs, snapshots
│       ├── NvidiaDrs/                   # NVAPI DRS service
│       ├── Profiles/                    # Profile persistence and drift
│       ├── Registry/                    # Backup and restore
│       ├── Safety/                      # Blocklist, whitelist, presets
│       └── Workflow/                    # DriverTunerWorkspace facade
├── tests/
│   └── DriverTuner.Core.Tests/          # xUnit tests for Core and presentation
├── docs/
│   └── OEM_VS_RETAIL_DIFF.md            # Real hardware diff report
├── PRODUCT.md                           # Product intent and constraints
├── DESIGN.md                            # Design system and UI tokens
├── GLOSSARY.md                          # Domain and architecture vocabulary
├── DriverTuner.sln
└── README.md
```

`OEM/`, `Retail/`, and `.work/` are local input and scratch folders. They are excluded from source control because they contain large driver binaries.

## Tech stack

| Layer | Technology |
| :--- | :--- |
| Runtime | .NET 10 (`net10.0-windows`), x64 |
| Language | C# with nullable reference types |
| Desktop UI | WPF with WPF-UI 3.0.5 (Fluent, Dark Mica) |
| CLI | .NET console app sharing `DriverTuner.Core` |
| Tests | xUnit 2.9.3 and Microsoft.NET.Test.Sdk 17.12.0 |
| Windows APIs | Win32 Registry, `cfgmgr32.dll`, `srclient.dll`, `nvapi64.dll`, `pnputil` |
| Extraction | 7-Zip when present, built-in `tar.exe` fallback |
| Architecture | Deep Core module with adapters for Win32, CLI, and WPF |

## Getting started

### Prerequisites

- **Windows 11 x64** (the project targets `net10.0-windows`).
- **.NET 10 SDK** with the Windows Desktop workload.
- **Administrator rights** for the desktop app. It requests elevation through `requireAdministrator`.
- **7-Zip (optional).** Without it, extraction uses the built-in Windows 11 `tar.exe`.
- **System Restore (optional).** Enable it if you want restore points before applies.

### Build

Open PowerShell at the repository root:

```powershell
# Restore and build the full solution
dotnet restore DriverTuner.sln
dotnet build DriverTuner.sln -c Release

# Run the test suite
dotnet test DriverTuner.sln
```

### Run the desktop app

```powershell
dotnet run --project src/DriverTuner.App
```

The app opens with a UAC prompt because it reads and writes GPU registry keys under `HKLM`. The default window is `1180x780` with a minimum size of `740x600`.

A typical first run:

1. Open **Advanced > Build profile**.
2. Point the OEM source at your OEM driver folder or `DriverStore` package.
3. Point the retail source at the newer WHQL `.exe` or extracted folder.
4. Run the comparison, review the recommended settings, and save the profile.
5. After installing a newer driver, open **Home**, check the drift status, select what to restore, and apply with the watchdog enabled.

### Run the CLI

```powershell
# Detect GPUs, audio devices, driver versions, and hardware IDs
dotnet run --project src/DriverTuner.Cli -- scan

# Diff an OEM package against a retail AMD installer
dotnet run --project src/DriverTuner.Cli -- diff `
  --vendor amd `
  --oem .\OEM\AMD `
  --retail .\Retail\whql-amd-software-adrenalin-edition-26.11.2-win11-a.exe

# Diff NVIDIA and save a reusable profile
dotnet run --project src/DriverTuner.Cli -- diff `
  --vendor nvidia `
  --oem .\OEM\NVDIA `
  --retail .\Retail\621.47-notebook-win10-win11-64bit-international-dch-whql.exe `
  --save-profile .\profiles\acer-nvidia.json
```

## CLI reference

| Command | Purpose |
| :--- | :--- |
| `scan` | Detect active GPUs, AMD ACP audio, hardware IDs, and live driver information. |
| `diff --vendor <amd\|nvidia> --oem <path> --retail <path>` | Extract if needed and compare OEM vs Retail INF tuning deltas. Supports `--hwid` and `--save-profile`. |
| `check-ext <oem-dir>` | Discover OEM Extension INFs and run WHQL pre-flight checks. |
| `drs` | Read NVIDIA DRS Base Profile settings through `nvapi64.dll`. |
| `drift <profile.json>` | Compare a saved OEM profile against the live registry. |
| `snapshot-save [--label <name>] [--out <file>]` | Capture a read-only baseline of live registry keys and NVAPI DRS settings. |
| `snapshot-diff <baseline.snapshot.json> [--vendor <amd\|nvidia\|all>]` | Compare a saved baseline against the current live system. |

Run `dotnet run --project src/DriverTuner.Cli -- help` to print the built-in help.

## Data locations

| Data | Default location | Notes |
| :--- | :--- | :--- |
| OEM profiles | `%APPDATA%\DriverTuner\profiles\` | JSON profiles, one per subsystem or device. |
| Backups | `%APPDATA%\DriverTuner\backups\` | JSON manifests plus emergency `.reg` revert files. |
| Live snapshots | `%APPDATA%\DriverTuner\snapshots\` | Read-only registry and NVAPI baselines (`*.snapshot.json`). |
| Extraction cache | `%TEMP%\DriverTunerExtract\` | Temporary unpacked installers. |

All persistence uses atomic temp-file replacement so a crash cannot leave a half-written profile or backup.

## Testing

The test suite uses xUnit and covers INF parsing, diffing, safety classification, registry codec behavior, profile persistence, and watchdog behavior.

```powershell
dotnet test DriverTuner.sln
```

The tests use deterministic in-memory adapters for the registry, system effects, and process execution, so they do not modify the live system. Presentation view models are also covered through test adapters.

## Real hardware validation

The project includes a full read-only diff report on an Acer hybrid laptop (`SUBSYS_17581025`) in [docs/OEM_VS_RETAIL_DIFF.md](docs/OEM_VS_RETAIL_DIFF.md).

| Device | OEM driver | Retail driver tested |
| :--- | :--- | :--- |
| AMD Radeon Graphics (Rembrandt) | `32.0.11038.15002` with `amduw23e.inf` | `26.11.2` |
| AMD Audio Co-Processor (ACP) | `amdacpbusext.inf` (`ACP_6_0`) | `26.11.2` |
| NVIDIA GeForce RTX 3050 6GB Laptop GPU | `31.0.15.5176` / `551.76` | `621.47` |

The report documents 25 active OEM tuning settings with `Synced=25`, `Missing=0`, and `Drifted=0` after applying the profile. Results on other OEM models should be verified on the target machine.

## Documentation

| Document | Contents |
| :--- | :--- |
| [PRODUCT.md](PRODUCT.md) | Users, purpose, positioning, operating context, and binding constraints. |
| [DESIGN.md](DESIGN.md) | Dark Mica design system, color tokens, typography, and layout rules. |
| [GLOSSARY.md](GLOSSARY.md) | Canonical modules, seams, domain terms, and architecture vocabulary. |
| [docs/OEM_VS_RETAIL_DIFF.md](docs/OEM_VS_RETAIL_DIFF.md) | Real hardware OEM vs Retail diff report and registry verification. |

## Roadmap and limitations

- Windows 11 x64 is the only supported target. Windows 10 and ARM64 builds are not provided.
- The desktop app currently ships a dark-only Mica theme. A light theme and High Contrast theme are not binding requirements yet.
- Formal WCAG AA certification and screen-reader certification are not complete, although keyboard focus and Windows UI Automation properties are present.
- OEM Extension INF support is experimental. Always confirm the `.cat` signature and hardware ID match before staging.
- Validation is strongest on the documented Acer hybrid laptop. Other OEMs should be tested with backups and a restore point.
- The CLI and app require Administrator elevation for writes, display restarts, restore points, and `pnputil`.

## Contributing

Contributions are welcome. Before opening a pull request:

1. Fork the repository and create a focused branch.
2. Keep the safety invariants intact: registry and official APIs only, no binary modification, no hidden writes, and no telemetry or network calls at runtime.
3. Add or update tests for behavior changes.
4. Run `dotnet build DriverTuner.sln` and `dotnet test DriverTuner.sln`.
5. Describe the OEM model, driver versions, and safety impact in the pull request.

For larger changes, open an issue first so the approach can be discussed.

## License

No license file is currently included in this repository. All rights are reserved by the author unless a license is added. If you plan to redistribute the project or accept contributions, add a `LICENSE` file and update this section.

## Acknowledgments

- README structure and scaffolding were generated with [readme-ai](https://github.com/eli64s/readme-ai) and [readme-md-generator](https://github.com/kefranabg/readme-md-generator), then edited to match the project's actual architecture, safety model, and verified hardware results.
- Built with .NET, WPF, and [WPF-UI](https://github.com/lepoco/wpfui).
- NVIDIA Base Profile access uses the official NVAPI.
- Thanks to the maintainers of 7-Zip, xUnit, and the Windows driver tooling that makes read-only INF analysis possible.

---

<div align="center">
<sub>DriverTuner is an independent utility and is not affiliated with AMD, NVIDIA, Microsoft, or any laptop manufacturer.</sub>
</div>
