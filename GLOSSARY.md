# DriverTuner Glossary

Canonical domain and architecture vocabulary for `DriverTuner`.

## Architecture Terms

- **Module:** A cohesive implementation unit inside `DriverTuner.Core` (e.g. `DriverTunerWorkspace`, `ExtensionInfManager`, `SafeTuningApplier`, `TuningDeltaComparer`).
- **Interface:** The narrow public contract a module exposes — also its primary test surface.
- **Depth (Deep / Shallow):** A deep module hides substantial implementation behind a narrow interface; a shallow module exposes an interface nearly as wide as its implementation.
- **Seam:** An explicit substitution point backed by two real adapters (production OS adapter + deterministic in-memory test adapter).
- **Adapter:** A concrete implementation sitting behind a seam (`Win32RegistryStore` / `InMemoryRegistryStore`, `Win32SystemEffects` / `FakeSystemEffects`, `OsProcessRunner` / `ScriptedProcessRunner`, plus CLI and WPF presentation adapters).
- **Leverage:** How many callers or untested paths improve when one seam or deep module is introduced.
- **Locality:** Keeping every concern of one domain concept inside one module rather than scattering it across files.

## Domain Terms & Seams

- **DriverTuner Workspace (`DriverTunerWorkspace`):** The deep Core workflow module that owns internal module composition and exposes coarse-grained domain workflows to both CLI and WPF adapters.
- **Registry Store Seam (`IRegistryStore`):** Isolates all Windows Registry reads, writes, deletes, and subtree enumeration behind `Win32RegistryStore` (production) and `InMemoryRegistryStore` (tests). Pure value encoding lives in `RegistryCodec`.
- **System-Effect Seam (`ISystemEffects`):** Isolates Windows System Restore Points (`srclient.dll`), display adapter restarts (`cfgmgr32.dll`), and Watchdog countdown timing behind `Win32SystemEffects` (production) and `FakeSystemEffects` (tests).
- **Process-Execution Seam (`IProcessRunner`):** Isolates external tool invocations (`7z`, `tar`, `pnputil`, `powershell`) using `ArgumentList` behind `OsProcessRunner` (production) and `ScriptedProcessRunner` (tests).
- **OEM Delta:** Registry values present in an OEM driver package (Base INF + DCH Extension INF) or OEM Live Snapshot that are missing or changed in a Retail WHQL driver.
- **Delta Comparison Module (`TuningDeltaComparer`):** Single in-process implementation computing normalized OEM Deltas, safety classifications, and deterministic ordering for both INF diffing and Live Snapshot diffing.
- **Safety Policy Module (`SafetyClassifier`):** Pure policy enforcing the **Strict Blocklist** (driver paths, versions, COM/MFT registrations) and **Curated Whitelist** (Paranoid-Default: unclassified keys default to *Advanced* opt-in).
- **Escalation Preset Catalog (`EscalationPresetCatalog`):** Static catalog of opt-in troubleshooting packs (*AMD Stutter Pack*, *NVIDIA Static-Flicker Pack*) and the harmless Watchdog self-test item.
- **Extension INF Module (`ExtensionInfManager`):** Single cohesive module owning OEM DCH Extension INF discovery, WHQL `.cat` signature pre-flight checks, DriverStore conflict detection, `pnputil` staging, and rollback.
- **Live Snapshot (`LiveRegistrySnapshot`):** A read-only capture of live GPU Display Class keys, normalized kernel service keys, system display keys (`GraphicsDrivers`/`Dwm`), and NVAPI DRS Base Profile settings.
- **Drift Report (`DriftReport`):** Comparison of a saved `DriverProfile` against the live Registry and active driver versions, identifying *Synced*, *Missing*, and *Drifted* keys.
- **Watchdog Session (`WatchdogSession`):** Post-apply countdown state machine that automatically reverts the Registry backup and restarts affected display adapters if the user does not confirm stability before timeout.
- **Watchdog Confirmation Seam (`IWatchdogPrompter`):** Narrow seam inside `DriverTunerWorkspace.ExecuteApplyTransactionAsync` separating Core's indivisible apply-backup-watchdog-finalize transaction from interactive UI or test confirmation adapters.
- **UI-Interaction Seam (`IAppInteractionSeam`):** WPF presentation seam isolating dialogs, file/folder pickers, explorer launch, watchdog prompts, and view navigation behind `WpfAppInteractionAdapter`.
- **Workspace File Store (`WorkspaceFileStore`):** Atomic temp-file-and-replace persistence module shared by `ProfileManager`, `LiveSnapshotService`, and `RegistryBackupService`.
- **INF Package Catalog (`InfPackageCatalog`):** Unified in-process module owning recursive `*.inf` scanning, `PciHardwareId` specificity matching, extension deduplication, and parse-warning collection.
- **GPU Selector (`GpuSelector`):** Canonical adapter selection policy matching by `PciHardwareId` specificity on multi-GPU same-vendor systems before falling back to vendor.
- **Registry Scopes (`RegistryScopes`):** Canonical logical scope and root tokens (`DEV`, `SYS`, `SVC:`, `HKR`, `HKLM`) shared across INF parsing, snapshots, safety classification, and target resolution.
