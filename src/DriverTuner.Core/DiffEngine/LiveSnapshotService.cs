using DriverTuner.Core.Hardware;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;
using DriverTuner.Core.NvidiaDrs;
using DriverTuner.Core.Safety;

namespace DriverTuner.Core.DiffEngine;

/// <summary>
/// Captures read-only live GPU/system registry + NVAPI DRS snapshots and diffs baselines against current state.
/// </summary>
public sealed class LiveSnapshotService
{
    private static readonly string[] SystemDisplayKeyPaths =
    [
        @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers",
        @"SOFTWARE\Microsoft\Windows\Dwm"
    ];

    private readonly WorkspaceFileStore _store;
    private readonly IRegistryStore _registry;
    private readonly HardwareDetector _hardware;
    private readonly TuningDeltaComparer _comparer;
    private readonly INvApiDrsService _drsService;

    public string SnapshotsDirectory => _store.RootDirectory;

    public LiveSnapshotService(
        string? snapshotsDirectory = null,
        IRegistryStore? registry = null,
        HardwareDetector? hardware = null,
        SafetyClassifier? classifier = null,
        INvApiDrsService? drsService = null,
        TuningDeltaComparer? comparer = null)
    {
        _store = new WorkspaceFileStore(snapshotsDirectory ?? WorkspaceFileStore.GetDefaultSubdirectory("snapshots"));
        _registry = registry ?? Win32RegistryStore.Instance;
        _hardware = hardware ?? new HardwareDetector(_registry);
        _comparer = comparer ?? new TuningDeltaComparer(classifier);
        _drsService = drsService ?? NvApiDrsService.Instance;
    }

    public LiveRegistrySnapshot CaptureCurrentSystem(string label = "Pure OEM Baseline")
    {
        var gpus = _hardware.DetectGpus();
        var audio = _hardware.DetectAmdAcpAudioDevices();
        var entries = new List<LiveRegistryValueRecord>();

        foreach (var gpu in gpus)
        {
            CaptureSubTree(
                RegistryHiveKind.Hklm,
                gpu.ClassRegistryPath,
                vendor: gpu.Vendor,
                logicalScope: RegistryScopes.Device,
                logicalRoot: RegistryScopes.RootHkr,
                relativePrefix: string.Empty,
                maxDepth: 3,
                output: entries,
                targetHardwareId: gpu.MatchingDeviceId);

            if (!string.IsNullOrWhiteSpace(gpu.ActiveServiceName))
            {
                var logicalScope = RegistryTargetResolver.NormalizeLogicalScope(RegistryScopes.Service(gpu.ActiveServiceName), gpu.Vendor);
                CaptureSubTree(
                    RegistryHiveKind.Hklm,
                    RegistryTargetResolver.BuildServicePath(gpu.ActiveServiceName),
                    vendor: gpu.Vendor,
                    logicalScope: logicalScope,
                    logicalRoot: RegistryScopes.RootHkr,
                    relativePrefix: string.Empty,
                    maxDepth: 3,
                    output: entries,
                    targetHardwareId: gpu.MatchingDeviceId);
            }
        }

        foreach (var sysPath in SystemDisplayKeyPaths)
        {
            CaptureSubTree(
                RegistryHiveKind.Hklm,
                sysPath,
                vendor: GpuVendor.Unknown,
                logicalScope: RegistryScopes.System,
                logicalRoot: RegistryScopes.RootHklm,
                relativePrefix: sysPath,
                maxDepth: 1,
                output: entries);
        }

        var (_, drsItems, _) = _drsService.ReadCuratedBaseProfileSettings();

        return new LiveRegistrySnapshot
        {
            Label = label,
            CapturedAt = DateTimeOffset.UtcNow,
            WindowsBuildNumber = _hardware.GetWindowsBuildNumber(),
            Gpus = gpus,
            AudioDevices = audio,
            Entries = entries,
            NvidiaDrsSettings = drsItems
        };
    }

    public string SaveSnapshot(LiveRegistrySnapshot snapshot, string? fileName = null)
    {
        var subsys = snapshot.Gpus.Select(g => g.SubsystemId).FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? "OEM";
        var name = fileName ?? $"oem-baseline-{subsys}-{DateTimeOffset.Now:yyyyMMdd_HHmmss}.snapshot.json";
        return _store.SaveJsonAtomic(name, snapshot);
    }

    public LiveRegistrySnapshot? LoadSnapshot(string path) => _store.LoadJson<LiveRegistrySnapshot>(path);

    public List<(string FilePath, LiveRegistrySnapshot Snapshot)> ListSnapshots() =>
        _store.ListJson<LiveRegistrySnapshot>("*.snapshot.json")
            .OrderByDescending(x => x.Item.CapturedAt)
            .ToList();

