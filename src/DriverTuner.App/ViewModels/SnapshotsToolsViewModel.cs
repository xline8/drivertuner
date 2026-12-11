using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using DriverTuner.App.Infrastructure;
using DriverTuner.Core.Applier;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;
using DriverTuner.Core.Safety;
using DriverTuner.Core.Workflow;

namespace DriverTuner.App.ViewModels;

/// <summary>
/// Screen ViewModel for Advanced › Snapshots &amp; tools (live snapshots, screen safety test, and OEM Extension INFs).
/// </summary>
public sealed class SnapshotsToolsViewModel : ObservableObject
{
    private readonly DriverTunerWorkspace _workspace;
    private readonly IAppInteractionSeam _ui;
    private readonly DiffWorkspaceViewModel _diff;
    private readonly Func<IReadOnlyList<GpuDeviceInfo>> _getDetectedGpus;
    private readonly Func<string, Func<CancellationToken, Task>, bool, bool, Task> _runOperation;
    private readonly Func<IReadOnlyList<TuningDeltaItem>, ApplyOptions, bool, bool, CancellationToken, Task> _executeApplyUi;
    private readonly Action<string> _log;
    private readonly Action<string> _setStatus;
    private readonly Action<string, Func<Task>> _setAdvancedError;
    private readonly Func<bool> _isBusy;

    public ObservableCollection<SavedSnapshotOption> SavedSnapshots { get; } = [];
    public ObservableCollection<ExtensionPreFlightResult> ExtensionChecks { get; } = [];

    private SavedSnapshotOption? _selectedBaseSnapshot;
    public SavedSnapshotOption? SelectedBaseSnapshot
    {
        get => _selectedBaseSnapshot;
        set
        {
            if (SetField(ref _selectedBaseSnapshot, value))
                OnPropertyChanged(nameof(CanCompareSelectedSnapshot));
        }
    }

    public bool CanCompareSelectedSnapshot => !_isBusy() && SelectedBaseSnapshot is not null;

    private string _lastSnapshotDiffSummary = string.Empty;
    public string LastSnapshotDiffSummary
    {
        get => _lastSnapshotDiffSummary;
        private set
        {
            if (SetField(ref _lastSnapshotDiffSummary, value))
                OnPropertyChanged(nameof(HasLastSnapshotDiffSummary));
        }
    }

    public bool HasLastSnapshotDiffSummary => !string.IsNullOrWhiteSpace(LastSnapshotDiffSummary);

    public ICommand CaptureSnapshotCommand { get; }
    public ICommand DiffSnapshotCommand { get; }
    public ICommand CompareSelectedSnapshotCommand { get; }
    public ICommand OpenLastSnapshotDiffCommand { get; }
    public ICommand TestWatchdogCommand { get; }
    public ICommand ScanExtensionsCommand { get; }
    public ICommand StageExtensionCommand { get; }
    public ICommand UninstallExtensionCommand { get; }

    public SnapshotsToolsViewModel(
        DriverTunerWorkspace workspace,
        IAppInteractionSeam ui,
        DiffWorkspaceViewModel diff,
        Func<IReadOnlyList<GpuDeviceInfo>> getDetectedGpus,
        Func<string, Func<CancellationToken, Task>, bool, bool, Task> runOperation,
        Func<IReadOnlyList<TuningDeltaItem>, ApplyOptions, bool, bool, CancellationToken, Task> executeApplyUi,
        Action<string> log,
        Action<string> setStatus,
        Action<string, Func<Task>> setAdvancedError,
        Func<bool> isBusy)
    {
        _workspace = workspace;
        _ui = ui;
        _diff = diff;
        _getDetectedGpus = getDetectedGpus;
        _runOperation = runOperation;
        _executeApplyUi = executeApplyUi;
        _log = log;
        _setStatus = setStatus;
        _setAdvancedError = setAdvancedError;
        _isBusy = isBusy;

        CaptureSnapshotCommand = new AsyncRelayCommand(() =>
            _runOperation("Save snapshot", _ => CaptureLiveBaselineSnapshotAsync(), false, false));
        DiffSnapshotCommand = new AsyncRelayCommand(DiffSnapshotInteractiveAsync);
        CompareSelectedSnapshotCommand = new AsyncRelayCommand(CompareSelectedSnapshotAsync);
        OpenLastSnapshotDiffCommand = new RelayCommand(() => _ui.NavigateToBuildProfile());
        TestWatchdogCommand = new AsyncRelayCommand(() =>
            _runOperation("Screen safety test", RunWatchdogSelfTestAsync, false, false));

        ScanExtensionsCommand = new AsyncRelayCommand(ScanExtensionsInteractiveAsync);
        StageExtensionCommand = new AsyncRelayCommand<ExtensionPreFlightResult>(pre =>
            _runOperation("Install extension", ct => StageExtensionInteractiveAsync(pre, ct), false, false));
        UninstallExtensionCommand = new AsyncRelayCommand<ExtensionPreFlightResult>(pre =>
            _runOperation("Remove extension", ct => UninstallExtensionInteractiveAsync(pre, ct), false, false));
    }

