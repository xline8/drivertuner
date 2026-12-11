using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;

namespace DriverTuner.Core.Safety;

/// <summary>
/// Optional manual registry overrides (all off by default) and harmless screen-safety test key.
/// </summary>
public static class EscalationPresetCatalog
{
    public static List<TuningDeltaItem> GetKnownSystemTweaksCatalog() =>
    [
        CreateOptionalOverride(
            id: "OPT:SYS:DisableMPO",
            vendor: GpuVendor.Unknown,
            category: TuningCategory.SystemTweaks,
            scope: RegistryScopes.System,
            root: RegistryScopes.RootHklm,
            subKey: @"SOFTWARE\Microsoft\Windows\Dwm",
            valueName: "OverlayTestMode",
            oemValue: "0x5",
            retailValue: "not set",
            requiresReboot: true,
            title: "Disable Windows Multi-Plane Overlay (MPO)",
            description: "Turns off Windows DWM Multi-Plane Overlay globally (OverlayTestMode = 5). May slightly increase desktop compositor overhead."),

        CreateOptionalOverride(
            id: "OPT:AMD:DisableULPS",
            vendor: GpuVendor.Amd,
            category: TuningCategory.PowerAndClocks,
            scope: RegistryScopes.Device,
            root: RegistryScopes.RootHkr,
            subKey: string.Empty,
            valueName: "EnableUlps",
            oemValue: "0x0",
            retailValue: "0x1",
            requiresReboot: false,
            title: "Disable AMD Ultra Low Power State (ULPS)",
            description: "Keeps the AMD GPU out of ultra-low-power sleep (EnableUlps = 0). May slightly reduce battery life."),

        CreateOptionalOverride(
            id: "OPT:AMD:DisablePSR",
            vendor: GpuVendor.Amd,
            category: TuningCategory.DisplayAndPanel,
            scope: RegistryScopes.Device,
            root: RegistryScopes.RootHkr,
            subKey: string.Empty,
            valueName: "DalEnablePSR",
            oemValue: "0x0",
            retailValue: "driver default",
            requiresReboot: false,
            title: "Disable AMD Panel Self Refresh (PSR)",
            description: "Prevents the built-in panel from caching static frames locally (DalEnablePSR = 0). Uses slightly more battery on idle screens."),

        CreateOptionalOverride(
            id: "OPT:AMD:DisableStutterMode",
            vendor: GpuVendor.Amd,
            category: TuningCategory.PowerAndClocks,
            scope: RegistryScopes.Device,
            root: RegistryScopes.RootHkr,
            subKey: string.Empty,
            valueName: "StutterMode",
            oemValue: "0x0",
            retailValue: "driver default",
            requiresReboot: false,
            title: "Disable AMD StutterMode",
            description: "Disables aggressive memory power-gating state transitions on the AMD GPU (StutterMode = 0). May slightly raise idle power draw."),

        CreateOptionalOverride(
            id: "OPT:AMD:DisableKmdMpo",
            vendor: GpuVendor.Amd,
            category: TuningCategory.DisplayAndPanel,
            scope: RegistryScopes.Device,
            root: RegistryScopes.RootHkr,
            subKey: string.Empty,
            valueName: "KMD_EnableMPO",
            oemValue: "0x0",
            retailValue: "0x1",
            requiresReboot: false,
            title: "Disable AMD KMD Multi-Plane Overlay",
            description: "Turns off Multi-Plane Overlay specifically in the AMD display driver (KMD_EnableMPO = 0)."),

        CreateOptionalOverride(
            id: "OPT:NVIDIA:LockVarBusLinkWidth",
            vendor: GpuVendor.Nvidia,
            category: TuningCategory.PowerAndClocks,
            scope: RegistryScopes.Device,
            root: RegistryScopes.RootHkr,
            subKey: string.Empty,
            valueName: "VarBusLinkWidth",
            oemValue: "0x0",
            retailValue: "driver default",
            requiresReboot: false,
            title: "Lock NVIDIA PCIe link width",
            description: "Prevents dynamic PCIe lane downshifting on the NVIDIA GPU (VarBusLinkWidth = 0)."),

        CreateOptionalOverride(
            id: "OPT:NVIDIA:DisableDynamicPstate",
            vendor: GpuVendor.Nvidia,
            category: TuningCategory.PowerAndClocks,
            scope: RegistryScopes.Device,
            root: RegistryScopes.RootHkr,
            subKey: string.Empty,
            valueName: "EnableDynamicPstate",
            oemValue: "0x0",
            retailValue: "0x1",
            requiresReboot: false,
            title: "Disable NVIDIA dynamic P-State",
            description: "Keeps the NVIDIA GPU from switching P-States dynamically at idle (EnableDynamicPstate = 0). Increases idle power and heat."),

        CreateOptionalOverride(
            id: "OPT:NVIDIA:PowerMizerEnable",
            vendor: GpuVendor.Nvidia,
            category: TuningCategory.PowerAndClocks,
            scope: RegistryScopes.Device,
            root: RegistryScopes.RootHkr,
            subKey: string.Empty,
            valueName: "PowerMizerEnable",
            oemValue: "0x1",
            retailValue: "driver default",
            requiresReboot: false,
            title: "Enable PowerMizer profile control",
            description: "Unlocks manual PowerMizer AC clock control (PowerMizerEnable = 1). Pair with fixed clock table and AC level below."),

        CreateOptionalOverride(
            id: "OPT:NVIDIA:PerfLevelSrc",
            vendor: GpuVendor.Nvidia,
            category: TuningCategory.PowerAndClocks,
            scope: RegistryScopes.Device,
            root: RegistryScopes.RootHkr,
            subKey: string.Empty,
            valueName: "PerfLevelSrc",
            oemValue: "0x2222",
            retailValue: "driver default",
            requiresReboot: false,
            title: "Use fixed PowerMizer clock table",
            description: "Selects a fixed PowerMizer clock source (PerfLevelSrc = 0x2222). Requires PowerMizer profile control enabled."),

        CreateOptionalOverride(
            id: "OPT:NVIDIA:PowerMizerLevelAC",
            vendor: GpuVendor.Nvidia,
            category: TuningCategory.PowerAndClocks,
            scope: RegistryScopes.Device,
            root: RegistryScopes.RootHkr,
            subKey: string.Empty,
            valueName: "PowerMizerLevelAC",
            oemValue: "0x1",
            retailValue: "driver default",
            requiresReboot: false,
            title: "Set PowerMizer AC level to max performance",
            description: "Holds maximum PowerMizer clock level while plugged into AC power (PowerMizerLevelAC = 1). Increases heat and fan noise.")
    ];