    public DiffResult CompareBaselineToCurrentLive(
        LiveRegistrySnapshot baseline,
        GpuVendor vendorFilter,
        LiveRegistrySnapshot? currentOverride = null)
    {
        var current = currentOverride ?? CaptureCurrentSystem("Current Live Retail");
        var sourceLabel = $"Live Snapshot ({baseline.Label})";

        var baseComparable = FilterEntries(baseline.Entries, vendorFilter)
            .Select(r => new ComparableRegistryEntry(r.Vendor, r.Scope, r.Root, r.SubKey, r.ValueName, r.ValueKind, r.FormattedValue, false, sourceLabel, r.TargetHardwareId));
        var currComparable = FilterEntries(current.Entries, vendorFilter)
            .Select(r => new ComparableRegistryEntry(r.Vendor, r.Scope, r.Root, r.SubKey, r.ValueName, r.ValueKind, r.FormattedValue, false, current.Label, r.TargetHardwareId));

        var items = _comparer.ComputeDeltas(baseComparable, currComparable);

        var baseGpu = baseline.Gpus.FirstOrDefault(g => g.Vendor == vendorFilter);
        var currGpu = current.Gpus.FirstOrDefault(g => g.Vendor == vendorFilter);
        var warnings = new List<string>();
        var changedDrs = new List<DrsSettingEntry>();

        if (vendorFilter is GpuVendor.Nvidia or GpuVendor.Unknown && baseline.NvidiaDrsSettings.Count > 0)
        {
            var currentDrsMap = current.NvidiaDrsSettings.ToDictionary(d => d.SettingId);
            foreach (var baseDrs in baseline.NvidiaDrsSettings)
            {
                if (!currentDrsMap.TryGetValue(baseDrs.SettingId, out var currDrs) ||
                    !string.Equals(baseDrs.Value, currDrs.Value, StringComparison.OrdinalIgnoreCase))
                {
                    changedDrs.Add(baseDrs);
                    warnings.Add(
                        $"NVAPI DRS drift: {baseDrs.SettingName} (0x{baseDrs.SettingId:X8}) baseline={baseDrs.Value}, current={currDrs?.Value ?? "<missing>"}.");
                }
            }
        }

        return new DiffResult
        {
            Vendor = vendorFilter,
            TargetHardwareId = currGpu?.MatchingDeviceId ?? baseGpu?.MatchingDeviceId ?? string.Empty,
            OemSourcePath = baseline.Label,
            RetailSourcePath = current.Label,
            OemBaseInf = baseGpu?.InfPath ?? "Live OEM Snapshot",
            RetailBaseInf = currGpu?.InfPath ?? "Live Current System",
            OemDriverVersion = baseGpu?.DriverVersion ?? string.Empty,
            RetailDriverVersion = currGpu?.DriverVersion ?? string.Empty,
            Items = items,
            ChangedNvidiaDrsSettings = changedDrs,
            Warnings = warnings
        };
    }

    private static IEnumerable<LiveRegistryValueRecord> FilterEntries(
        IEnumerable<LiveRegistryValueRecord> records,
        GpuVendor vendorFilter) =>
        vendorFilter == GpuVendor.Unknown
            ? records
            : records.Where(r => r.Vendor == vendorFilter || r.Vendor == GpuVendor.Unknown);

    private void CaptureSubTree(
        RegistryHiveKind hive,
        string physicalSubKey,
        GpuVendor vendor,
        string logicalScope,
        string logicalRoot,
        string relativePrefix,
        int maxDepth,
        List<LiveRegistryValueRecord> output,
        string? targetHardwareId = null,
        int depth = 0)
    {
        if (depth > maxDepth || !_registry.KeyExists(hive, physicalSubKey))
            return;

        var logicalSubKey = RegistryTargetResolver.NormalizeLogicalSubKey(logicalScope, relativePrefix, vendor);

        foreach (var (valName, val) in _registry.ReadAllValues(hive, physicalSubKey))
        {
            if (string.IsNullOrEmpty(valName)) continue;

            output.Add(new LiveRegistryValueRecord
            {
                Vendor = vendor,
                Scope = logicalScope,
                Root = logicalRoot,
                SubKey = logicalSubKey,
                ValueName = valName,
                ValueKind = val.Kind,
                FormattedValue = val.FormattedValue,
                TargetHardwareId = targetHardwareId
            });
        }

        if (depth == maxDepth) return;

        foreach (var childName in _registry.GetSubKeyNames(hive, physicalSubKey))
        {
            if (childName.Equals("Enum", StringComparison.OrdinalIgnoreCase) ||
                childName.Equals("VolatileSettings", StringComparison.OrdinalIgnoreCase) ||
                childName.Equals("Security", StringComparison.OrdinalIgnoreCase) ||
                childName.Equals("Configuration", StringComparison.OrdinalIgnoreCase))
                continue;

            var nextPhysical = $@"{physicalSubKey}\{childName}";
            var nextRel = string.IsNullOrEmpty(relativePrefix) ? childName : $@"{relativePrefix}\{childName}";
            CaptureSubTree(
                hive, nextPhysical, vendor, logicalScope, logicalRoot, nextRel,
                maxDepth, output, targetHardwareId, depth + 1);
        }
    }
}
