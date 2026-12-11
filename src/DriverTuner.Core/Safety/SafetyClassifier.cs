using System.Text.RegularExpressions;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;

namespace DriverTuner.Core.Safety;

public sealed record SafetyClassification(
    SafetyTier Tier,
    TuningCategory Category,
    bool RequiresReboot,
    string Title,
    string Description,
    string? BlockReason = null);

public sealed partial class SafetyClassifier
{
    [GeneratedRegex(@"^BDE[0-9A-F]{12,}$", RegexOptions.IgnoreCase)]
    private static partial Regex AmdPanelQuirkRegex();

    // Matches versioned AMD DriverStore build folders (e.g., B410510, B026794, B420001)
    [GeneratedRegex(@"(?:^|[\\/])B\d{6}(?:$|[\\/])", RegexOptions.IgnoreCase)]
    private static partial Regex AmdBuildFolderRegex();

    // Strict Blocklist: keys that MUST NEVER be overwritten across driver versions (BSOD / broken driver risk)
    private static readonly HashSet<string> BlockedValueNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "DriverVersion", "DriverDate", "DriverDateData", "DriverDesc", "ProviderName",
        "InfPath", "InfSection", "InfSectionExt", "MatchingDeviceId", "DriverBuildNumber",
        "ReleaseVersion", "RadeonSoftwareVersion", "FireproSoftwareVersion", "FireproSoftwareEdition",
        "CommitHash", "Distribution", "CheckRegistration", "DalDCELogFilePath",
        "InstalledDisplayDrivers", "UserModeDriverName", "UserModeDriverNameWoW", "UserModeDriverNameWsl",
        "UserModeDListDriverName", "UserModeDListDriverNameWow", "UserModeDriverGUID",
        "UserModeDriverCompiler", "UserModeDriverCompilerWow",
        "D3DVendorName", "D3DVendorNameWoW",
        "OpenGLDriverName", "OpenGLDriverNameWoW", "OpenGLVendorName", "OpenGLVendorNameWoW",
        "OpenCLDriverName", "OpenCLDriverNameWow",
        "VulkanDriverName", "VulkanDriverNameWow", "VulkanDriverNameNexus",
        "VulkanImplicitLayers", "VulkanImplicitLayersWow",
        "VulkanSCDriverName", "VulkanSCImplicitLayers",
        "DriverSupportModules", "DriverSupportModulesWow", "DXCoreAttributes",
        "ImagePath", "ServiceBinary", "NGXPath", "NvCameraPath", "InstalledDisplayServers",
        "HelpfileURL", "LogFile", "Container", "Folder", "Parameters",
        "FailureActions", "FailureActionsOnNonCrashFailures",
        "DCHUVen", "PowerXpressLoad", "NvProfileUpdateFirstRun", "FirstRunAfterDriverInstallation",
        "OptimusProfilesInstalled", "DisableNvCpl", "driverupdate_ui_component_na",
        "Notify_DriverUpdate_hide", "ProblemReportUrl", "ReportAnalytics",
        "DVRInstallEligible", "DVRTrackingEnabledBuild", "SSEco1_5_NA"
    };

    private static readonly string[] BlockedSubKeyFragments =
    [
        @"CLSID\",
        @"MediaFoundation\",
        @"Shell Extensions\",
        @"CopyToVmOverwrite",
        @"Classes\",
        @"RegisteredServers",
        @"Watchdog\Session",
        @"Global\Startup\"
    ];

    private static readonly string[] BlockedValuePatterns =
    [
        "%13%",
        ".dll",
        ".sys",
        ".exe",
        ".json",
        ".so",
        ".cab",
        @"%%ProgramData%%",
        @"%%ProgramFiles%%"
    ];

    private static readonly Dictionary<string, (TuningCategory Category, string Title, string Description)> CuratedWhitelist =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // AMD Display & Panel
            ["DisableFBCSupport"] = (TuningCategory.DisplayAndPanel, "Disable frame buffer compression", "Turns off frame buffer compression as configured by the laptop manufacturer."),
            ["DalMonitorSpecificDrrOverride"] = (TuningCategory.DisplayAndPanel, "Use laptop panel refresh rate table", "Restores the manufacturer's dynamic refresh rate timings for the built-in display."),
            ["DP_NotSendingLTMessage"] = (TuningCategory.DisplayAndPanel, "DisplayPort link training compatibility", "Matches the laptop's DisplayPort link negotiation behavior."),
            ["DalDetectRequireHpdHigh"] = (TuningCategory.DisplayAndPanel, "External display plug detection timing", "Uses the manufacturer's hot-plug detect timing for external monitors."),
            ["DalAllowAutoVSROnEmbeddedDisplay"] = (TuningCategory.DisplayAndPanel, "Disable auto virtual resolution on internal screen", "Prevents automatic Virtual Super Resolution scaling on the laptop screen."),
            ["AllowRSOverlay"] = (TuningCategory.DisplayAndPanel, "Disable Adrenalin in-game overlay", "Keeps the AMD overlay off by default, matching the factory OEM setup."),
            ["InitDelay"] = (TuningCategory.DisplayAndPanel, "Use OEM display startup delay", "Keeps the manufacturer's panel initialization delay timing."),
            ["DalWirelessDisplaySupport"] = (TuningCategory.DisplayAndPanel, "Enable wireless display support", "Keeps Miracast and wireless projection enabled."),
            ["DFP_AddHDTVPixelFormats"] = (TuningCategory.DisplayAndPanel, "Enable HDTV pixel formats", "Exposes standard HDTV color and pixel formats on external displays."),
            ["DigitalHDTVDefaultUnderscan"] = (TuningCategory.DisplayAndPanel, "Disable default HDMI underscan", "Prevents black borders around external TVs or monitors."),
            ["DALRULE_ALLOWMONITORRANGELIMITMODES"] = (TuningCategory.DisplayAndPanel, "Allow monitor range-limit display modes", "Allows display modes within the connected monitor's reported range."),
            ["DALRULE_ALLOWNONDDCCRTALLMODESUPTO1024x768"] = (TuningCategory.DisplayAndPanel, "Allow fallback display resolutions", "Keeps standard fallback resolutions available when a monitor does not report EDID data."),
            ["KMD_DisableAspectRatioSupport"] = (TuningCategory.DisplayAndPanel, "Use OEM aspect ratio scaling behavior", "Matches how the factory driver handles aspect ratio scaling."),
            ["SUPPORTHPDMISSINGDVI"] = (TuningCategory.DisplayAndPanel, "Tolerate missing hot-plug signal", "Improves compatibility with external monitors or adapters that omit the hot-plug signal."),
            ["DalEnablePSR"] = (TuningCategory.DisplayAndPanel, "Panel Self Refresh control", "Controls Panel Self Refresh on the built-in laptop display."),
            ["KMD_EnableMPO"] = (TuningCategory.DisplayAndPanel, "AMD Multi-Plane Overlay control", "Controls Multi-Plane Overlay handling on the AMD GPU."),

            // AMD Power & Clocks
            ["GXODisablePFREQCHG"] = (TuningCategory.PowerAndClocks, "Disable automatic pixel clock switching", "Stops the display controller from dynamically shifting pixel frequency on this laptop."),
            ["PP_UserVariBrightLevel"] = (TuningCategory.PowerAndClocks, "Use OEM Vari-Bright power level", "Keeps the laptop's default backlight power-saving curve."),
            ["Dal_UserVariBrightLevel"] = (TuningCategory.PowerAndClocks, "Use OEM display Vari-Bright level", "Keeps the display pipeline's default Vari-Bright tuning."),
            ["EnableUlps"] = (TuningCategory.PowerAndClocks, "AMD Ultra Low Power State", "Controls deep sleep power-saving on the AMD GPU."),
            ["StutterMode"] = (TuningCategory.PowerAndClocks, "AMD memory burst power mode", "Controls memory power-saving burst mode on the AMD GPU."),

            // AMD Hybrid & OEM
            ["ATIFSpecificSupport"] = (TuningCategory.HybridAndOem, "Enable laptop ACPI hybrid integration", "Restores platform power and display signaling between the laptop BIOS and AMD driver."),
            ["PX2HPDEnable"] = (TuningCategory.HybridAndOem, "PowerXpress hybrid hot-plug coordination", "Coordinates hot-plug display events between hybrid GPUs."),
            ["PX2EnableConnectivityAPI"] = (TuningCategory.HybridAndOem, "PowerXpress connectivity API", "Keeps hybrid GPU connectivity signaling enabled."),
            ["PXProfileSync"] = (TuningCategory.HybridAndOem, "PowerXpress hybrid profile sync", "Synchronizes hybrid GPU power profiles."),
            ["EnableCRTDDCPolling"] = (TuningCategory.HybridAndOem, "Enable external display polling", "Periodically checks external display ports for connection changes."),
            ["CRTDDCPollingPeriod"] = (TuningCategory.HybridAndOem, "External display polling interval", "Sets how often external display ports are polled in milliseconds."),
            ["EPVD"] = (TuningCategory.HybridAndOem, "Enable OEM user-mode display flag", "Restores the manufacturer's AMD user-mode driver flag."),

            // NVIDIA Display & Panel
            ["NV_Modes"] = (TuningCategory.DisplayAndPanel, "Use OEM resolution and refresh mode table", "Restores the factory list of supported resolutions and refresh rates for this laptop."),
            ["NV_R&T"] = (TuningCategory.DisplayAndPanel, "OEM monitor timing restrictions", "Restores the manufacturer's monitor timing table."),
            ["MonitorCapabilityList"] = (TuningCategory.DisplayAndPanel, "OEM panel capability overrides", "Restores panel capability metadata from the factory driver."),
            ["DitherAlgo6"] = (TuningCategory.DisplayAndPanel, "OEM 6-bit panel dithering mode", "Uses the manufacturer's 6-bit panel dithering algorithm."),
            ["DitherAlgo8"] = (TuningCategory.DisplayAndPanel, "OEM 8-bit panel dithering mode", "Uses the manufacturer's 8-bit panel dithering algorithm."),
            ["EnableDDC15"] = (TuningCategory.ServiceTweaks, "NVIDIA display switch DDC15 setting", "Matches the factory driver display switch flag."),
            ["EnableDDC125"] = (TuningCategory.ServiceTweaks, "NVIDIA display switch DDC125 setting", "Restores the factory display switch flag from the OEM driver."),

            // NVIDIA Power, Clocks & Hybrid
            ["VarBusLinkWidth"] = (TuningCategory.PowerAndClocks, "Lock PCIe bus link width", "Keeps the GPU PCIe link width fixed instead of changing dynamically."),
            ["EnableCoprocPowerControl"] = (TuningCategory.PowerAndClocks, "Hybrid co-processor power control", "Matches the factory hybrid power control flag."),
            ["FastResume"] = (TuningCategory.PowerAndClocks, "OEM fast resume behavior", "Matches the factory sleep-resume setting."),
            ["FeatureControl"] = (TuningCategory.HybridAndOem, "OEM NVIDIA feature control flags", "Restores manufacturer NVIDIA feature bitmask."),
            ["Rm628700"] = (TuningCategory.HybridAndOem, "NVIDIA Resource Manager OEM flag", "Restores manufacturer-specific Resource Manager behavior."),
            ["RmFbsrPagedDMA"] = (TuningCategory.HybridAndOem, "NVIDIA FBSR paged DMA mode", "Matches the factory framebuffer save/restore DMA mode."),
            ["RmMaintainDevs"] = (TuningCategory.HybridAndOem, "Maintain external display device state", "Keeps external display device state consistent across transitions."),
            ["RmMaintainTVStandard"] = (TuningCategory.HybridAndOem, "Maintain HDMI/TV output standard", "Preserves the configured external display output standard."),
            ["PowerMizerEnable"] = (TuningCategory.PowerAndClocks, "Enable PowerMizer profile control", "Allows explicit PowerMizer clock level control."),
            ["PowerMizerLevel"] = (TuningCategory.PowerAndClocks, "Battery power performance level", "Sets the PowerMizer clock level on battery power."),
            ["PowerMizerLevelAC"] = (TuningCategory.PowerAndClocks, "AC power performance level", "Sets the PowerMizer clock level while plugged in."),
            ["PerfLevelSrc"] = (TuningCategory.PowerAndClocks, "PowerMizer clock table source", "Selects how PowerMizer picks performance clock levels."),
            ["EnableDynamicPstate"] = (TuningCategory.PowerAndClocks, "NVIDIA dynamic P-State switching", "Controls dynamic GPU clock state transitions when idle."),
            ["AMD_DPFC_ENABLE"] = (TuningCategory.HybridAndOem, "Hybrid DisplayPort filter controller", "Coordinates DisplayPort handling between AMD and NVIDIA GPUs."),
            ["DriverTunerWatchdogTest"] = (TuningCategory.HybridAndOem, "Screen safety test key", "Harmless test value used to verify backup, restart, and 15-second auto-revert."),

            // System Tweaks
            ["OverlayTestMode"] = (TuningCategory.SystemTweaks, "Disable Windows Multi-Plane Overlay (MPO)", "Turns off Windows DWM Multi-Plane Overlay globally.")
        };

    public static (string Title, string Description) ResolveDisplayInfo(TuningDeltaItem item) =>
        string.IsNullOrWhiteSpace(item.Title)
            ? DescribeKey(item.ValueName, item.Description)
            : (item.Title, item.Description);

    public static (string Title, string Description) DescribeKey(string valueName, string? fallbackDescription = null)
    {
        if (CuratedWhitelist.TryGetValue(valueName, out var curated))
            return (curated.Title, curated.Description);

        if (AmdPanelQuirkRegex().IsMatch(valueName))
            return ("Laptop panel calibration data", "Hardware-specific display timing and backlight tuning from the laptop manufacturer.");

        return (valueName, string.IsNullOrWhiteSpace(fallbackDescription)
            ? "Manufacturer-specific driver setting."
            : fallbackDescription);
    }

    public SafetyClassification Classify(
        string scope,
        string root,
        string subKey,
        string valueName,
        string oemValue)
    {
        // 1. Strict Blocklist checks (non-negotiable safety boundary)
        if (root.Equals("HKCR", StringComparison.OrdinalIgnoreCase))
            return Blocked("HKCR COM/MFT registration is driver-version specific");

        if (string.IsNullOrWhiteSpace(valueName))
            return Blocked("Default/unnamed registry values are skipped for safety");

        if (BlockedValueNames.Contains(valueName))
            return Blocked($"Protected driver identity/runtime key ({valueName})");

        foreach (var frag in BlockedSubKeyFragments)
        {
            if (subKey.Contains(frag, StringComparison.OrdinalIgnoreCase))
                return Blocked($"Protected registry subkey area ({frag.TrimEnd('\\')})");
        }

        if (subKey.StartsWith(@"SYSTEM\CurrentControlSet\Services\Atierecord", StringComparison.OrdinalIgnoreCase))
            return Blocked("Telemetry/diagnostic recorder service key");

        if (scope.StartsWith("SVC:NVDisplay.Container", StringComparison.OrdinalIgnoreCase) &&
            !valueName.Equals("AMD_DPFC_ENABLE", StringComparison.OrdinalIgnoreCase))
            return Blocked("NVIDIA Container service internal layout");

        foreach (var pat in BlockedValuePatterns)
        {
            if (oemValue.Contains(pat, StringComparison.OrdinalIgnoreCase))
                return Blocked($"Contains version-specific binary/path reference ({pat})");
        }

        if (AmdBuildFolderRegex().IsMatch(oemValue))
            return Blocked("Contains version-specific AMD build folder path (B######)");

        // 2. Curated Whitelist checks
        bool isServiceScope = RegistryScopes.IsService(scope) ||
                              subKey.Contains(@"\Services\", StringComparison.OrdinalIgnoreCase);
        bool isSystemScope = scope.Equals(RegistryScopes.System, StringComparison.OrdinalIgnoreCase);

        if (CuratedWhitelist.TryGetValue(valueName, out var curated))
        {
            var category = isServiceScope && curated.Category != TuningCategory.HybridAndOem
                ? TuningCategory.ServiceTweaks
                : curated.Category;
            bool requiresReboot = isServiceScope || isSystemScope;
            return new SafetyClassification(
                SafetyTier.Recommended,
                category,
                requiresReboot,
                curated.Title,
                curated.Description);
        }

        // AMD OEM panel-specific quirk keys (e.g., BDE8A7E97EEFDAEFFD36)
        if (AmdPanelQuirkRegex().IsMatch(valueName))
        {
            return new SafetyClassification(
                SafetyTier.Recommended,
                TuningCategory.DisplayAndPanel,
                RequiresReboot: false,
                "Laptop panel calibration data",
                "Hardware-specific display timing and backlight tuning from the laptop manufacturer.");
        }

        // 3. Paranoid-Default: non-blocked unknown keys go to Advanced (opt-in, unchecked by default)
        var advCategory = isServiceScope ? TuningCategory.ServiceTweaks : TuningCategory.HybridAndOem;
        return new SafetyClassification(
            SafetyTier.Advanced,
            advCategory,
            RequiresReboot: isServiceScope || isSystemScope,
            valueName,
            "Unclassified OEM setting. Review before enabling.");
    }

    public bool IsStrictlyBlocked(TuningDeltaItem item)
    {
        if (item.Tier == SafetyTier.Blocked) return true;
        var recheck = Classify(item.Scope, item.Root, item.SubKey, item.ValueName, item.OemValue);
        return recheck.Tier == SafetyTier.Blocked;
    }

    private static SafetyClassification Blocked(string reason) =>
        new(SafetyTier.Blocked, TuningCategory.BlockedSystem, false, "Protected key", reason, reason);
}
