using DriverTuner.Core.Hardware;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;

namespace DriverTuner.Core.Profiles;

public sealed class ProfileManager
{
    private readonly WorkspaceFileStore _store;
    private readonly HardwareDetector _hardware;
    private readonly IRegistryStore _registry;

    public string ProfilesDirectory => _store.RootDirectory;

    public ProfileManager(
        string? profilesDirectory = null,
        HardwareDetector? hardware = null,
        IRegistryStore? registry = null)
    {
        _store = new WorkspaceFileStore(profilesDirectory ?? WorkspaceFileStore.GetDefaultSubdirectory("profiles"));
        _registry = registry ?? Win32RegistryStore.Instance;
        _hardware = hardware ?? new HardwareDetector(_registry);
    }

    public DriverProfile CreateOrUpdateFromDiff(
        DriverProfile? existing,
        DiffResult diff,
        IReadOnlyList<GpuDeviceInfo> liveGpus,
        IReadOnlyList<TuningDeltaItem>? overriddenTunings = null,
        IReadOnlyList<TuningDeltaItem>? systemTweaks = null,
        IReadOnlyList<DrsSettingEntry>? drsSettings = null)
    {
        var liveGpu = GpuSelector.Pick(liveGpus, diff.Vendor, diff.TargetHardwareId);
        var subsys = liveGpu?.SubsystemId
                     ?? liveGpus.Select(g => g.SubsystemId).FirstOrDefault(s => !string.IsNullOrEmpty(s))
                     ?? existing?.SubsystemId
                     ?? "OEM";

        var profile = existing ?? new DriverProfile
        {
            Name = $"OEM Profile ({subsys})",
            SubsystemId = subsys
        };

        if (string.IsNullOrWhiteSpace(profile.SubsystemId))
            profile.SubsystemId = subsys;

        var diffPci = PciHardwareId.Parse(diff.TargetHardwareId);
        profile.Gpus.RemoveAll(g => g.Vendor == diff.Vendor &&
            (string.IsNullOrWhiteSpace(g.HardwareId) ||
             string.IsNullOrWhiteSpace(diff.TargetHardwareId) ||
             diffPci.MatchesLiveDevice(PciHardwareId.Parse(g.HardwareId))));
        profile.Gpus.Add(new GpuProfileSection
        {
            Vendor = diff.Vendor,
            HardwareId = diff.TargetHardwareId,
            SubsystemId = liveGpu?.SubsystemId ?? subsys,
            OemDriverVersion = diff.OemDriverVersion,
            LastAppliedDriverVersion = liveGpu?.DriverVersion ?? diff.OemDriverVersion,
            Tunings = (overriddenTunings ?? diff.Items)
                .Where(t => t.Tier != SafetyTier.Blocked)
                .ToList()
        });
        HydrateSectionHardwareIds(profile);

        foreach (var ext in diff.DiscoveredExtensions)
        {
            if (!profile.OemExtensions.Any(e => e.FileName.Equals(ext.FileName, StringComparison.OrdinalIgnoreCase) &&
                                                e.Category == ext.Category))
            {
                profile.OemExtensions.Add(ext);
            }
        }

        if (systemTweaks is not null)
            profile.SystemTweaks = systemTweaks.ToList();
        if (drsSettings is not null)
            profile.NvidiaDrsSettings = drsSettings.ToList();

        return profile;
    }

    public string RecordSuccessfulApply(DriverProfile profile, IReadOnlyList<GpuDeviceInfo> liveGpus, string? existingPath = null)
    {
        foreach (var section in profile.Gpus)
        {
            var live = GpuSelector.Pick(liveGpus, section.Vendor, section.HardwareId);
            if (live is not null && !string.IsNullOrWhiteSpace(live.DriverVersion))
                section.LastAppliedDriverVersion = live.DriverVersion;
        }
        return SaveProfile(profile, existingPath);
    }

    public string SaveProfile(DriverProfile profile, string? fileName = null)
    {
        profile.UpdatedAt = DateTimeOffset.UtcNow;
        var safeFile = fileName ?? $"oem-profile-{(string.IsNullOrWhiteSpace(profile.SubsystemId) ? "default" : profile.SubsystemId)}.json";
        return _store.SaveJsonAtomic(safeFile, profile);
    }

    public DriverProfile? LoadProfile(string path)
    {
        var profile = _store.LoadJson<DriverProfile>(path);
        if (profile is not null)
            HydrateSectionHardwareIds(profile);
        return profile;
    }

    public List<(string FilePath, DriverProfile Profile)> ListProfiles()
    {
        var list = _store.ListJson<DriverProfile>("*.json")
            .OrderByDescending(x => x.Item.UpdatedAt)
            .ToList();
        foreach (var (_, p) in list)
            HydrateSectionHardwareIds(p);
        return list;
    }

    public DriftReport EvaluateDrift(DriverProfile profile, IReadOnlyList<GpuDeviceInfo>? liveGpus = null)
    {
        HydrateSectionHardwareIds(profile);
        var gpus = liveGpus ?? _hardware.DetectGpus();
        var versionChanges = new List<string>();
        var driftItems = new List<DriftItem>();

        foreach (var section in profile.Gpus)
        {
            var live = GpuSelector.Pick(gpus, section.Vendor, section.HardwareId);
            if (live is not null &&
                !string.IsNullOrWhiteSpace(section.LastAppliedDriverVersion) &&
                !live.DriverVersion.Equals(section.LastAppliedDriverVersion, StringComparison.OrdinalIgnoreCase))
            {
                versionChanges.Add($"{section.Vendor}: {section.LastAppliedDriverVersion} → {live.DriverVersion}");
            }
        }

        var activeItems = profile.Gpus.SelectMany(s => s.Tunings)
            .Concat(profile.SystemTweaks)
            .Where(t => t.IsSelected && t.Tier != SafetyTier.Blocked);

        foreach (var item in activeItems)
        {
            var target = RegistryTargetResolver.ResolveLiveTarget(item, gpus);
            if (target is null) continue;

            var liveVal = _registry.ReadValue(target.Hive, target.FullSubKeyPath, item.ValueName)?.FormattedValue;
            driftItems.Add(BuildDriftItem(item.Vendor, item, liveVal));
        }

        return new DriftReport
        {
            ProfileName = profile.Name,
            HasDriverVersionChanged = versionChanges.Count > 0,
            VersionChangeSummaries = versionChanges,
            Items = driftItems
        };
    }

    private static void HydrateSectionHardwareIds(DriverProfile profile)
    {
        foreach (var section in profile.Gpus)
        {
            if (string.IsNullOrWhiteSpace(section.HardwareId)) continue;
            foreach (var tuning in section.Tunings)
            {
                if (string.IsNullOrWhiteSpace(tuning.TargetHardwareId))
                    tuning.TargetHardwareId = section.HardwareId;
            }
        }
    }

    private static DriftItem BuildDriftItem(GpuVendor vendor, TuningDeltaItem expected, string? liveVal)
    {
        var status = liveVal is null
            ? DriftStatus.Missing
            : RegistryCodec.ValuesEqual(expected.ValueKind, liveVal, expected.OemValue)
                ? DriftStatus.Synced
                : DriftStatus.Drifted;

        return new DriftItem
        {
            Vendor = vendor,
            Expected = expected,
            ActualLiveValue = liveVal,
            Status = status
        };
    }
}
