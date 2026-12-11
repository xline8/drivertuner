using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Data;
using System.Windows.Input;
using DriverTuner.App.Infrastructure;
using DriverTuner.Core.Applier;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;
using DriverTuner.Core.Safety;
using DriverTuner.Core.Workflow;

namespace DriverTuner.App.ViewModels;

public enum ApplyScope
{
    ActiveProfile,
    BuildDiff,
    OptionalOverrides
}

public sealed class MainViewModel : ObservableObject
{
    private readonly Action<Action> _uiDispatch;
    private readonly DriverTunerWorkspace _workspace;
    private readonly IAppInteractionSeam _ui;
    private CancellationTokenSource? _activeCts;
    private Func<Task>? _lastAdvancedRetryAction;

    public DiffWorkspaceViewModel Diff { get; }
    public SnapshotsToolsViewModel Tools { get; }

    public string ProfilesDirectory => _workspace.ProfilesDirectory;
    public string SnapshotsDirectory => _workspace.SnapshotsDirectory;
    public string BackupsDirectory => _workspace.BackupsDirectory;

    public ObservableCollection<GpuDeviceInfo> DetectedGpus { get; } = [];
    public ObservableCollection<AudioDeviceInfo> DetectedAudio { get; } = [];
    public ObservableCollection<OemPatchGroup> ActivePatchGroups { get; } = [];
    public ObservableCollection<string> PendingDriftItems { get; } = [];
    public ObservableCollection<TuningDeltaItem> SystemTweakItems { get; } = [];
    public ObservableCollection<DrsSettingEntry> NvidiaDrsItems { get; } = [];
    public ObservableCollection<BackupManifest> Backups { get; } = [];
    public ObservableCollection<BackupHistoryEntry> BackupEntries { get; } = [];
    public ObservableCollection<OptionalOverrideGroup> OptionalOverrideGroups { get; } = [];
    public ObservableCollection<string> ActivityLogs { get; } = [];