    public void NotifyBusyStateChanged() =>
        OnPropertyChanged(nameof(CanCompareSelectedSnapshot));

    public void ApplySnapshots(IReadOnlyList<(string FilePath, LiveRegistrySnapshot Snapshot)> snapshots)
    {
        var prevPath = SelectedBaseSnapshot?.FilePath;
        SavedSnapshots.Clear();

        foreach (var (filePath, snapshot) in snapshots)
        {
            var localTime = snapshot.CapturedAt.ToLocalTime();
            var baseLabel = string.IsNullOrWhiteSpace(snapshot.Label)
                ? Path.GetFileNameWithoutExtension(filePath)
                : snapshot.Label;
            var displayName = $"{baseLabel} ({localTime:yyyy-MM-dd HH:mm})";
            SavedSnapshots.Add(new SavedSnapshotOption(filePath, displayName, localTime));
        }

        SelectedBaseSnapshot = SavedSnapshots.FirstOrDefault(s => s.FilePath == prevPath)
            ?? SavedSnapshots.FirstOrDefault();
        OnPropertyChanged(nameof(CanCompareSelectedSnapshot));
    }

    public Task CompareSelectedSnapshotAsync()
    {
        if (_isBusy() || SelectedBaseSnapshot is null)
            return Task.CompletedTask;

        return CompareSnapshotFileAsync(
            SelectedBaseSnapshot.FilePath,
            SelectedBaseSnapshot.DisplayName,
            navigateOnSuccess: false);
    }

    private Task DiffSnapshotInteractiveAsync()
    {
        if (_isBusy())
            return Task.CompletedTask;

        var snapshotsDir = _workspace.SnapshotsDirectory;
        var file = _ui.BrowseFile(
            "Select saved registry snapshot",
            "Registry snapshot (*.snapshot.json)|*.snapshot.json|JSON (*.json)|*.json",
            Directory.Exists(snapshotsDir) ? snapshotsDir : Environment.CurrentDirectory);
        if (file is null)
            return Task.CompletedTask;

        return CompareSnapshotFileAsync(file, Path.GetFileName(file), navigateOnSuccess: true);
    }

    private Task CompareSnapshotFileAsync(string filePath, string displayLabel, bool navigateOnSuccess) =>
        _runOperation("Compare snapshot", async _ =>
        {
            if (await _diff.RunLiveSnapshotDiffAsync(filePath))
            {
                var rec = _diff.RecommendedItems.Count;
                var adv = _diff.AdvancedItems.Count;
                var blk = _diff.BlockedItems.Count;
                LastSnapshotDiffSummary = $"Compared {displayLabel} against current live state ({_diff.SelectedVendor.ToDisplayName()}): {rec} included, {adv} unclassified, {blk} protected.";
                if (navigateOnSuccess)
                    _ui.NavigateToBuildProfile();
            }
            else
            {
                LastSnapshotDiffSummary = string.Empty;
                await _ui.ShowNoticeAsync("Unable to load snapshot", "Select a .snapshot.json file saved by DriverTuner, or capture a new snapshot first.");
            }
        }, false, false);

    private async Task CaptureLiveBaselineSnapshotAsync()
    {
        var (snap, path) = await Task.Run(() => _workspace.CaptureLiveSnapshot("OEM Baseline"));
        var snapshots = await Task.Run(() => _workspace.ListSnapshots());
        ApplySnapshots(snapshots);
        _log($"[SNAPSHOT] Captured {snap.Entries.Count} live registry entries + {snap.NvidiaDrsSettings.Count} NVAPI DRS entries -> {path}");
        _setStatus($"Captured OEM Live Snapshot ({snap.Entries.Count} entries)");
        await _ui.ShowNoticeAsync("Snapshot saved", $"Saved current GPU registry snapshot to:\n{path}");
    }

