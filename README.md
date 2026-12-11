<div id="top"></div>

<div align="center">

<a href="#top">
  <img src="docs/assets/drivertuner-logo.png" alt="DriverTuner Logo" width="60%" />
</a>

<p align="center">
  <em>Preserve OEM laptop GPU tuning when upgrading to newer AMD and NVIDIA retail WHQL drivers.</em>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Windows%2011-x64-0078D6?style=flat-square&logo=windows11&logoColor=white" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 10" />
  <img src="https://img.shields.io/badge/C%23-WPF--UI%20Fluent-239120?style=flat-square&logo=csharp&logoColor=white" alt="C# WPF-UI" />
  <img src="https://img.shields.io/badge/Safety-Registry%20%26%20NVAPI%20Only-10B981?style=flat-square" alt="Registry and NVAPI Only" />
  <img src="https://img.shields.io/badge/xUnit-46%20Passing-0EA5E9?style=flat-square" alt="46 xUnit Tests Passing" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-F59E0B?style=flat-square" alt="MIT License" /></a>
</p>

<p align="center">
  <a href="#-overview">Overview</a> |
  <a href="#-features">Features</a> |
  <a href="#-safety-model">Safety Model</a> |
  <a href="#-getting-started">Getting Started</a> |
  <a href="#-cli-usage">CLI Usage</a> |
  <a href="#-project-structure">Project Structure</a> |
  <a href="#-testing">Testing</a>
</p>

</div>

---

> Native Windows 11 desktop application and CLI that diffs OEM GPU driver packages against newer retail WHQL installers, extracts manufacturer-specific registry deltas, and re-applies them safely after every driver update.

## 📍 Overview

Laptop manufacturers ship panel timings, DisplayPort/HDMI workarounds, Vari-Bright defaults, and hybrid power keys inside older OEM drivers and DCH Extension INFs. Installing a newer retail WHQL driver from AMD or NVIDIA frequently drops or overwrites those values, causing flicker, stutter, or broken sleep states.

DriverTuner extracts those OEM deltas once into a reusable profile and re-applies them after future driver upgrades. Every write stays strictly inside the Windows Registry and NVIDIA's official NVAPI (`nvapi64.dll`). Signed `.inf`, `.sys`, and `.dll` files are never modified, keeping WHQL signatures, Secure Boot, and kernel anti-cheat intact.

> [!IMPORTANT]
> DriverTuner writes under `HKLM` and can restart display adapters live. Every apply creates an atomic JSON backup and a clickable emergency `.reg` revert script first, then runs a 15-second confirmation watchdog that rolls back automatically if you do not confirm. Keep Windows System Restore enabled when testing on new hardware.

---

## ✨ Features

| Feature | Details |
| :--- | :--- |
| **OEM vs. Retail INF Diffing** | Merges Base INFs with DCH Extension INFs (e.g., `amduw23e.inf`), selects the highest matching Windows target, normalizes versioned AMD service names, and handles NVIDIA `nvlddmkm` 560+/600+ `Parameters\` path moves. |
| **Direct Package Extraction** | Accepts AMD and NVIDIA `.exe` installers, extracted folders, or live `DriverStore` packages. Uses 7-Zip when available and falls back to Windows 11's built-in `tar.exe` by slicing the 7-Zip SFX header. |
| **Three-Tier Key Classification** | Hard blocklist rejects binary paths, driver version metadata, COM/CLSID entries, and MediaFoundation keys. Curated display, power, and hybrid keys are enabled by default; unclassified OEM keys stay unchecked as opt-in. |
| **Drift Detection & Rollback** | Compares live registry values against saved profiles (`Active`, `Missing`, `Changed`), supports per-GPU or per-key selection, and restores any previous backup from History. |
| **NVIDIA Base Profile (NVAPI)** | Reads and updates curated NVIDIA Global Profile settings through `nvapi64.dll` without touching binary `nvdrsdb*.bin` files. |
| **Extension INF Pre-Flight *(Experimental)*** | Validates `.cat` WHQL signatures, active Hardware ID matches, and `pnputil` `ExtensionId` conflicts before staging or removing OEM display/audio Extension INFs. |

---

## 🛡️ Safety Model

DriverTuner never patches driver binaries, enables test signing, or repacks unsigned INFs. All changes are restricted to Windows Registry values and official NVAPI calls, and the application runs completely offline with zero telemetry or background services.

| Safeguard | Behavior |
| :--- | :--- |
| **Double-checked blocklist** | High-risk paths (binaries, versions, COM/CLSID, MediaFoundation) are filtered during diffing and rejected again before apply. |
| **Atomic backup before write** | Writes a JSON manifest and a double-clickable `.reg` revert script under `%APPDATA%\DriverTuner\backups\` before modifying any key. |
| **15-second watchdog** | Restarts the affected display adapter (`cfgmgr32.dll`) and opens a topmost countdown dialog. `Esc`, `Alt+F4`, clicking **Revert now**, or timeout restores the backup automatically. |
| **Reboot separation** | Keys requiring a reboot (`MPO`, `DWM`, service parameters) are kept separate from live-restartable display class (`HKR`) settings. |

---

## 🚀 Getting Started

### Prerequisites

| Requirement | Notes |
| :--- | :--- |
| **OS** | Windows 11 x64 (`net10.0-windows`) |
| **SDK** | [.NET 10 SDK](https://dotnet.microsoft.com/) with the Windows Desktop workload |
| **Privileges** | Administrator elevation for the WPF app (`requireAdministrator`) and write/restart actions. Read-only CLI commands run without elevation. |
| **7-Zip** | Optional. Falls back to Windows 11 built-in `tar.exe` when not installed. |

### Build

```powershell
dotnet restore DriverTuner.sln
dotnet build DriverTuner.sln -c Release -warnaserror
```

### Run the Desktop App

```powershell
dotnet run --project src/DriverTuner.App
```

1. Open **Advanced tools → Build profile**.
2. Select your OEM driver folder (or a `DriverStore` package) and the newer retail WHQL `.exe` or extracted folder.
3. Click **Compare**, review the delta list, and click **Save profile**.
4. After installing a newer retail driver, open **Home** to inspect drift and re-apply with the watchdog enabled.

---

## 💻 CLI Usage

The CLI is read-only (hardware detection, INF diffing, profile export, drift checks, live snapshots, and Extension INF pre-flight) and runs without Administrator elevation. Live registry apply and rollback use the desktop app (`DriverTuner.App`) so every write is guarded by the interactive 15-second screen watchdog.

```powershell
# Detect active GPUs, AMD ACP audio, driver versions, and hardware IDs
dotnet run --project src/DriverTuner.Cli -- scan

