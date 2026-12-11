using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;
using DriverTuner.Core.RegistryOps;
using DriverTuner.Core.Safety;

namespace DriverTuner.Core.Applier;

public sealed record ApplyOptions(
    bool DryRun = false,
    bool CreateRestorePoint = true,
    bool LiveRestartDriver = true,
    int WatchdogSeconds = 15,
    string? BackupDescription = null);

public interface IWatchdogPrompter
{
    Task<(bool Kept, string Message)> ConfirmAsync(WatchdogSession session, ApplyResult applyResult);
}

public sealed record ApplyTransactionOutcome(
    ApplyResult ApplyResult,
    bool ChangesKept,
    string OutcomeMessage,
    List<string> FinalizationLogs);

public sealed class WatchdogSession : IAsyncDisposable
{
    private readonly SafeTuningApplier _applier;
    private readonly ISystemEffects _effects;
    private readonly BackupManifest _backup;
    private readonly List<GpuDeviceInfo> _restartedGpus;
    private readonly CancellationTokenSource _cts = new();
    private readonly TaskCompletionSource<(bool Kept, string Message)> _completionTcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _countdownTask;
    private int _settled; // 0 = active, 1 = confirmed, 2 = reverted
    private int _disposed;

    public int TimeoutSeconds { get; }
    public BackupManifest Backup => _backup;
    public bool IsConfirmed => Volatile.Read(ref _settled) == 1;
    public bool IsReverted => Volatile.Read(ref _settled) == 2;
    public bool IsSettled => Volatile.Read(ref _settled) != 0;
    public Task<(bool Kept, string Message)> Completion => _completionTcs.Task;

    internal WatchdogSession(
        SafeTuningApplier applier,
        ISystemEffects effects,
        BackupManifest backup,
        List<GpuDeviceInfo> restartedGpus,
        int timeoutSeconds)
    {
        _applier = applier;
        _effects = effects;
        _backup = backup;
        _restartedGpus = restartedGpus;
        TimeoutSeconds = timeoutSeconds;
    }

    public Task StartCountdownAsync(IProgress<int>? progress = null)
    {
        if (_countdownTask is not null)
            return _countdownTask;

        var task = Task.Run(async () =>
        {
            try
            {
                for (int remaining = TimeoutSeconds; remaining > 0; remaining--)
                {
                    progress?.Report(remaining);
                    await _effects.DelayAsync(TimeSpan.FromSeconds(1), _cts.Token);
                }

                if (Interlocked.CompareExchange(ref _settled, 2, 0) == 0)
                    await SettleRevertAsync($"Watchdog timeout ({TimeoutSeconds}s): auto-reverted.");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _completionTcs.TrySetResult((false, $"Watchdog faulted: {ex.Message}"));
            }
        });

        _countdownTask = task;
        return task;
    }

    public void ConfirmKeepChanges()
    {
        if (Interlocked.CompareExchange(ref _settled, 1, 0) == 0)
        {
            SafeCancel();
            _completionTcs.TrySetResult((true, "Changes confirmed and kept."));
        }
    }

    public async Task<string> RevertNowAsync()
    {
        if (Interlocked.CompareExchange(ref _settled, 2, 0) != 0)
            return "Watchdog already settled.";

        SafeCancel();
        return await SettleRevertAsync("Manually reverted.");
    }

    private async Task<string> SettleRevertAsync(string prefix)
    {
        try
        {
            var msg = await _applier.RevertAndRestartAsync(_backup, _restartedGpus);
            _completionTcs.TrySetResult((false, $"{prefix} {msg}"));
            return msg;
        }
        catch (Exception ex)
        {
            var err = $"Revert failed: {ex.Message}";
            _completionTcs.TrySetResult((false, $"{prefix} {err}"));
            return err;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        SafeCancel();
        if (_countdownTask is not null)
        {
            try { await _countdownTask.ConfigureAwait(false); } catch { }
        }
        _cts.Dispose();
    }

    private void SafeCancel()
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            try { _cts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }
}

public sealed class SafeTuningApplier
{
    private readonly SafetyClassifier _classifier;
    private readonly IRegistryStore _registry;
    private readonly RegistryBackupService _backupService;
    private readonly ISystemEffects _effects;

