using DriverTuner.Core.Applier;
using DriverTuner.Core.DiffEngine;
using DriverTuner.Core.ExtensionInf;
using DriverTuner.Core.Extraction;
using DriverTuner.Core.Hardware;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;
using DriverTuner.Core.NvidiaDrs;
using DriverTuner.Core.Profiles;
using DriverTuner.Core.RegistryOps;
using DriverTuner.Core.Safety;

namespace DriverTuner.Core.Workflow;

public sealed record HardwareScanResult(
    int WindowsBuild,
    List<GpuDeviceInfo> Gpus,
    List<AudioDeviceInfo> AudioDevices);

/// <summary>
/// High-level workflow facade coordinating hardware detection, INF diffing, profiles, backups, and applying tunings.
/// </summary>
public sealed class DriverTunerWorkspace
{
    private readonly HardwareDetector _hardware;
    private readonly PackageExtractor _extractor;
    private readonly ExtensionInfManager _extensionManager;
    private readonly DriverDiffEngine _diffEngine;
    private readonly LiveSnapshotService _snapshotService;
    private readonly RegistryBackupService _backupService;
    private readonly SafeTuningApplier _applier;
    private readonly INvApiDrsService _drsService;
    private readonly ProfileManager _profileManager;
    private readonly string _extractWorkDirectory;

    public string ProfilesDirectory => _profileManager.ProfilesDirectory;
    public string SnapshotsDirectory => _snapshotService.SnapshotsDirectory;
    public string BackupsDirectory => _backupService.BackupsRootDirectory;

    public DriverTunerWorkspace(
        IRegistryStore? registry = null,
        ISystemEffects? systemEffects = null,
        IProcessRunner? processRunner = null,
        INvApiDrsService? drsService = null,
        string? dataRootDirectory = null)
    {
        var reg = registry ?? Win32RegistryStore.Instance;
        var effects = systemEffects ?? Win32SystemEffects.Instance;
        var proc = processRunner ?? OsProcessRunner.Instance;
        _drsService = drsService ?? NvApiDrsService.Instance;

        var profilesDir = dataRootDirectory is null ? null : Path.Combine(dataRootDirectory, "profiles");
        var snapshotsDir = dataRootDirectory is null ? null : Path.Combine(dataRootDirectory, "snapshots");
        var backupsDir = dataRootDirectory is null ? null : Path.Combine(dataRootDirectory, "backups");
        _extractWorkDirectory = dataRootDirectory is null
            ? Path.Combine(Path.GetTempPath(), "DriverTunerExtract")
            : Path.Combine(dataRootDirectory, "extract-cache");

        var classifier = new SafetyClassifier();
        var comparer = new TuningDeltaComparer(classifier);
        _hardware = new HardwareDetector(reg);
        _extractor = new PackageExtractor(proc);
        _extensionManager = new ExtensionInfManager(_hardware, proc);
        _diffEngine = new DriverDiffEngine(classifier, _hardware, comparer);
        _snapshotService = new LiveSnapshotService(snapshotsDir, reg, _hardware, classifier, _drsService, comparer);
        _backupService = new RegistryBackupService(backupsDir, reg);
        _applier = new SafeTuningApplier(classifier, _backupService, reg, effects);
        _profileManager = new ProfileManager(profilesDir, _hardware, reg);
    }

    public HardwareScanResult ScanHardware() =>
        new(_hardware.GetWindowsBuildNumber(), _hardware.DetectGpus(), _hardware.DetectAmdAcpAudioDevices());

    public List<TuningDeltaItem> GetEscalationPresets() => EscalationPresetCatalog.GetKnownSystemTweaksCatalog();

    public async Task<DiffResult> AnalyzeDriverPackagesAsync(
        GpuVendor vendor,
        string oemSourcePath,
        string retailSourcePath,
        string? explicitHardwareId = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var gpus = _hardware.DetectGpus();
        var targetHwid = explicitHardwareId ?? gpus.FirstOrDefault(g => g.Vendor == vendor)?.MatchingDeviceId;
        if (string.IsNullOrWhiteSpace(targetHwid))
            throw new InvalidOperationException($"No {vendor} GPU detected and no explicit Hardware ID provided.");

        var oemTask = _extractor.ResolveOrExtractAsync(oemSourcePath, _extractWorkDirectory, infAndCatOnly: true, progress, ct);
        var retTask = _extractor.ResolveOrExtractAsync(retailSourcePath, _extractWorkDirectory, infAndCatOnly: true, progress, ct);
        await Task.WhenAll(oemTask, retTask);

        return _diffEngine.ComparePackages(vendor, targetHwid, oemTask.Result, retTask.Result);
    }