    private async Task RunWatchdogSelfTestAsync(CancellationToken ct)
    {
        var gpus = _getDetectedGpus();
        var targetVendor = gpus.Any(g => g.Vendor == _diff.SelectedVendor)
            ? _diff.SelectedVendor
            : gpus.FirstOrDefault()?.Vendor ?? GpuVendor.Amd;

        var proceed = await _ui.ConfirmAsync(
            $"Run 15-second screen safety test on {targetVendor.ToDisplayName()}?",
            "This writes one harmless test value, saves a backup, restarts the display driver, and opens the 15-second confirmation timer.\n\nPress Esc, click Revert now, or wait 15 seconds to verify automatic rollback.",
            "Run test");
        if (!proceed) return;

        var dummy = EscalationPresetCatalog.CreateSafeWatchdogTestItem(targetVendor);
        var options = new ApplyOptions(
            CreateRestorePoint: false,
            LiveRestartDriver: true,
            WatchdogSeconds: 15,
            BackupDescription: "Safe Watchdog Self-Test (Dummy Key)");

        await _executeApplyUi([dummy], options, false, true, ct);
    }

    private async Task ScanExtensionsInteractiveAsync()
    {
        var oemDirectory = _diff.OemSourcePath;
        if (string.IsNullOrWhiteSpace(oemDirectory) || !Directory.Exists(oemDirectory))
        {
            _setAdvancedError("Select an extracted OEM driver folder to scan Extension INFs.", ScanExtensionsInteractiveAsync);
            return;
        }

        await _runOperation("Scan extensions", ct => ScanExtensionsCoreAsync(oemDirectory, ct), true, true);
    }

    private async Task ScanExtensionsCoreAsync(string oemDirectory, CancellationToken ct)
    {
        ExtensionChecks.Clear();
        var checks = await Task.Run(() => _workspace.InspectExtensionsAsync(oemDirectory, ct), ct);
        foreach (var pre in checks) ExtensionChecks.Add(pre);
        _log($"[EXT] Found {ExtensionChecks.Count} OEM Extension INF(s).");
        _setStatus($"Scanned {ExtensionChecks.Count} OEM Extension INF(s).");
    }

    private async Task StageExtensionInteractiveAsync(ExtensionPreFlightResult pre, CancellationToken ct)
    {
        var proceed = await _ui.ConfirmAsync(
            $"Install '{pre.Extension.FileName}'?",
            $"Installs this signed OEM extension package via Windows pnputil.\n\nSigner: {pre.SignerName}",
            "Install extension");
        if (!proceed) return;

        var (ok, pubName, output) = await _workspace.StageExtensionAsync(pre.Extension, ct);
        _log($"[PNPUTIL STAGE] Success={ok}, Published={pubName ?? "n/a"} | {output}");
        if (Directory.Exists(_diff.OemSourcePath))
            await ScanExtensionsCoreAsync(_diff.OemSourcePath, ct);

        await _ui.ShowNoticeAsync(
            ok ? "Extension installed" : "Installation failed",
            ok ? output : $"Unable to install extension:\n{output}\n\nVerify DriverTuner is running as Administrator.");
    }

    private async Task UninstallExtensionInteractiveAsync(ExtensionPreFlightResult pre, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(pre.ExistingPublishedName))
        {
            await _ui.ShowNoticeAsync("Not installed", "This extension package is not currently installed in Windows DriverStore.");
            return;
        }

        var proceed = await _ui.ConfirmAsync(
            $"Remove '{pre.Extension.FileName}'?",
            $"Removes {pre.ExistingPublishedName} from Windows DriverStore using pnputil. You can install it again later from your OEM folder.",
            "Remove extension");
        if (!proceed) return;

        var (ok, output) = await _workspace.UninstallExtensionAsync(pre.ExistingPublishedName, ct);
        _log($"[PNPUTIL UNINSTALL] {pre.ExistingPublishedName}: {output}");
        if (Directory.Exists(_diff.OemSourcePath))
            await ScanExtensionsCoreAsync(_diff.OemSourcePath, ct);

        await _ui.ShowNoticeAsync(
            ok ? "Extension removed" : "Removal failed",
            ok ? output : $"Unable to remove {pre.ExistingPublishedName}:\n{output}\n\nVerify DriverTuner is running as Administrator.");
    }
}
