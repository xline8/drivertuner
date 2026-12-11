using System.Text.Json.Serialization;

namespace DriverTuner.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GpuVendor
{
    Unknown,
    Amd,
    Nvidia,
    Intel
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RegistryHiveKind
{
    Hklm,
    Hkcu
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RegistryValueKindEx
{
    String,
    ExpandString,
    Binary,
    DWord,
    QWord,
    MultiString
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SafetyTier
{
    Recommended,
    Advanced,
    Blocked
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TuningCategory
{
    DisplayAndPanel,
    PowerAndClocks,
    HybridAndOem,
    ServiceTweaks,
    SystemTweaks,
    AudioExtension,
    NvidiaDrs,
    BlockedSystem
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeltaKind
{
    OemOnly,
    Changed,
    SystemPreset,
    DrsOverride
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExtensionCategory
{
    Display,
    Audio
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DriftStatus
{
    Synced,
    Missing,
    Drifted
}

public sealed record GpuDeviceInfo
{
    public required string ClassKeyIndex { get; init; }
    public required string ClassRegistryPath { get; init; }
    public required string Description { get; init; }
    public required GpuVendor Vendor { get; init; }
    public required string DriverVersion { get; init; }
    public string DriverDate { get; init; } = string.Empty;
    public string InfPath { get; init; } = string.Empty;
    public string InfSection { get; init; } = string.Empty;
    public required string MatchingDeviceId { get; init; }
    public string DeviceInstanceId { get; init; } = string.Empty;
    public string VendorId { get; init; } = string.Empty;
    public string DeviceId { get; init; } = string.Empty;
    public string SubsystemId { get; init; } = string.Empty;
    public string Revision { get; init; } = string.Empty;
    public string ActiveServiceName { get; init; } = string.Empty;
    public bool UsesParametersSubkey { get; init; }
}

public sealed record AudioDeviceInfo
{
    public required string Description { get; init; }
    public required string HardwareId { get; init; }
    public string DeviceInstanceId { get; init; } = string.Empty;
    public string SubsystemId { get; init; } = string.Empty;
    public string DriverVersion { get; init; } = string.Empty;
    public string InfPath { get; init; } = string.Empty;
}

public sealed record InfRegistryEntry
{
    public required string Scope { get; init; }
    public required string Root { get; init; }
    public required string SubKey { get; init; }
    public required string ValueName { get; init; }
    public required RegistryValueKindEx ValueKind { get; init; }
    public required string FlagsRaw { get; init; }
    public required string NormalizedValue { get; init; }
    public required string RawValue { get; init; }
    public string SourceInf { get; init; } = string.Empty;
    public string SourceSection { get; init; } = string.Empty;
    public bool IsFromExtensionInf { get; init; }
}

public sealed class TuningDeltaItem
{
    public required string Id { get; init; }
    public required GpuVendor Vendor { get; init; }
    public required DeltaKind Kind { get; init; }
    public required SafetyTier Tier { get; init; }
    public required TuningCategory Category { get; init; }
    public required string Scope { get; init; }
    public required string Root { get; init; }
    public required string SubKey { get; init; }
    public required string ValueName { get; init; }
    public required RegistryValueKindEx ValueKind { get; init; }
    public required string OemValue { get; init; }
    public string? RetailValue { get; init; }
    public string? TargetHardwareId { get; set; }
    public bool IsFromExtensionInf { get; init; }
    public bool RequiresReboot { get; init; }
    public string SourceInf { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string? BlockReason { get; init; }
    public bool IsSelected { get; set; }

    public string DisplayKeyPath => string.IsNullOrEmpty(SubKey)
        ? $"{Root}\\{ValueName}"
        : $"{Root}\\{SubKey}\\{ValueName}";
}

public sealed record DiffResult
{
    public required GpuVendor Vendor { get; init; }
    public required string TargetHardwareId { get; init; }
    public string OemSourcePath { get; init; } = string.Empty;
    public string RetailSourcePath { get; init; } = string.Empty;
    public string OemBaseInf { get; init; } = string.Empty;
    public string? OemExtensionInf { get; init; }
    public string OemInstallSection { get; init; } = string.Empty;
    public string RetailBaseInf { get; init; } = string.Empty;
    public string RetailInstallSection { get; init; } = string.Empty;
    public string OemDriverVersion { get; init; } = string.Empty;
    public string RetailDriverVersion { get; init; } = string.Empty;
    public List<TuningDeltaItem> Items { get; init; } = [];
    public List<DrsSettingEntry> ChangedNvidiaDrsSettings { get; init; } = [];
    public List<ExtensionInfInfo> DiscoveredExtensions { get; init; } = [];
    public List<string> Warnings { get; init; } = [];

    public int RecommendedCount => Items.Count(i => i.Tier == SafetyTier.Recommended);
    public int AdvancedCount => Items.Count(i => i.Tier == SafetyTier.Advanced);
    public int BlockedCount => Items.Count(i => i.Tier == SafetyTier.Blocked);
}

public sealed record ExtensionInfInfo
{
    public required string InfPath { get; init; }
    public required string FileName { get; init; }
    public required ExtensionCategory Category { get; init; }
    public required GpuVendor Vendor { get; init; }
    public string ExtensionId { get; init; } = string.Empty;
    public string DriverVersion { get; init; } = string.Empty;
    public string CatalogFile { get; init; } = string.Empty;
    public List<string> MatchedHardwareIds { get; init; } = [];
    public string InstallSection { get; init; } = string.Empty;
}

public sealed record ExtensionPreFlightResult
{
    public required ExtensionInfInfo Extension { get; init; }
    public bool CatalogExists { get; init; }
    public bool SignatureValid { get; init; }
    public string SignerName { get; init; } = string.Empty;
    public bool HardwareIdMatchesLiveSystem { get; init; }
    public bool HasExtensionIdConflict { get; init; }
    public string? ExistingPublishedName { get; init; }
    public string? ConflictDetails { get; init; }
    public bool IsSafeToStage => CatalogExists && SignatureValid && HardwareIdMatchesLiveSystem;
    public List<string> Notes { get; init; } = [];
}

public sealed record DrsSettingEntry
{
    public required uint SettingId { get; init; }
    public required string SettingName { get; init; }
    public required string ProfileName { get; init; }
    public required string ValueType { get; init; }
    public required string Value { get; init; }
    public bool IsPredefined { get; init; }
}

public sealed class DriverProfile
{
    public string ProfileVersion { get; set; } = "1.0";
    public string Name { get; set; } = "OEM Tuning Profile";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string SubsystemId { get; set; } = string.Empty;
    public string MachineName { get; set; } = Environment.MachineName;
    public List<GpuProfileSection> Gpus { get; set; } = [];
    public List<TuningDeltaItem> SystemTweaks { get; set; } = [];
    public List<DrsSettingEntry> NvidiaDrsSettings { get; set; } = [];
    public List<ExtensionInfInfo> OemExtensions { get; set; } = [];
}

public sealed class GpuProfileSection
{
    public required GpuVendor Vendor { get; set; }
    public required string HardwareId { get; set; }
    public string SubsystemId { get; set; } = string.Empty;
    public string OemDriverVersion { get; set; } = string.Empty;
    public string LastAppliedDriverVersion { get; set; } = string.Empty;
    public List<TuningDeltaItem> Tunings { get; set; } = [];
}

public sealed record DriftItem
{
    public required GpuVendor Vendor { get; init; }
    public required TuningDeltaItem Expected { get; init; }
    public string? ActualLiveValue { get; init; }
    public required DriftStatus Status { get; init; }
}

public sealed record DriftReport
{
    public required string ProfileName { get; init; }
    public bool HasDriverVersionChanged { get; init; }
    public List<string> VersionChangeSummaries { get; init; } = [];
    public List<DriftItem> Items { get; init; } = [];
    public int SyncedCount => Items.Count(i => i.Status == DriftStatus.Synced);
    public int MissingCount => Items.Count(i => i.Status == DriftStatus.Missing);
    public int DriftedCount => Items.Count(i => i.Status == DriftStatus.Drifted);
    public bool NeedsReapply => MissingCount > 0 || DriftedCount > 0;
}

public sealed record BackupEntry
{
    public required RegistryHiveKind RegistryHive { get; init; }
    public required string FullSubKeyPath { get; init; }
    public required string ValueName { get; init; }
    public required bool ExistedBefore { get; init; }
    public RegistryValueKindEx? PreviousKind { get; init; }
    public string? PreviousValue { get; init; }
    public RegistryValueKindEx AppliedKind { get; init; }
    public string AppliedValue { get; init; } = string.Empty;
}

public sealed class BackupManifest
{
    public string BackupId { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string Description { get; set; } = string.Empty;
    public string EmergencyRegFilePath { get; set; } = string.Empty;
    public string ManifestFilePath { get; set; } = string.Empty;
    public bool RestorePointCreated { get; set; }
    public List<BackupEntry> Entries { get; set; } = [];
}

public sealed record ApplyResult
{
    public bool Success { get; init; }
    public bool WasDryRun { get; init; }
    public bool RolledBack { get; init; }
    public bool RebootRecommended { get; init; }
    public int AppliedCount { get; init; }
    public int SkippedBlockedCount { get; init; }
    public BackupManifest? Backup { get; init; }
    public List<string> RebootTriggerKeys { get; init; } = [];
    public List<string> Logs { get; init; } = [];
    public string? ErrorMessage { get; init; }
}

public sealed record LiveRegistryValueRecord
{
    public required GpuVendor Vendor { get; init; }
    public required string Scope { get; init; }          // "DEV", "SVC:nvlddmkm", "SVC:amduw23g", "SYS"
    public required string Root { get; init; }           // "HKR" or "HKLM"
    public required string SubKey { get; init; }         // Logical normalized subkey
    public required string ValueName { get; init; }
    public required RegistryValueKindEx ValueKind { get; init; }
    public required string FormattedValue { get; init; }
    public string? TargetHardwareId { get; init; }
}

public sealed class LiveRegistrySnapshot
{
    public string SnapshotVersion { get; set; } = "1.0";
    public string Label { get; set; } = "Pure OEM Baseline";
    public DateTimeOffset CapturedAt { get; set; } = DateTimeOffset.UtcNow;
    public int WindowsBuildNumber { get; set; }
    public string MachineName { get; set; } = Environment.MachineName;
    public List<GpuDeviceInfo> Gpus { get; set; } = [];
    public List<AudioDeviceInfo> AudioDevices { get; set; } = [];
    public List<LiveRegistryValueRecord> Entries { get; set; } = [];
    public List<DrsSettingEntry> NvidiaDrsSettings { get; set; } = [];
}