    public static TuningDeltaItem CreateSafeWatchdogTestItem(GpuVendor vendor) => new()
    {
        Id = $"TEST:{vendor}:DriverTunerWatchdogTest",
        Vendor = vendor,
        Kind = DeltaKind.SystemPreset,
        Tier = SafetyTier.Recommended,
        Category = TuningCategory.HybridAndOem,
        Scope = RegistryScopes.Device,
        Root = RegistryScopes.RootHkr,
        SubKey = string.Empty,
        ValueName = "DriverTunerWatchdogTest",
        ValueKind = RegistryValueKindEx.DWord,
        OemValue = "0x1",
        RetailValue = "not set",
        RequiresReboot = false,
        SourceInf = "Screen safety test",
        Title = "Screen safety test key",
        Description = "Harmless test value used to verify backup, driver restart, and 15-second automatic revert.",
        IsSelected = true
    };

    private static TuningDeltaItem CreateOptionalOverride(
        string id,
        GpuVendor vendor,
        TuningCategory category,
        string scope,
        string root,
        string subKey,
        string valueName,
        string oemValue,
        string retailValue,
        bool requiresReboot,
        string title,
        string description) => new()
    {
        Id = id,
        Vendor = vendor,
        Kind = DeltaKind.SystemPreset,
        Tier = SafetyTier.Advanced,
        Category = category,
        Scope = scope,
        Root = root,
        SubKey = subKey,
        ValueName = valueName,
        ValueKind = RegistryValueKindEx.DWord,
        OemValue = oemValue,
        RetailValue = retailValue,
        RequiresReboot = requiresReboot,
        SourceInf = "Optional override",
        Title = title,
        Description = description,
        IsSelected = false
    };
}