    public List<DriverStoreCandidate> ScanDriverStore(GpuVendor vendor) =>
        _extractor.ScanDriverStoreForVendor(vendor);

    public async Task<List<ExtensionPreFlightResult>> InspectExtensionsAsync(
        string oemDirectory,
        CancellationToken ct = default)
    {
        var subsys = _hardware.DetectGpus()
            .Select(g => g.SubsystemId)
            .FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? string.Empty;

        var discovered = _extensionManager.DiscoverOemExtensions(oemDirectory, subsys);
        return await _extensionManager.RunPreFlightChecksAsync(discovered, ct);
    }

    public Task<(bool Success, string? PublishedInfName, string Output)> StageExtensionAsync(
        ExtensionInfInfo ext,
        CancellationToken ct = default) =>
        _extensionManager.StageAndInstallAsync(ext, ct);

    public Task<(bool Success, string Output)> UninstallExtensionAsync(
        string publishedOemInfName,
        CancellationToken ct = default) =>
        _extensionManager.UninstallRollbackAsync(publishedOemInfName, ct);

    public (LiveRegistrySnapshot Snapshot, string SavedPath) CaptureLiveSnapshot(
        string label = "Pure OEM Baseline",
        string? outputPath = null)
    {
        var snap = _snapshotService.CaptureCurrentSystem(label);
        var path = _snapshotService.SaveSnapshot(snap, outputPath);
        return (snap, path);
    }

    public DiffResult? DiffAgainstSnapshot(string snapshotPath, GpuVendor vendorFilter)
    {
        var baseline = _snapshotService.LoadSnapshot(snapshotPath);
        return baseline is null ? null : _snapshotService.CompareBaselineToCurrentLive(baseline, vendorFilter);
    }

    public List<(string FilePath, LiveRegistrySnapshot Snapshot)> ListSnapshots() =>
        _snapshotService.ListSnapshots();

    public (DriverProfile Profile, string SavedPath) SaveProfileFromDiff(
        DriverProfile? existing,
        DiffResult diff,
        IReadOnlyList<TuningDeltaItem>? overriddenTunings = null,
        IReadOnlyList<TuningDeltaItem>? systemTweaks = null,
        IReadOnlyList<DrsSettingEntry>? drsSettings = null,
        string? outputPath = null)
    {
        var gpus = _hardware.DetectGpus();
        var effectiveDrs = drsSettings;
        if (effectiveDrs is null)
        {
            var (_, liveDrs, _) = _drsService.ReadCuratedBaseProfileSettings();
            if (liveDrs.Count > 0) effectiveDrs = liveDrs;
        }

        var profile = _profileManager.CreateOrUpdateFromDiff(
            existing,
            diff,
            gpus,
            overriddenTunings,
            systemTweaks ?? existing?.SystemTweaks ?? GetEscalationPresets(),
            effectiveDrs ?? existing?.NvidiaDrsSettings);

        var path = _profileManager.SaveProfile(profile, outputPath);
        return (profile, path);
    }

    public string SaveProfile(DriverProfile profile, string? outputPath = null) =>
        _profileManager.SaveProfile(profile, outputPath);

    public DriverProfile? LoadProfile(string path) => _profileManager.LoadProfile(path);
    public List<(string FilePath, DriverProfile Profile)> ListProfiles() => _profileManager.ListProfiles();
    public DriftReport EvaluateDrift(DriverProfile profile, IReadOnlyList<GpuDeviceInfo>? liveGpus = null) =>
        _profileManager.EvaluateDrift(profile, liveGpus);

    public Task<(ApplyResult Result, WatchdogSession? Watchdog)> DryRunApplyAsync(
        IReadOnlyList<TuningDeltaItem> items,
        IReadOnlyList<GpuDeviceInfo>? liveGpus = null,
        CancellationToken ct = default) =>
        _applier.ApplyAsync(items, liveGpus ?? _hardware.DetectGpus(), dryRun: true, ct: ct);

    public Task<(ApplyResult Result, WatchdogSession? Watchdog)> ApplyTuningsAsync(
        IReadOnlyList<TuningDeltaItem> items,
        bool createRestorePoint = true,
        bool liveRestartDriver = true,
        int watchdogSeconds = 15,
        string? backupDescription = null,
        IReadOnlyList<GpuDeviceInfo>? liveGpus = null,
        CancellationToken ct = default) =>
        _applier.ApplyAsync(
            items,
            liveGpus ?? _hardware.DetectGpus(),
            dryRun: false,
            createRestorePoint: createRestorePoint,
            liveRestartDriver: liveRestartDriver,
            watchdogSeconds: watchdogSeconds,
            backupDescription: backupDescription,
            ct: ct);