    private string _statusText = string.Empty;
    public string StatusText { get => _statusText; set => SetField(ref _statusText, value); }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetField(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsIdle));
                OnPropertyChanged(nameof(CanApplyActiveProfile));
                OnPropertyChanged(nameof(CanReapplyFullProfile));
                OnPropertyChanged(nameof(CanApplyOptionalOverrides));
                OnPropertyChanged(nameof(CanUndoLastApply));
                OnPropertyChanged(nameof(CanUseNvidiaDrs));
                OnPropertyChanged(nameof(CanRetryAdvancedAction));
                Diff?.NotifyBusyStateChanged();
                Tools?.NotifyBusyStateChanged();
            }
        }
    }

    public bool IsIdle => !IsBusy;
    public bool HasBackups => Backups.Count > 0;
    public bool CanUndoLastApply => IsIdle && HasBackups;
    public bool HasNvidiaGpu => DetectedGpus.Any(g => g.Vendor == GpuVendor.Nvidia);
    public bool CanUseNvidiaDrs => IsIdle && HasNvidiaGpu;

    private bool _canCancelOperation;
    public bool CanCancelOperation { get => _canCancelOperation; private set => SetField(ref _canCancelOperation, value); }

    private string _advancedErrorMessage = string.Empty;
    public string AdvancedErrorMessage
    {
        get => _advancedErrorMessage;
        set
        {
            if (SetField(ref _advancedErrorMessage, value))
            {
                if (string.IsNullOrWhiteSpace(value))
                    _lastAdvancedRetryAction = null;
                OnPropertyChanged(nameof(CanRetryAdvancedAction));
            }
        }
    }

    public bool CanRetryAdvancedAction => !string.IsNullOrWhiteSpace(AdvancedErrorMessage) && _lastAdvancedRetryAction is not null && IsIdle;

    private string _homeFilterText = string.Empty;
    public string HomeFilterText
    {
        get => _homeFilterText;
        set
        {
            if (SetField(ref _homeFilterText, value))
                ApplyHomePatchFilter();
        }
    }

    private HomePatchStatusFilter _homeStatusFilter = HomePatchStatusFilter.All;
    public HomePatchStatusFilter HomeStatusFilter
    {
        get => _homeStatusFilter;
        set
        {
            if (SetField(ref _homeStatusFilter, value))
                ApplyHomePatchFilter();
        }
    }

    public int TotalActivePatchCount => ActivePatchGroups.Sum(g => g.TotalCount);
    public int SyncedActivePatchCount => ActivePatchGroups.Sum(g => g.ActiveCount);
    public int MissingActivePatchCount => ActivePatchGroups.Sum(g => g.MissingCount);
    public int ChangedActivePatchCount => ActivePatchGroups.Sum(g => g.ChangedCount);

    public string AllFilterLabel => $"All ({TotalActivePatchCount})";
    public string ActiveFilterLabel => $"Active ({SyncedActivePatchCount})";
    public string MissingFilterLabel => $"Missing ({MissingActivePatchCount})";
    public string ChangedFilterLabel => $"Changed ({ChangedActivePatchCount})";

    public string ProfileMatchCounterText => TotalActivePatchCount > 0
        ? $"{SyncedActivePatchCount} of {TotalActivePatchCount} settings match"
        : string.Empty;

    public bool HasHomeFilterText => !string.IsNullOrWhiteSpace(HomeFilterText) || HomeStatusFilter != HomePatchStatusFilter.All;
    public bool HasNoHomeFilterMatches => HasHomeFilterText && ActivePatchGroups.Count > 0 &&
        ActivePatchGroups.All(g => CollectionViewSource.GetDefaultView(g.Items).IsEmpty);
    public string HomeFilterEmptyMessage => !string.IsNullOrWhiteSpace(HomeFilterText)
        ? $"No OEM settings match \"{HomeFilterText.Trim()}\"."
        : $"No OEM settings currently have status \"{HomeStatusFilter}\".";

    private bool _hasUnsavedSelectionChanges;
    public bool HasUnsavedSelectionChanges
    {
        get => _hasUnsavedSelectionChanges;
        private set
        {
            if (SetField(ref _hasUnsavedSelectionChanges, value))
                OnPropertyChanged(nameof(SaveSelectionButtonLabel));
        }
    }

    public string SaveSelectionButtonLabel => HasUnsavedSelectionChanges ? "Save selection*" : "Save selection";

    public int SelectedActivePatchCount => ActivePatchGroups.Sum(g => g.SelectedCount);
    public bool HasSelectedActivePatches => SelectedActivePatchCount > 0;
    public bool CanApplyActiveProfile => IsIdle && HasSelectedActivePatches;
    public bool CanReapplyFullProfile => IsIdle && HasActiveProfile;
    public bool HasPendingPatchItems => ActivePatchGroups.Any(g => g.PendingCount > 0);
    public string SelectedCountText => FormatCount(SelectedActivePatchCount, "setting selected", "settings selected");
    public string ApplySelectedButtonLabel => SelectedActivePatchCount > 0
        ? $"Apply selected ({SelectedActivePatchCount})"
        : "Apply selected";
    public string PrimaryApplyButtonLabel => HasDrift ? "Apply all OEM settings" : "Re-apply profile";

    public int SelectedOptionalOverrideCount => SystemTweakItems.Count(t => t.IsSelected);
    public bool CanApplyOptionalOverrides => IsIdle && SelectedOptionalOverrideCount > 0;
    public string ApplyOptionalOverridesButtonLabel => SelectedOptionalOverrideCount > 0
        ? $"Apply checked overrides ({SelectedOptionalOverrideCount})"
        : "Apply checked overrides";

    private bool _nvidiaPreferMaxPerformance;
    public bool NvidiaPreferMaxPerformance
    {
        get => _nvidiaPreferMaxPerformance;
        private set
        {
            if (SetField(ref _nvidiaPreferMaxPerformance, value))
                OnPropertyChanged(nameof(NvidiaUseNormalPower));
        }
    }
    public bool NvidiaUseNormalPower => !NvidiaPreferMaxPerformance;

    private string _driftHeadline = "Checking your GPU drivers…";
    public string DriftHeadline { get => _driftHeadline; set => SetField(ref _driftHeadline, value); }

    private string _driftDetails = "Reading installed drivers and saved OEM profile.";
    public string DriftDetails { get => _driftDetails; set => SetField(ref _driftDetails, value); }

    private bool _hasActiveProfile;
    public bool HasActiveProfile
    {
        get => _hasActiveProfile;
        set
        {
            if (SetField(ref _hasActiveProfile, value))
                OnPropertyChanged(nameof(CanReapplyFullProfile));
        }
    }

    private bool _hasDrift;
    public bool HasDrift
    {
        get => _hasDrift;
        set
        {
            if (SetField(ref _hasDrift, value))
                OnPropertyChanged(nameof(PrimaryApplyButtonLabel));
        }
    }

    private bool _createRestorePoint = true;
    public bool CreateRestorePoint { get => _createRestorePoint; set => SetField(ref _createRestorePoint, value); }

    private bool _liveRestartDriver = true;
    public bool LiveRestartDriver { get => _liveRestartDriver; set => SetField(ref _liveRestartDriver, value); }

    public DriverProfile? ActiveProfile { get; private set; }
    public string? ActiveProfilePath { get; private set; }
    public DriftReport? LastDriftReport { get; private set; }

    public ICommand RefreshCommand { get; }
    public ICommand ApplyProfileCommand { get; }
    public ICommand ApplyFullProfileCommand { get; }
    public ICommand CreateProfileCommand { get; }
    public ICommand LoadProfileCommand { get; }
    public ICommand OpenHistoryCommand { get; }
    public ICommand UndoLastCommand { get; }
    public ICommand SaveSelectionCommand { get; }
    public ICommand SelectPendingOnlyCommand { get; }
    public ICommand ExpandAllGroupsCommand { get; }
    public ICommand CollapseAllGroupsCommand { get; }
    public ICommand ClearHomeFilterCommand { get; }
    public ICommand OpenBackupFolderCommand { get; }
    public ICommand OpenBackupEntryFolderCommand { get; }
    public ICommand RestoreBackupCommand { get; }
    public ICommand SaveProfileCommand { get; }
    public ICommand DryRunBuildDiffCommand { get; }
    public ICommand ApplyBuildDiffCommand { get; }
    public ICommand ApplyOptionalOverridesCommand { get; }
    public ICommand SetNvidiaMaxPerfCommand { get; }
    public ICommand SetNvidiaNormalPowerCommand { get; }
    public ICommand RefreshDrsCommand { get; }
    public ICommand CancelOperationCommand { get; }
    public ICommand RetryAdvancedActionCommand { get; }
    public ICommand DismissAdvancedErrorCommand { get; }

    public MainViewModel(IAppInteractionSeam ui, Action<Action>? uiDispatch = null, DriverTunerWorkspace? workspace = null)
    {
        _ui = ui;
        _uiDispatch = uiDispatch ?? (action => action());
        _workspace = workspace ?? new DriverTunerWorkspace();

        foreach (var preset in _workspace.GetEscalationPresets())
            SystemTweakItems.Add(preset);
        BuildOptionalOverrideGroups();

        Diff = new DiffWorkspaceViewModel(
            _workspace,
            _ui,
            _uiDispatch,
            () => DetectedGpus,
            RunOperationAsync,
            Log,
            s => StatusText = s,
            SetAdvancedError,
            () => IsBusy);

        Tools = new SnapshotsToolsViewModel(
            _workspace,
            _ui,
            Diff,
            () => DetectedGpus,
            RunOperationAsync,
            ExecuteApplyTransactionUiAsync,
            Log,
            s => StatusText = s,
            SetAdvancedError,
            () => IsBusy);

        RefreshCommand = new AsyncRelayCommand(() => RunOperationAsync("Refresh", _ => RefreshAllCoreAsync()));
        ApplyProfileCommand = new AsyncRelayCommand(() => RunOperationAsync("Apply OEM settings", ApplySelectedHomeRowsAsync));
        ApplyFullProfileCommand = new AsyncRelayCommand(() => RunOperationAsync("Apply OEM profile", ApplyFullActiveProfileAsync));
        CreateProfileCommand = new RelayCommand(() => _ui.NavigateToBuildProfile());
        LoadProfileCommand = new AsyncRelayCommand(LoadProfileInteractiveAsync);
        OpenHistoryCommand = new RelayCommand(() => _ui.NavigateToHistory());
        UndoLastCommand = new AsyncRelayCommand(() => RunOperationAsync("Undo last apply", _ => UndoLastApplyAsync()));
        SaveSelectionCommand = new AsyncRelayCommand(() => RunOperationAsync("Save selection", _ => SaveSelectionAndNotifyAsync()));
        SelectPendingOnlyCommand = new RelayCommand(SelectPendingOnly);
        ExpandAllGroupsCommand = new RelayCommand(() => SetAllGroupsExpanded(true));
        CollapseAllGroupsCommand = new RelayCommand(() => SetAllGroupsExpanded(false));
        ClearHomeFilterCommand = new RelayCommand(() =>
        {
            HomeFilterText = string.Empty;
            HomeStatusFilter = HomePatchStatusFilter.All;
        });

        OpenBackupFolderCommand = new AsyncRelayCommand(() => RunOperationAsync("Open backup folder", _ =>
        {
            _ui.OpenFolder(BackupsDirectory);
            return Task.CompletedTask;
        }));
        OpenBackupEntryFolderCommand = new AsyncRelayCommand<BackupHistoryEntry>(entry => RunOperationAsync("Open backup folder", _ =>
        {
            _ui.OpenFolder(entry.FolderPath);
            return Task.CompletedTask;
        }));
        RestoreBackupCommand = new AsyncRelayCommand<BackupManifest>(m => RunOperationAsync("Restore backup", _ => RestoreBackupManifestAsync(m)));

        SaveProfileCommand = new AsyncRelayCommand(() => RunOperationAsync("Save profile", _ => SaveCurrentProfileAndNotifyAsync()));
        DryRunBuildDiffCommand = new AsyncRelayCommand(() => RunOperationAsync("Preview changes", DryRunBuildDiffAsync));
        ApplyBuildDiffCommand = new AsyncRelayCommand(() => RunOperationAsync("Apply settings", ct => ConfirmAndApplyAsync(ApplyScope.BuildDiff, ct)));
        ApplyOptionalOverridesCommand = new AsyncRelayCommand(() => RunOperationAsync("Apply manual overrides", ct => ConfirmAndApplyAsync(ApplyScope.OptionalOverrides, ct)));

        SetNvidiaMaxPerfCommand = new AsyncRelayCommand(() => RunOperationAsync("NVIDIA power mode", _ => SetNvidiaPowerModeAsync(true)));
        SetNvidiaNormalPowerCommand = new AsyncRelayCommand(() => RunOperationAsync("NVIDIA power mode", _ => SetNvidiaPowerModeAsync(false)));
        RefreshDrsCommand = new AsyncRelayCommand(() => RunOperationAsync("Refresh NVIDIA profile", _ => RefreshDrsSettingsAsync()));

        CancelOperationCommand = new RelayCommand(CancelActiveOperation);
        RetryAdvancedActionCommand = new AsyncRelayCommand(() => _lastAdvancedRetryAction is not null ? _lastAdvancedRetryAction() : Task.CompletedTask);
        DismissAdvancedErrorCommand = new RelayCommand(() => AdvancedErrorMessage = string.Empty);
    }

    public Task InitializeAsync() => RunOperationAsync("Hardware scan", _ => RefreshAllCoreAsync());
    public Task RefreshBackupsIfIdleAsync() => IsIdle ? RunOperationAsync("Load backups", _ => RefreshBackupsAsync()) : Task.CompletedTask;

    public void CancelActiveOperation()
    {
        try { _activeCts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    public void Log(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        _uiDispatch(() =>
        {
            ActivityLogs.Insert(0, line);
            while (ActivityLogs.Count > 300)
                ActivityLogs.RemoveAt(ActivityLogs.Count - 1);
        });
    }

    private void SetAdvancedError(string message, Func<Task> retryAction)
    {
        _lastAdvancedRetryAction = retryAction;
        AdvancedErrorMessage = message;
        StatusText = message;
    }

    private async Task RunOperationAsync(
        string operationName,
        Func<CancellationToken, Task> action,
        bool cancellable = false,
        bool inlineAdvancedError = false)
    {
        if (IsBusy) return;
        if (inlineAdvancedError)
            AdvancedErrorMessage = string.Empty;

        IsBusy = true;
        using var cts = cancellable ? new CancellationTokenSource() : null;
        if (cts is not null)
        {
            _activeCts = cts;
            CanCancelOperation = true;
        }

        try
        {
            await action(cts?.Token ?? CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            StatusText = $"{operationName} canceled.";
            Log($"[CANCELED] {operationName} canceled by user.");
        }
        catch (Exception ex)
        {
            Log($"[ERROR] {operationName} failed: {ex.Message}");
            if (inlineAdvancedError)
            {
                var msg = $"Unable to complete {operationName.ToLowerInvariant()}: {ex.Message}";
                SetAdvancedError(msg, () => RunOperationAsync(operationName, action, cancellable, inlineAdvancedError));
            }
            else
            {
                StatusText = $"{operationName} failed: {ex.Message}";
                await _ui.ShowNoticeAsync($"{operationName} failed", FormatActionableError(operationName, ex));
            }
        }
        finally
        {
            CanCancelOperation = false;
            _activeCts = null;
            IsBusy = false;
        }
    }

    private async Task RefreshAllCoreAsync()
    {
        var scanTask = Task.Run(() => _workspace.ScanHardware());
        var backupsTask = Task.Run(() => _workspace.ListBackups());
        var drsTask = Task.Run(() => _workspace.ReadNvidiaDrs());
        var snapshotsTask = Task.Run(() => _workspace.ListSnapshots());
        await Task.WhenAll(scanTask, backupsTask, drsTask, snapshotsTask);

        var scan = scanTask.Result;
        var backups = backupsTask.Result;
        var drs = drsTask.Result;

        DetectedGpus.Clear();
        foreach (var gpu in scan.Gpus) DetectedGpus.Add(gpu);
        DetectedAudio.Clear();
        foreach (var aud in scan.AudioDevices) DetectedAudio.Add(aud);
        OnPropertyChanged(nameof(HasNvidiaGpu));
        OnPropertyChanged(nameof(CanUseNvidiaDrs));
        Log($"Detected {DetectedGpus.Count} GPU(s) and {DetectedAudio.Count} AMD ACP audio device(s) (Windows build {scan.WindowsBuild}).");

        ApplyBackups(backups);
        ApplyDrs(drs.Available, drs.Settings, drs.StatusMessage);
        Tools.ApplySnapshots(snapshotsTask.Result);

        await EvaluateActiveProfileDriftAsync();
    }

    private async Task RefreshBackupsAsync()
    {
        var backups = await Task.Run(() => _workspace.ListBackups());
        ApplyBackups(backups);
    }

    private void ApplyBackups(List<BackupManifest> backups)
    {
        Backups.Clear();
        BackupEntries.Clear();
        foreach (var b in backups)
        {
            Backups.Add(b);
            BackupEntries.Add(new BackupHistoryEntry(b, BackupsDirectory));
        }
        OnPropertyChanged(nameof(HasBackups));
        OnPropertyChanged(nameof(CanUndoLastApply));
    }

    private async Task RefreshDrsSettingsAsync()
    {
        var (avail, items, msg) = await Task.Run(() => _workspace.ReadNvidiaDrs());
        ApplyDrs(avail, items, msg);
    }

    private void ApplyDrs(bool available, List<DrsSettingEntry> items, string message)
    {
        NvidiaDrsItems.Clear();
        if (available)
        {
            foreach (var item in items) NvidiaDrsItems.Add(item);
        }
        var pwr = items.FirstOrDefault(i => i.SettingId == 0x1057EB71);
        NvidiaPreferMaxPerformance = pwr is not null &&
            RegistryCodec.TryParseUInt32(pwr.Value, out var pwrMode) &&
            pwrMode == 1;
        Log($"[NVAPI DRS] {message}");
    }

    private async Task LoadProfileInteractiveAsync()
    {
        if (!IsIdle) return;
        var file = _ui.BrowseFile(
            "Load OEM profile",
            "DriverTuner profile (*.json)|*.json",
            Directory.Exists(ProfilesDirectory) ? ProfilesDirectory : Environment.CurrentDirectory);
        if (file is null) return;

        await RunOperationAsync("Load profile", async _ =>
        {
            var profile = await Task.Run(() => _workspace.LoadProfile(file));
            if (profile is null)
            {
                await _ui.ShowNoticeAsync("Unable to load profile", "Choose a valid .json profile created by DriverTuner, or build a new one in Advanced.");
                return;
            }

            ActiveProfile = profile;
            ActiveProfilePath = file;
            await EvaluateActiveProfileDriftAsync();
            Log($"[PROFILE] Loaded profile '{profile.Name}' from {file} (read-only).");
        });
    }

    private async Task EvaluateActiveProfileDriftAsync()
    {
        if (ActiveProfile is null)
        {
            var profiles = await Task.Run(() => _workspace.ListProfiles());
            if (profiles.Count == 0)
            {
                LastDriftReport = null;
                HasActiveProfile = false;
                HasDrift = false;
                ActivePatchGroups.Clear();
                PendingDriftItems.Clear();
                DriftHeadline = "No OEM profile saved yet";
                DriftDetails = "Compare your laptop's OEM driver with a newer driver to create a reusable profile.";
                return;
            }
            ActiveProfilePath = profiles[0].FilePath;
            ActiveProfile = profiles[0].Profile;
        }

        var active = ActiveProfile;
        HasActiveProfile = true;
        SyncSystemTweaksFromProfile(active);

        var gpus = DetectedGpus.ToList();
        var report = await Task.Run(() => _workspace.EvaluateDrift(active, gpus));
        LastDriftReport = report;
        HasDrift = report.NeedsReapply || report.HasDriverVersionChanged;
        RebuildActivePatchGroups(active, report);

        PendingDriftItems.Clear();
        var pendingList = report.Items.Where(i => i.Status != DriftStatus.Synced).ToList();
        foreach (var item in pendingList.Take(6))
        {
            var (title, _) = SafetyClassifier.ResolveDisplayInfo(item.Expected);
            var tag = item.Status == DriftStatus.Missing ? "Missing" : "Changed";
            PendingDriftItems.Add($"{item.Vendor.ToDisplayName()}: {title} ({item.Expected.ValueName} · {tag})");
        }
        if (pendingList.Count > 6)
            PendingDriftItems.Add($"and {pendingList.Count - 6} more…");

        if (!HasDrift)
        {
            DriftHeadline = "OEM settings are active";
            DriftDetails = $"All {report.SyncedCount} saved settings from {active.Name} match your current GPU drivers.";
        }
        else if (report.HasDriverVersionChanged)
        {
            var pending = report.MissingCount + report.DriftedCount;
            DriftHeadline = "Newer GPU driver detected";
            DriftDetails = pending > 0
                ? $"Driver updated ({string.Join(", ", report.VersionChangeSummaries)}). {pending} OEM {(pending == 1 ? "setting is" : "settings are")} ready to apply."
                : $"Driver updated ({string.Join(", ", report.VersionChangeSummaries)}). All {report.SyncedCount} OEM settings are still in place.";
        }
        else
        {
            var pending = report.MissingCount + report.DriftedCount;
            DriftHeadline = $"{pending} OEM {(pending == 1 ? "setting needs" : "settings need")} to be applied";
            DriftDetails = $"{report.SyncedCount} active, {report.MissingCount} missing, {report.DriftedCount} changed compared to {active.Name}.";
        }
    }

    private void RebuildActivePatchGroups(DriverProfile profile, DriftReport report)
    {
        var statusById = new Dictionary<string, DriftStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var driftItem in report.Items)
            statusById[driftItem.Expected.Id] = driftItem.Status;

        ActivePatchGroups.Clear();
        foreach (var section in profile.Gpus)
        {
            var visible = section.Tunings
                .Where(t => t.Tier != SafetyTier.Blocked && (t.Tier == SafetyTier.Recommended || t.IsSelected))
                .ToList();
            if (visible.Count == 0) continue;

            var gpuName = GpuSelector.Pick(DetectedGpus, section.Vendor, section.HardwareId)?.Description
                ?? section.Vendor.ToGraphicsLabel();
            ActivePatchGroups.Add(new OemPatchGroup(gpuName, visible, statusById, NotifyActivePatchSelectionChanged));
        }

        var activeOverrides = profile.SystemTweaks
            .Where(t => t.IsSelected && t.Tier != SafetyTier.Blocked)
            .ToList();
        if (activeOverrides.Count > 0)
            ActivePatchGroups.Add(new OemPatchGroup("Optional manual overrides", activeOverrides, statusById, NotifyActivePatchSelectionChanged));

        HasUnsavedSelectionChanges = false;
        NotifyActivePatchCounters();
        if (!string.IsNullOrWhiteSpace(HomeFilterText) || HomeStatusFilter != HomePatchStatusFilter.All)
            ApplyHomePatchFilter();
    }

    private void ApplyHomePatchFilter()
    {
        var q = HomeFilterText.Trim();
        var statusFilter = HomeStatusFilter;
        foreach (var group in ActivePatchGroups)
        {
            var view = CollectionViewSource.GetDefaultView(group.Items);
            view.Filter = string.IsNullOrEmpty(q) && statusFilter == HomePatchStatusFilter.All
                ? null
                : obj => obj is OemPatchRow r && MatchesHomeFilter(r, q, statusFilter);
            view.Refresh();
            if (!string.IsNullOrEmpty(q) || statusFilter != HomePatchStatusFilter.All)
                group.IsExpanded = !view.IsEmpty;
        }
        OnPropertyChanged(nameof(HasHomeFilterText));
        OnPropertyChanged(nameof(HasNoHomeFilterMatches));
        OnPropertyChanged(nameof(HomeFilterEmptyMessage));
    }

    private static bool MatchesHomeFilter(OemPatchRow row, string query, HomePatchStatusFilter statusFilter)
    {
        var statusOk = statusFilter switch
        {
            HomePatchStatusFilter.Active => row.IsSynced,
            HomePatchStatusFilter.Missing => row.IsMissing,
            HomePatchStatusFilter.Changed => row.IsChanged,
            _ => true
        };
        if (!statusOk) return false;
        if (string.IsNullOrEmpty(query)) return true;

        return row.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || row.PlainDescription.Contains(query, StringComparison.OrdinalIgnoreCase)
            || row.TechnicalSubtitle.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void SetAllGroupsExpanded(bool expanded)
    {
        foreach (var group in ActivePatchGroups)
            group.IsExpanded = expanded;
    }

    private void SelectPendingOnly()
    {
        foreach (var group in ActivePatchGroups)
        {
            group.SelectPendingOnly();
            if (group.PendingCount > 0)
                group.IsExpanded = true;
        }
    }

    private void BuildOptionalOverrideGroups()
    {
        OptionalOverrideGroups.Clear();
        var rows = SystemTweakItems.Select(t => new OptionalOverrideRow(t, NotifyOptionalOverridesChanged)).ToList();

        var display = rows.Where(r => r.Item.Category is TuningCategory.SystemTweaks or TuningCategory.DisplayAndPanel).ToList();
        var amdPower = rows.Where(r => r.Item.Category == TuningCategory.PowerAndClocks && r.Item.Vendor == GpuVendor.Amd).ToList();
        var nvPower = rows.Where(r => r.Item.Category == TuningCategory.PowerAndClocks && r.Item.Vendor == GpuVendor.Nvidia).ToList();
        var other = rows.Except(display).Except(amdPower).Except(nvPower).ToList();

        if (display.Count > 0)
            OptionalOverrideGroups.Add(new OptionalOverrideGroup("Display behavior", "Desktop compositor and built-in panel frame caching overrides.", display));
        if (amdPower.Count > 0)
            OptionalOverrideGroups.Add(new OptionalOverrideGroup("AMD GPU power", "Low-power sleep and memory power-gating overrides for AMD graphics.", amdPower));
        if (nvPower.Count > 0)
            OptionalOverrideGroups.Add(new OptionalOverrideGroup("NVIDIA GPU power & clocks", "PCIe link width, dynamic P-State, and PowerMizer AC clock overrides.", nvPower));
        if (other.Count > 0)
            OptionalOverrideGroups.Add(new OptionalOverrideGroup("Other manual overrides", "Additional optional registry overrides.", other));

        NotifyOptionalOverridesChanged();
    }

    private void NotifyOptionalOverridesChanged()
    {
        OnPropertyChanged(nameof(SelectedOptionalOverrideCount));
        OnPropertyChanged(nameof(CanApplyOptionalOverrides));
        OnPropertyChanged(nameof(ApplyOptionalOverridesButtonLabel));
    }

    private void SyncSystemTweaksFromProfile(DriverProfile profile)
    {
        if (profile.SystemTweaks.Count == 0) return;
        var savedSelection = profile.SystemTweaks.ToDictionary(t => t.Id, t => t.IsSelected, StringComparer.OrdinalIgnoreCase);
        foreach (var tweak in SystemTweakItems)
        {
            if (savedSelection.TryGetValue(tweak.Id, out var isSelected))
                tweak.IsSelected = isSelected;
        }
        foreach (var row in OptionalOverrideGroups.SelectMany(g => g.Items))
            row.NotifyExternalSelectionSync();
        NotifyOptionalOverridesChanged();
    }

    private void NotifyActivePatchSelectionChanged()
    {
        HasUnsavedSelectionChanges = true;
        NotifyActivePatchCounters();
    }

    private void NotifyActivePatchCounters()
    {
        OnPropertyChanged(nameof(TotalActivePatchCount));
        OnPropertyChanged(nameof(SyncedActivePatchCount));
        OnPropertyChanged(nameof(MissingActivePatchCount));
        OnPropertyChanged(nameof(ChangedActivePatchCount));
        OnPropertyChanged(nameof(AllFilterLabel));
        OnPropertyChanged(nameof(ActiveFilterLabel));
        OnPropertyChanged(nameof(MissingFilterLabel));
        OnPropertyChanged(nameof(ChangedFilterLabel));
        OnPropertyChanged(nameof(ProfileMatchCounterText));
        OnPropertyChanged(nameof(SelectedActivePatchCount));
        OnPropertyChanged(nameof(SelectedCountText));
        OnPropertyChanged(nameof(HasSelectedActivePatches));
        OnPropertyChanged(nameof(CanApplyActiveProfile));
        OnPropertyChanged(nameof(CanReapplyFullProfile));
        OnPropertyChanged(nameof(ApplySelectedButtonLabel));
        OnPropertyChanged(nameof(HasPendingPatchItems));
    }

    private async Task SaveSelectionAndNotifyAsync()
    {
        if (ActiveProfile is null) return;
        if (SelectedActivePatchCount == 0)
        {
            await _ui.ShowNoticeAsync("No settings selected", "Check at least one setting on Home before saving it as your profile selection.");
            return;
        }

        foreach (var row in ActivePatchGroups.SelectMany(g => g.Items))
            row.Item.IsSelected = row.IsSelected;

        var profile = ActiveProfile;
        var path = ActiveProfilePath;
        ActiveProfilePath = await Task.Run(() => _workspace.SaveProfile(profile, path));
        HasUnsavedSelectionChanges = false;
        await EvaluateActiveProfileDriftAsync();
        StatusText = "Saved selection changes to OEM profile.";
        await _ui.ShowNoticeAsync("Selection saved", "Your OEM profile selection has been updated.");
    }

    private async Task SaveCurrentProfileAndNotifyAsync()
    {
        if (Diff.LastDiffResult is not null)
        {
            var tunings = Diff.RecommendedItems.Concat(Diff.AdvancedItems).ToList();
            var tweaks = SystemTweakItems.ToList();
            var drs = NvidiaDrsItems.ToList();
            var (profile, path) = await Task.Run(() => _workspace.SaveProfileFromDiff(
                ActiveProfile, Diff.LastDiffResult, tunings, tweaks, drs, ActiveProfilePath));

            ActiveProfile = profile;
            ActiveProfilePath = path;
        }
        else
        {
            var subsys = DetectedGpus.Select(g => g.SubsystemId).FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? "OEM";
            ActiveProfile ??= new DriverProfile { Name = $"OEM Profile ({subsys})", SubsystemId = subsys };
            ActiveProfile.SystemTweaks = SystemTweakItems.ToList();
            ActiveProfile.NvidiaDrsSettings = NvidiaDrsItems.ToList();
            var prof = ActiveProfile;
            var existingPath = ActiveProfilePath;
            ActiveProfilePath = await Task.Run(() => _workspace.SaveProfile(prof, existingPath));
        }

        Log($"[PROFILE] Saved profile to {ActiveProfilePath}");
        StatusText = $"Saved OEM profile: {Path.GetFileName(ActiveProfilePath)}";
        await EvaluateActiveProfileDriftAsync();
        await _ui.ShowNoticeAsync("Profile saved", $"Saved OEM profile to:\n{ActiveProfilePath}");
    }

    private List<TuningDeltaItem> CollectSelectedTuningsForApply(ApplyScope scope)
    {
        IEnumerable<TuningDeltaItem> source = scope switch
        {
            ApplyScope.ActiveProfile when ActiveProfile is not null =>
                ActiveProfile.Gpus.SelectMany(g => g.Tunings).Concat(ActiveProfile.SystemTweaks),
            ApplyScope.BuildDiff =>
                Diff.RecommendedItems.Concat(Diff.AdvancedItems),
            ApplyScope.OptionalOverrides =>
                SystemTweakItems,
            _ => []
        };

        return source.Where(t => t.IsSelected && t.Tier != SafetyTier.Blocked).ToList();
    }

    private async Task DryRunBuildDiffAsync(CancellationToken ct)
    {
        var selected = CollectSelectedTuningsForApply(ApplyScope.BuildDiff);
        var (res, _) = await _workspace.DryRunApplyAsync(selected, DetectedGpus.ToList(), ct);
        foreach (var line in res.Logs) Log(line);
        var summary = $"Ready to apply: {FormatCount(res.AppliedCount, "setting", "settings")}\nSkipped for safety: {res.SkippedBlockedCount}\nReboot recommended: {(res.RebootRecommended ? "Yes" : "No")}\n\nOpen History › Activity log to view every entry.";
        await _ui.ShowNoticeAsync("Preview", summary);
    }

    private async Task ApplySelectedHomeRowsAsync(CancellationToken ct)
    {
        if (ActiveProfile is null)
        {
            await _ui.ShowNoticeAsync("No profile loaded", "Create an OEM profile in Advanced › Build profile first.");
            return;
        }

        var selected = ActivePatchGroups
            .SelectMany(g => g.Items)
            .Where(r => r.IsSelected && r.Item.Tier != SafetyTier.Blocked)
            .Select(r => r.Item)
            .ToList();

        await ConfirmAndApplyItemsAsync(selected, "OEM setting", applyProfileDrs: true, ct);
    }

    private async Task ApplyFullActiveProfileAsync(CancellationToken ct)
    {
        if (ActiveProfile is null)
        {
            await _ui.ShowNoticeAsync("No profile loaded", "Create an OEM profile in Advanced › Build profile first.");
            return;
        }

        var selected = CollectSelectedTuningsForApply(ApplyScope.ActiveProfile);
        await ConfirmAndApplyItemsAsync(selected, "OEM setting", applyProfileDrs: true, ct);
    }

    private Task ConfirmAndApplyAsync(ApplyScope scope, CancellationToken ct)
    {
        var selected = CollectSelectedTuningsForApply(scope);
        var kindLabel = scope == ApplyScope.OptionalOverrides ? "manual override" : "OEM setting";
        return ConfirmAndApplyItemsAsync(selected, kindLabel, applyProfileDrs: scope == ApplyScope.ActiveProfile, ct);
    }

    private async Task ConfirmAndApplyItemsAsync(
        List<TuningDeltaItem> selected,
        string kindLabel,
        bool applyProfileDrs,
        CancellationToken ct)
    {
        if (selected.Count == 0)
        {
            await _ui.ShowNoticeAsync("No settings selected", "Check at least one setting before applying.");
            return;
        }

        var noun = selected.Count == 1 ? kindLabel : $"{kindLabel}s";

        var proceed = await _ui.ConfirmApplyAsync(
            $"Apply {selected.Count} {noun}?",
            "A registry backup and clickable .reg revert script are saved automatically before writing any values.",
            $"Apply {selected.Count} {noun}",
            this);
        if (!proceed) return;

        var options = new ApplyOptions(
            CreateRestorePoint: CreateRestorePoint,
            LiveRestartDriver: LiveRestartDriver,
            WatchdogSeconds: 15);

        await ExecuteApplyTransactionUiAsync(
            selected,
            options,
            applyProfileDrs: applyProfileDrs,
            isSelfTest: false,
            ct);
    }

    private async Task ExecuteApplyTransactionUiAsync(
        IReadOnlyList<TuningDeltaItem> items,
        ApplyOptions options,
        bool applyProfileDrs,
        bool isSelfTest,
        CancellationToken ct)
    {
        var outcome = await _workspace.ExecuteApplyTransactionAsync(
            items,
            options,
            prompter: _ui,
            activeProfile: isSelfTest ? null : ActiveProfile,
            activeProfilePath: isSelfTest ? null : ActiveProfilePath,
            applyProfileDrs: applyProfileDrs,
            liveGpus: DetectedGpus.ToList(),
            ct: ct);

        foreach (var line in outcome.ApplyResult.Logs) Log(line);
        foreach (var line in outcome.FinalizationLogs) Log(line);

        if (!outcome.ApplyResult.Success)
        {
            await _ui.ShowNoticeAsync(
                isSelfTest ? "Safety test failed" : "Unable to apply settings",
                $"{outcome.ApplyResult.ErrorMessage ?? "Registry write failed."}\n\nAny partial changes were reverted automatically. Verify DriverTuner is running as Administrator.");
            return;
        }

        if (!options.LiveRestartDriver && outcome.ApplyResult.RebootRecommended)
        {
            await _ui.ShowNoticeAsync(
                "Reboot recommended",
                $"Applied {FormatCount(outcome.ApplyResult.AppliedCount, "setting", "settings")}.\n\nRestart Windows to activate service or system settings:\n- {string.Join("\n- ", outcome.ApplyResult.RebootTriggerKeys)}");
        }

        if (isSelfTest)
        {
            Log($"[SAFETY TEST] Kept={outcome.ChangesKept} | {outcome.OutcomeMessage}");
            await RefreshBackupsAsync();
            await _ui.ShowNoticeAsync("Safety test finished", outcome.OutcomeMessage);
            return;
        }

        Log($"[APPLY] {outcome.OutcomeMessage}");
        StatusText = outcome.OutcomeMessage;
        await RefreshBackupsAsync();
        await EvaluateActiveProfileDriftAsync();
    }

    private async Task UndoLastApplyAsync()
    {
        await RefreshBackupsAsync();
        var latest = Backups.FirstOrDefault();
        if (latest is null)
        {
            await _ui.ShowNoticeAsync("No backups yet", "A backup is created automatically the first time you apply settings.");
            return;
        }
        await RestoreBackupManifestAsync(latest);
    }

    private async Task RestoreBackupManifestAsync(BackupManifest manifest)
    {
        var proceed = await _ui.ConfirmAsync(
            "Restore previous settings?",
            $"This restores {FormatCount(manifest.Entries.Count, "saved registry value", "saved registry values")} from {manifest.CreatedAt:yyyy-MM-dd HH:mm:ss} and restarts the affected GPU driver.",
            "Restore backup");
        if (!proceed) return;

        var msg = await _workspace.RestoreBackupAsync(manifest);
        Log($"[ROLLBACK] {msg}");
        StatusText = msg;
        await EvaluateActiveProfileDriftAsync();
        await _ui.ShowNoticeAsync("Settings restored", msg);
    }

    private async Task SetNvidiaPowerModeAsync(bool preferMaxPerformance)
    {
        var (_, _, msg) = await Task.Run(() => _workspace.SetNvidiaPowerManagementMode(preferMaxPerformance));
        Log($"[NVAPI DRS] {msg}");
        StatusText = msg;
        await RefreshDrsSettingsAsync();
        await _ui.ShowNoticeAsync("NVIDIA power mode", msg);
    }

    private static string FormatActionableError(string operationName, Exception ex)
    {
        var recovery = ex switch
        {
            UnauthorizedAccessException => "Close and re-open DriverTuner as Administrator, then try again.",
            FileNotFoundException or DirectoryNotFoundException => "Verify the selected file or folder still exists, choose it again, and retry.",
            IOException => "Close any program or installer using these files, then try again.",
            _ => "Verify DriverTuner is running as Administrator, check History › Activity log for details, and try again."
        };
        return $"{operationName} could not complete: {ex.Message}\n\nNext step: {recovery}";
    }

    private static string FormatCount(int count, string singular, string plural) =>
        $"{count} {(count == 1 ? singular : plural)}";
}
