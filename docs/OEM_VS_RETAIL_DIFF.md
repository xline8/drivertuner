# Real Hardware Diff Report: Acer OEM (`SUBSYS_17581025`) vs Retail WHQL

Direct read-only analysis of the OEM driver packages in `OEM/` against retail WHQL installers in `Retail/`, cross-checked against the live Windows Registry on an **Acer `Sportage_RBH` (`SUBSYS_17581025`)** hybrid laptop.

---

## 1. Detected Hardware Identity

| Device | Hardware ID | Active OEM Driver | Tested Retail Driver |
| :--- | :--- | :--- | :--- |
| **AMD Radeon(TM) Graphics** (Rembrandt) | `PCI\VEN_1002&DEV_1681&SUBSYS_17581025&REV_C9` | `32.0.11038.15002` (`u0411422.inf` + `amduw23e.inf`) | `26.11.2` (`u0206089.inf`, **no Extension INF**) |
| **AMD Audio Co-Processor (ACP)** | `PCI\VEN_1022&DEV_15E2&SUBSYS_17581025&REV_60` | `amdacpbusext.inf` (`ACP_6_0`) | `amdacpbusext.inf` (**does not match `17581025`**) |
| **NVIDIA GeForce RTX 3050 6GB Laptop GPU** | `PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025` | `31.0.15.5176` / `551.76` (`nvacegpu.inf`, `Section138`) | `621.47` (`nvaci.inf`, `Section143`/`Section144`) |

---

## 2. Key AMD Findings (`32.0.11038.15002` OEM vs `26.11.2` Retail)

### A. Root Cause: Missing Acer Extension INF (`amduw23e.inf`)
AMD's OEM package isolates all Acer laptop-specific tuning inside a **DCH Extension INF** (`amduw23e.inf`, `Class=Extension`, `ExtensionId={07A2A561-D001-4503-B239-EF2FE0379EFB}`). Retail `26.11.2` omits this Extension INF, leaving **19 tuning keys missing or reverted to generic AMD defaults**:

#### Missing in Retail (OEM-Only from `amduw23e.inf`)
| Registry Key (`HKR`) | OEM Value | Category | Significance |
| :--- | :--- | :--- | :--- |
| `GXODisablePFREQCHG` | `0x1` | Power & Clocks | Disables specific pixel-clock/power-state frequency switching |
| `DisableFBCSupport` | `0x1` | Display & Panel | Disables Frame Buffer Compression |
| `DalMonitorSpecificDrrOverride` | `REG_BINARY` (204B) | Display & Panel | Acer built-in eDP Dynamic Refresh Rate timing override |
| `DP_NotSendingLTMessage` | `0x1` | Display & Panel | DisplayPort link training compatibility quirk |
| `DalDetectRequireHpdHigh` | `0x0` | Display & Panel | External monitor Hot-Plug Detect timing behavior |
| `DalWirelessDisplaySupport` | `0x1` | Display & Panel | Miracast / Wireless Display support |
| `DFP_AddHDTVPixelFormats` | `0x1` | Display & Panel | HDTV pixel format list |
| `DigitalHDTVDefaultUnderscan` | `0x0` | Display & Panel | Disables default HDTV underscan |
| `DALRULE_ALLOWMONITORRANGELIMITMODES` | `0x1` | Display & Panel | Monitor range-limit display modes |
| `DALRULE_ALLOWNONDDCCRTALLMODESUPTO1024x768` | `0x1` | Display & Panel | Non-DDC fallback mode support |
| `KMD_DisableAspectRatioSupport` | `0x1` | Display & Panel | KMD aspect-ratio scaling behavior |
| `SUPPORTHPDMISSINGDVI` | `0x1` | Display & Panel | DVI/HDMI missing-HPD tolerance |
| `EnableCRTDDCPolling` / `CRTDDCPollingPeriod` | `0x1` / `0x7d0` (2000ms) | Hybrid & OEM | DDC display polling interval |
| `PP_UserVariBrightLevel` / `Dal_UserVariBrightLevel` | `0x3` | Power & Clocks | Manufacturer default Vari-Bright level |
| `ATIFSpecificSupport` | `0x1` | Hybrid & OEM | Laptop ACPI ATIF integration |
| `UMD\EPVD` | `0x1` | Hybrid & OEM | OEM UMD flag |