# Diff an OEM AMD package against a retail Adrenalin installer
dotnet run --project src/DriverTuner.Cli -- diff `
  --vendor amd `
  --oem .\OEM\AMD `
  --retail .\Retail\whql-amd-software-adrenalin-edition-26.11.2-win11-a.exe

# Diff NVIDIA and export a reusable profile
dotnet run --project src/DriverTuner.Cli -- diff `
  --vendor nvidia `
  --oem .\OEM\NVDIA `
  --retail .\Retail\621.47-notebook-win10-win11-64bit-international-dch-whql.exe `
  --save-profile .\profiles\oem-nvidia.json
```

<details>
<summary><strong>All CLI Commands</strong></summary>

| Command | Description |
| :--- | :--- |
| `scan` | Detect active GPUs, AMD ACP audio, hardware IDs, INF sections, and service names. |
| `diff --vendor <amd\|nvidia> --oem <path> --retail <path>` | Extract (if needed) and diff OEM vs. Retail INF tuning deltas. Supports `--hwid` and `--save-profile`. |
| `drift <profile.json>` | Compare a saved profile against live registry values (`Synced`, `Missing`, `Drifted`). |
| `snapshot-save [--label <name>] [--out <file>]` | Capture a read-only baseline of live GPU registry keys and NVAPI DRS values. |
| `snapshot-diff <baseline.snapshot.json> [--vendor <amd\|nvidia\|all>]` | Diff a saved snapshot against the current live system. |
| `check-ext <oem-dir>` | Run WHQL `.cat`, HWID, and DriverStore conflict checks on OEM Extension INFs. |
| `drs` | Read curated NVIDIA Global Base Profile settings via `nvapi64.dll`. |

Run `dotnet run --project src/DriverTuner.Cli -- help` for full argument details.

</details>

---

## 📁 Project Structure

```text
DriverTuner/
├── src/
│   ├── DriverTuner.Core/        # Shared domain engine (INF parser, diff, safety, applier, NVAPI)
│   ├── DriverTuner.App/         # WPF-UI Fluent desktop client (Dark Mica, MVVM)
│   └── DriverTuner.Cli/         # Scriptable CLI sharing DriverTuner.Core
├── tests/
│   └── DriverTuner.Core.Tests/  # 46 xUnit tests (Core + ViewModels using in-memory seams)
├── docs/
│   ├── assets/                  # Logo and documentation media
│   └── OEM_VS_RETAIL_DIFF.md    # Real hardware diff report (SUBSYS_17581025)
├── DriverTuner.sln
└── LICENSE
```

<details>
<summary><strong>Local Data Paths (Atomic Persistence)</strong></summary>

| Data | Default Path |
| :--- | :--- |
| OEM Profiles | `%APPDATA%\DriverTuner\profiles\` |
| Backups & `.reg` Revert Scripts | `%APPDATA%\DriverTuner\backups\` |
| Live Snapshots | `%APPDATA%\DriverTuner\snapshots\` |
| Extraction Cache | `%TEMP%\DriverTunerExtract\` |

All JSON and backup writes use atomic temp-file replacement.

</details>

---

## 🧪 Testing

```powershell
dotnet test DriverTuner.sln
```

The xUnit suite runs **46 deterministic tests** against in-memory registry, process, and system-effect adapters without touching the host OS.

### Verified Hardware

Full read-only diff and drift verification is documented in [docs/OEM_VS_RETAIL_DIFF.md](docs/OEM_VS_RETAIL_DIFF.md) on an Acer hybrid laptop (`SUBSYS_17581025`, Windows 11 Build `26300`):

| Device | OEM Baseline | Retail Driver Verified |
| :--- | :--- | :--- |
| AMD Radeon Graphics (Rembrandt) | `32.0.11038.15002` + `amduw23e.inf` | Adrenalin `26.11.2` WHQL |
| AMD Audio Co-Processor (ACP) | `amdacpbusext.inf` (`ACP_6_0`) | Adrenalin `26.11.2` WHQL |
| NVIDIA GeForce RTX 3050 6GB Laptop | `31.0.15.5176` (`551.76`) | Game Ready `621.47` WHQL |

---

## ⚠️ Limitations

DriverTuner targets Windows 11 x64 exclusively; Windows 10 and ARM64 builds are not provided. OEM Extension INF staging remains experimental, so always confirm `.cat` WHQL signatures and Hardware ID matches before staging. Primary hardware testing covers Acer hybrid AMD/NVIDIA hardware (`SUBSYS_17581025`); verify other OEM models with backups and System Restore enabled.

---

## 📝 License

Released under the [MIT License](LICENSE).

---

<div align="center">
  <sub>DriverTuner is an independent utility and is not affiliated with AMD, NVIDIA, Microsoft, or any laptop manufacturer.</sub>
  <br /><br />
  <a href="#top"><strong>Back to Top</strong></a>
</div>