    public SafeTuningApplier(
        SafetyClassifier? classifier = null,
        RegistryBackupService? backupService = null,
        IRegistryStore? registry = null,
        ISystemEffects? effects = null)
    {
        _classifier = classifier ?? new SafetyClassifier();
        _registry = registry ?? Win32RegistryStore.Instance;
        _backupService = backupService ?? new RegistryBackupService(registry: _registry);
        _effects = effects ?? Win32SystemEffects.Instance;
    }

    public async Task<(ApplyResult Result, WatchdogSession? Watchdog)> ApplyAsync(
        IReadOnlyList<TuningDeltaItem> selectedItems,
        IReadOnlyList<GpuDeviceInfo> liveGpus,
        bool dryRun = false,
        bool createRestorePoint = true,
        bool liveRestartDriver = true,
        int watchdogSeconds = 15,
        string? backupDescription = null,
        CancellationToken ct = default)
    {
        var logs = new List<string>();
        var rebootKeys = new List<string>();
        int skippedBlocked = 0;

        var safeResolved = new List<(TuningDeltaItem Item, ResolvedRegistryTarget Target)>();

        foreach (var item in selectedItems)
        {
            if (_classifier.IsStrictlyBlocked(item))
            {
                skippedBlocked++;
                logs.Add($"[BLOCKED-SKIP] {item.DisplayKeyPath} ({item.BlockReason ?? "Strict blocklist"})");
                continue;
            }

            var target = RegistryTargetResolver.ResolveLiveTarget(item, liveGpus);
            if (target is null)
            {
                logs.Add($"[SKIP-UNRESOLVED] {item.DisplayKeyPath} (no matching live GPU for {item.Vendor})");
                continue;
            }

            safeResolved.Add((item, target));
            if (item.RequiresReboot)
                rebootKeys.Add($"{item.Vendor}: {item.ValueName}");
        }

        if (safeResolved.Count == 0)
        {
            return (new ApplyResult
            {
                Success = false,
                WasDryRun = dryRun,
                SkippedBlockedCount = skippedBlocked,
                Logs = logs,
                ErrorMessage = "No eligible non-blocked tuning items to apply."
            }, null);
        }

        if (dryRun)
        {
            foreach (var (item, target) in safeResolved)
                logs.Add($"[DRY-RUN] Would write {RegistryCodec.ToShortHiveName(target.Hive)}\\{target.FullSubKeyPath}\\{item.ValueName} ({item.ValueKind}) = {item.OemValue}");

            return (new ApplyResult
            {
                Success = true,
                WasDryRun = true,
                AppliedCount = safeResolved.Count,
                SkippedBlockedCount = skippedBlocked,
                RebootRecommended = rebootKeys.Count > 0,
                RebootTriggerKeys = rebootKeys,
                Logs = logs
            }, null);
        }

        // 1. Capture pre-apply Registry Backup (JSON + Emergency .reg)
        var backupTargets = safeResolved
            .Select(x => (x.Target.Hive, x.Target.FullSubKeyPath, x.Item.ValueName, x.Item.ValueKind, x.Item.OemValue))
            .ToList();

        BackupManifest backup;
        try
        {
            backup = _backupService.CapturePreApplyBackup(
                backupDescription ?? $"OEM Tuning Apply ({safeResolved.Count} keys)",
                backupTargets);
        }
        catch (Exception ex)
        {
            logs.Add($"[ERROR] Pre-apply backup failed: {ex.Message}. No registry values were changed.");
            return (new ApplyResult
            {
                Success = false,
                SkippedBlockedCount = skippedBlocked,
                Logs = logs,
                ErrorMessage = $"Backup failed ({ex.Message}); nothing was written."
            }, null);
        }
        logs.Add($"[BACKUP] Saved manifest: {backup.ManifestFilePath}");
        logs.Add($"[BACKUP] Saved emergency revert .reg: {backup.EmergencyRegFilePath}");

        // 2. Create Windows System Restore Point off the caller thread (COM call can take 5-15s)
        if (createRestorePoint)
        {
            var (rpOk, rpMsg) = await Task.Run(
                () => _effects.CreateRestorePoint($"DriverTuner Pre-Apply ({backup.BackupId})"), ct);
            backup.RestorePointCreated = rpOk;
            _backupService.UpdateManifest(backup);
            logs.Add($"[RESTORE-POINT] {rpMsg}");
        }

        // 3. Atomic registry write transaction (auto-revert on any failure)
        int applied = 0;
        try
        {
            foreach (var (item, target) in safeResolved)
            {
                _registry.WriteValue(target.Hive, target.FullSubKeyPath, item.ValueName, item.ValueKind, item.OemValue);
                applied++;
                logs.Add($"[APPLIED] {RegistryCodec.ToShortHiveName(target.Hive)}\\{target.FullSubKeyPath}\\{item.ValueName} ({item.ValueKind}) = {item.OemValue}");
            }
        }
        catch (Exception ex)
        {
            logs.Add($"[ERROR] Apply failed after {applied} keys: {ex.Message}. Auto-reverting...");
            var (revCount, revLogs) = _backupService.RestoreBackup(backup, applied);
            logs.AddRange(revLogs);
            return (new ApplyResult
            {
                Success = false,
                RolledBack = true,
                AppliedCount = applied,
                SkippedBlockedCount = skippedBlocked,
                Backup = backup,
                Logs = logs,
                ErrorMessage = $"Write failed ({ex.Message}); automatically reverted {revCount} entries."
            }, null);
        }

        // 4. Live SetupAPI restart for GPU HKR keys + arm Watchdog
        var affectedGpus = safeResolved
            .Where(x => !x.Item.RequiresReboot && RegistryScopes.IsDevice(x.Item.Scope))
            .Select(x => GpuSelector.Pick(liveGpus, x.Item.Vendor, x.Item.TargetHardwareId))
            .OfType<GpuDeviceInfo>()
            .DistinctBy(g => g.ClassRegistryPath)
            .ToList();

        WatchdogSession? watchdog = null;
        if (liveRestartDriver && affectedGpus.Count > 0)
        {
            foreach (var gpu in affectedGpus)
            {
                var (ok, msg) = await _effects.RestartDisplayDeviceAsync(gpu.DeviceInstanceId, ct);
                logs.Add($"[RESTART] {gpu.Description}: {msg}");
                if (!ok)
                    rebootKeys.Add($"{gpu.Description} (live restart unavailable)");
            }

            if (watchdogSeconds > 0)
            {
                watchdog = new WatchdogSession(this, _effects, backup, affectedGpus, watchdogSeconds);
                logs.Add($"[WATCHDOG] Armed {watchdogSeconds}s auto-revert countdown.");
            }
        }

        return (new ApplyResult
        {
            Success = true,
            AppliedCount = applied,
            SkippedBlockedCount = skippedBlocked,
            RebootRecommended = rebootKeys.Count > 0,
            RebootTriggerKeys = rebootKeys.Distinct().ToList(),
            Backup = backup,
            Logs = logs
        }, watchdog);
    }

    public async Task<string> RevertAndRestartAsync(BackupManifest backup, IReadOnlyList<GpuDeviceInfo> gpusToRestart)
    {
        var (restored, revLogs) = _backupService.RestoreBackup(backup);
        var errors = revLogs.Where(l => l.StartsWith("[REVERT-ERROR]", StringComparison.Ordinal)).ToList();
        var restartFailures = new List<string>();

        foreach (var gpu in gpusToRestart)
        {
            try
            {
                var (ok, msg) = await _effects.RestartDisplayDeviceAsync(gpu.DeviceInstanceId);
                if (!ok)
                    restartFailures.Add($"{gpu.Description}: {msg}");
            }
            catch (Exception ex)
            {
                restartFailures.Add($"{gpu.Description}: {ex.Message}");
            }
        }

        var summary = $"Restored {restored}/{backup.Entries.Count} registry values from backup {backup.BackupId}.";
        if (errors.Count > 0)
            summary += $" Warnings ({errors.Count}): {string.Join("; ", errors)}";
        if (restartFailures.Count > 0)
            summary += $" Restart warnings: {string.Join("; ", restartFailures)}";
        return summary;
    }
}