    public Task<(ApplyResult Result, WatchdogSession? Watchdog)> RunWatchdogSelfTestAsync(
        GpuVendor targetVendor,
        int watchdogSeconds = 15,
        CancellationToken ct = default)
    {
        var dummy = EscalationPresetCatalog.CreateSafeWatchdogTestItem(targetVendor);
        return _applier.ApplyAsync(
            [dummy],
            _hardware.DetectGpus(),
            dryRun: false,
            createRestorePoint: false,
            liveRestartDriver: true,
            watchdogSeconds: watchdogSeconds,
            backupDescription: "Safe Watchdog Self-Test (Dummy Key)",
            ct: ct);
    }

    public async Task<ApplyTransactionOutcome> ExecuteApplyTransactionAsync(
        IReadOnlyList<TuningDeltaItem> items,
        ApplyOptions options,
        IWatchdogPrompter? prompter = null,
        DriverProfile? activeProfile = null,
        string? activeProfilePath = null,
        bool applyProfileDrs = false,
        IReadOnlyList<GpuDeviceInfo>? liveGpus = null,
        CancellationToken ct = default)
    {
        var (result, watchdog) = await _applier.ApplyAsync(
            items,
            liveGpus ?? _hardware.DetectGpus(),
            dryRun: options.DryRun,
            createRestorePoint: options.CreateRestorePoint,
            liveRestartDriver: options.LiveRestartDriver,
            watchdogSeconds: options.WatchdogSeconds,
            backupDescription: options.BackupDescription,
            ct: ct);

        if (!result.Success || result.WasDryRun)
        {
            if (watchdog is not null)
                await watchdog.DisposeAsync();
            return new ApplyTransactionOutcome(result, false, result.ErrorMessage ?? "No changes applied.", []);
        }

        bool changesKept = true;
        var noun = result.AppliedCount == 1 ? "setting" : "settings";
        string outcomeMessage = $"Applied {result.AppliedCount} {noun}.";

        if (watchdog is not null)
        {
            await using (watchdog)
            {
                if (prompter is not null)
                {
                    (changesKept, outcomeMessage) = await prompter.ConfirmAsync(watchdog, result);
                }
                else
                {
                    watchdog.ConfirmKeepChanges();
                    (changesKept, outcomeMessage) = await watchdog.Completion;
                }
            }
        }

        var finalizationLogs = FinalizeApplyOutcome(activeProfile, activeProfilePath, changesKept, applyProfileDrs);
        return new ApplyTransactionOutcome(result, changesKept, outcomeMessage, finalizationLogs);
    }

    public List<string> FinalizeApplyOutcome(
        DriverProfile? activeProfile,
        string? activeProfilePath,
        bool changesKept,
        bool applyProfileDrs)
    {
        var logs = new List<string>();
        if (!changesKept || activeProfile is null)
            return logs;

        if (applyProfileDrs && activeProfile.NvidiaDrsSettings.Count > 0)
        {
            var (drsOk, _, drsMsg) = _drsService.ApplyBaseProfileDwordSettings(activeProfile.NvidiaDrsSettings);
            logs.Add(drsOk ? $"[NVAPI DRS] {drsMsg}" : $"[NVAPI DRS WARN] {drsMsg}");
        }

        _profileManager.RecordSuccessfulApply(activeProfile, _hardware.DetectGpus(), activeProfilePath);
        logs.Add("[PROFILE] Updated LastAppliedDriverVersion to match current live GPU drivers.");
        return logs;
    }

    public List<BackupManifest> ListBackups() => _backupService.ListBackups();

    public Task<string> RestoreBackupAsync(BackupManifest manifest)
    {
        var liveGpus = _hardware.DetectGpus();
        var affectedGpus = RegistryTargetResolver.FindAffectedGpus(manifest.Entries, liveGpus);
        return _applier.RevertAndRestartAsync(manifest, affectedGpus);
    }

    public (bool Available, List<DrsSettingEntry> Settings, string StatusMessage) ReadNvidiaDrs() =>
        _drsService.ReadCuratedBaseProfileSettings();

    public (bool Success, int AppliedCount, string StatusMessage) SetNvidiaPowerManagementMode(bool preferMaxPerformance) =>
        _drsService.SetPowerManagementPreferMaxPerformance(preferMaxPerformance);
}