#### Changed in Retail (Modified vs `amduw23e.inf`)
| Registry Key (`HKR`) | OEM Value | Retail Value | Category |
| :--- | :--- | :--- | :--- |
| `AllowRSOverlay` | `false` | `true` | Display & Panel (Adrenalin in-game overlay default) |
| `DalAllowAutoVSROnEmbeddedDisplay` | `0x0` | `0x1` | Display & Panel |
| `InitDelay` | `0x3c` (60) | `0x14` (20) | Display & Panel (panel initialization delay) |
| `BDE8A7E97EEFDAEFFD36` | `75,52,08,8D` | `78,D3,08,AD` | Display & Panel (panel backlight/timing quirk) |

### B. Audio Extension Finding (`amdacpbusext.inf`)
- OEM `amdacpbusext.inf` explicitly matches `PCI\VEN_1022&DEV_15E2&SUBSYS_17581025&REV_60` (`ACP_6_0`).
- Retail `26.11.2` `amdacpbusext.inf` does **not** match `SUBSYS_17581025`.

### C. Keys Enforced by the Strict Blocklist (Observed in AMD Diff)
- All build-versioned DLL/JSON paths (`%13%\B410510\...` vs `%13%\B026794\...`): `D3DVendorName*`, `OpenGL*`, `UserModeDriverName*`, `UserModeDListDriverName*`, `Vulkan*`, `CheckRegistration`, `DalDCELogFilePath`, `CopyToVmOverwrite*`, `HKCR\...\CLSID\*`, `HKLM\Software\Classes\CLSID\*`.
- Driver version/build metadata: `CommitHash`, `DriverBuildNumber`, `ReleaseVersion`, `RadeonSoftwareVersion`, `FireproSoftwareVersion`, `FireproSoftwareEdition`.
- Retail AMD service names append a build-specific suffix (`amduw23g-206089-9b4af6e9` vs `amduw23g`), so `DiffEngine` normalizes service names before comparing.

---

## 3. Key NVIDIA Findings (`551.76` OEM vs `621.47` Retail)

### A. Multi-Target OS Sections in `nvaci.inf`
In Retail `621.47` (`nvaci.inf`), `PCI\VEN_10DE&DEV_25AC&SUBSYS_17581025` appears under two OS targets:
- `NVIDIA_Devices.NTamd64.10.0...17134` -> `Section143`
- `NVIDIA_Devices.NTamd64.10.0...26200` -> `Section144` (Windows 11 24H2/25H2+)

`InfSectionWalker` selects the highest OS target matching the active Windows build.

### B. Concrete OEM vs Retail Deltas (`Section138` vs `Section144`)
- **Preserved in Retail:** `nvaci.inf` retains most Acer `DEV HKR` quirks (`VarBusLinkWidth = 0`, `Rm628700 = 1`, `FeatureControl = 0x200`, `EnableCoprocPowerControl = 0`, `DitherAlgo6 = 3`, `DitherAlgo8 = 3`, `MonitorCapabilityList`).
- **Changed or missing in Retail:**
  1. **`HKR\NV_Modes`** shifts from the full OEM mode table `{*}SHV 1280x720... 1920x1080...` to `{*}S 640x480...` (Display & Panel).
  2. **`nvlddmkm` Service Registry Relocation:** OEM `551.76` writes under `Services\nvlddmkm\<Subkey>`, whereas Retail `621.47` writes under `Services\nvlddmkm\Parameters\<Subkey>`. After normalization:
     - **`FTS\EnableDDC15`**: OEM = `0x0` vs Retail = `0x1` (changed — Display Feature Test Switch)
     - **`FTS\EnableDDC125`**: OEM = `0x1` (missing in Retail)
     - **`FTS\EnableGR881`, `EnableGR1128`, `EnableGR1407`, `EnableGR2351`**: OEM = `0x1` (placed in *Unclassified opt-in*)
     - **`Global\OEM\WhiteList`**: `acerregistrationbackgroundtask.exe, epowerbutton_nb.exe`
     - **`Global\NVTweak\NoPages`**: `0x40120558` (moved to `NVTweak_1` in Retail)
  3. **Optional Manual Overrides & NVAPI DRS:** DriverTuner also exposes optional, off-by-default manual overrides (`OverlayTestMode = 5`, `EnableUlps = 0`, `VarBusLinkWidth = 0`, PowerMizer controls) alongside safe **NVIDIA Base Profile (DRS)** reading/writing via `nvapi64.dll`.
