# Product

<!-- impeccable:product-schema 1 -->

## Platform

adaptive

## Users

- **Primary users:** Windows gaming-laptop enthusiasts running hybrid AMD and/or NVIDIA laptops who want to install the latest retail WHQL GPU drivers without losing manufacturer-specific display, panel, power, and hybrid-graphics tuning.
- **Situation & job:** Laptop manufacturers (e.g., Acer) ship critical panel timings, DisplayPort/HDMI quirks, Vari-Bright defaults, and hybrid power settings inside outdated OEM drivers or DCH Extension INFs. When users update to newer retail WHQL drivers from AMD or NVIDIA, those OEM registry settings disappear or reset—causing stutter, flicker, or display glitches. Users run DriverTuner to extract their laptop's OEM deltas into a reusable profile, inspect every setting in plain English, detect drift after driver updates, and safely re-apply or roll back tuning.

## Product Purpose

DriverTuner extracts laptop-specific GPU registry tuning from OEM driver packages (or live OEM snapshots) and migrates those settings safely onto newer retail WHQL drivers. Success means a laptop owner can stay on current AMD/NVIDIA retail drivers with zero broken panel/power behavior, full visibility into what changed, and instant, fail-safe recovery if anything looks wrong.

## Positioning

Unlike driver-modding tools that edit `.inf`, `.sys`, or `.dll` files (breaking WHQL digital signatures, tripping Riot Vanguard / anti-cheat, or requiring Test Signing / Secure Boot off), DriverTuner is **100% registry- and official-API-based (NVAPI DRS)**. Signed driver binaries remain completely untouched, keeping Secure Boot and kernel anti-cheat fully intact, backed by a paranoid-default whitelist/blocklist classifier, automatic backups + `.reg` revert scripts, Windows System Restore Points, and a 15-second screen-stability auto-revert watchdog.

## Operating Context

- **Runtime environment:** Native Windows 11 desktop application (`C# / .NET 10` + `WPF-UI Fluent`, x64) paired with a companion CLI (`DriverTuner.Cli`) sharing `DriverTuner.Core`. Requires UAC Administrator elevation (`requireAdministrator`) to read/write GPU Display Class & service registry keys, restart display adapters via `cfgmgr32.dll`, create restore points via `srclient.dll`, and invoke `pnputil` for optional signed Extension INFs.
- **Core user workflows:**
  1. **First-time profile creation:** Compare an OEM driver folder (or `DriverStore` package) against a retail WHQL `.exe` installer or extracted folder to produce a categorized OEM delta and save a reusable JSON profile (`%APPDATA%\DriverTuner\profiles\`).
  2. **Post-update maintenance (primary repeat loop):** Open Home after installing a newer retail driver, verify detected drift, review/select settings in plain English, and apply with automatic backup and 15-second screen confirmation.
  3. **Recovery & inspection:** Restore any prior backup with one click (or double-click an emergency `.reg` file), inspect activity logs, capture/compare live registry snapshots, adjust NVIDIA Base Profile via NVAPI, or optionally stage signed OEM Extension INFs.

## Capabilities and Constraints

- **Binding constraints:**
  - **100% Offline, Vanguard-Safe & Secure Boot-Safe:** Never modifies `.inf`, `.sys`, or `.dll` files and never breaks WHQL digital signatures. No telemetry, cloud dependency, or network calls required at runtime.
  - **Paranoid-Default Safety Policy:** Strict blocklist rejects driver binary paths, version/build metadata, COM/CLSID, and MediaFoundation registrations (re-verified at apply time). Only curated whitelist keys are enabled by default; unclassified OEM keys are opt-in under Advanced.
  - **Fail-Safe Apply Pipeline:** Every apply writes a JSON backup and clickable `.reg` revert script first, optionally creates a Windows System Restore Point, restarts display adapters live when possible, and runs a 15-second auto-revert confirmation dialog (`WatchdogDialog`) where timeout, cancel, or `Alt+F4` safely reverts.
  - **Zero-Dependency Installer Extraction:** Supports direct AMD/NVIDIA `.exe` WHQL installers using 7-Zip if installed or built-in Windows 11 `tar.exe` fallback, plus extracted folders and `DriverStore` scanning.
- **Open / undecided decisions:**
  - Windows Light theme and High Contrast theme support are not currently binding requirements (app currently ships dark-only Mica).
  - Formal WCAG AA / screen-reader certification is not yet a binding commitment, though basic keyboard focus and Windows UI Automation properties are already in place.

## Brand Commitments

- **Name:** DriverTuner
- **Language:** Everything in English—both the desktop app UI and project documentation (`README.md`, `docs/OEM_VS_RETAIL_DIFF.md`, guides, copy).
- **Voice & copy:** Plain, calm, honest English. Explain what each OEM setting actually does in everyday terms first, keeping raw registry key names and hex values secondary for transparency. Avoid marketing hype, fear-mongering, unverified diagnostic claims, internal jargon (e.g., "Safety Watchdog", "[Escalation]"), and em-dashes (`—`) in UI copy.

## Evidence on Hand

- **Real hardware validation:** [docs/OEM_VS_RETAIL_DIFF.md](docs/OEM_VS_RETAIL_DIFF.md) documents a live diff and registry verification on an Acer `Sportage_RBH` (`SUBSYS_17581025`) hybrid laptop (AMD Radeon Graphics Rembrandt `32.0.11038.15002` + `amduw23e.inf` vs Retail `26.11.2`; NVIDIA GeForce RTX 3050 6GB Laptop GPU `551.76` vs Retail `621.47`; AMD ACP audio `amdacpbusext.inf`), validating 25 active OEM tuning settings (`Synced=25, Missing=0, Drifted=0`).
- **Domain glossary & architecture:** [GLOSSARY.md](GLOSSARY.md) defines canonical modules, seams, and domain terms.
- **Automated tests:** `tests/DriverTuner.Core.Tests/` (30 passing unit tests covering INF parsing, diffing, safety classification, registry codec, profiles, and watchdog behavior).
- **Absences (do not fabricate):** No public user testimonials, external benchmarks, third-party press, pricing, or commercial licensing claims exist.

## Product Principles

1. **Never break trust or signatures:** Every tuning operation must stay within Windows Registry and official vendor APIs—never touch signed binaries, never hide what will be written.
2. **Safe by default, reversible in seconds:** Paranoid whitelisting, automatic backups, and the 15-second auto-revert timer make experimenting low-risk even if a display goes blank.
3. **Plain English first, raw truth one glance away:** Lead with human-readable intent ("Use laptop panel refresh rate table") and keep exact registry keys and OEM/retail values visible underneath for verification.
4. **Separate routine sync from power-user tools:** Keep the default post-update workflow fast and calm on Home, while isolating INF comparison, manual overrides, NVAPI controls, and Extension INFs inside Advanced.
5. **Honest defaults over magic:** Optional manual overrides stay unchecked by default and never silently piggyback on OEM profile applies.
