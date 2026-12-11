using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Data;
using System.Windows.Input;
using DriverTuner.App.Infrastructure;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;
using DriverTuner.Core.Workflow;

namespace DriverTuner.App.ViewModels;

/// <summary>
/// Screen ViewModel for Advanced › Build profile (OEM vs Retail INF diffing, tier selection, and search).
/// </summary>
public sealed class DiffWorkspaceViewModel : ObservableObject
{
    private readonly DriverTunerWorkspace _workspace;
    private readonly IAppInteractionSeam _ui;
    private readonly Action<Action> _uiDispatch;
    private readonly Func<IReadOnlyList<GpuDeviceInfo>> _getDetectedGpus;
    private readonly Func<string, Func<CancellationToken, Task>, bool, bool, Task> _runOperation;
    private readonly Action<string> _log;
    private readonly Action<string> _setStatus;
    private readonly Action<string, Func<Task>> _setAdvancedError;
    private readonly Func<bool> _isBusy;

    private int _autoSuggestGeneration;
    private string? _lastAutoSuggestedOem;
    private string? _lastAutoSuggestedRetail;

    public ObservableCollection<TuningDeltaItem> RecommendedItems { get; } = [];
    public ObservableCollection<TuningDeltaItem> AdvancedItems { get; } = [];
    public ObservableCollection<TuningDeltaItem> BlockedItems { get; } = [];

    public DiffResult? LastDiffResult { get; private set; }

    private string _oemSourcePath = string.Empty;
    public string OemSourcePath
    {
        get => _oemSourcePath;
        set
        {
            if (SetField(ref _oemSourcePath, value))
                OnPropertyChanged(nameof(CanRunDiff));
        }
    }

    private string _retailSourcePath = string.Empty;
    public string RetailSourcePath
    {
        get => _retailSourcePath;
        set
        {
            if (SetField(ref _retailSourcePath, value))
                OnPropertyChanged(nameof(CanRunDiff));
        }
    }

    private GpuVendor _selectedVendor = GpuVendor.Amd;
    public GpuVendor SelectedVendor
    {
        get => _selectedVendor;
        set
        {
            if (SetField(ref _selectedVendor, value))
                _ = AutoSuggestWorkspacePathsAsync(value, overwriteOnlyIfAutoSuggested: true);
        }
    }

    private SafetyTier _selectedDiffTier = SafetyTier.Recommended;
    public SafetyTier SelectedDiffTier
    {
        get => _selectedDiffTier;
        set
        {
            if (SetField(ref _selectedDiffTier, value))
                NotifyDiffFilterStates();
        }
    }

    private string _diffFilterText = string.Empty;
    public string DiffFilterText
    {
        get => _diffFilterText;
        set
        {
            if (SetField(ref _diffFilterText, value))
                RefreshDiffFilters();
        }
    }

    public bool HasDiffFilterText => !string.IsNullOrWhiteSpace(DiffFilterText);

    public bool HasNoDiffFilterMatches
    {
        get
        {
            if (!HasDiffFilterText) return false;
            var (count, view) = SelectedDiffTier switch
            {
                SafetyTier.Advanced => (AdvancedItems.Count, CollectionViewSource.GetDefaultView(AdvancedItems)),
                SafetyTier.Blocked => (BlockedItems.Count, CollectionViewSource.GetDefaultView(BlockedItems)),
                _ => (RecommendedItems.Count, CollectionViewSource.GetDefaultView(RecommendedItems))
            };
            return count > 0 && view.IsEmpty;
        }
    }

    public string DiffFilterEmptyMessage => $"No settings match \"{DiffFilterText.Trim()}\".";

    private string _diffSummary = "Select an OEM driver folder and a newer driver installer, then click Compare.";
    public string DiffSummary { get => _diffSummary; set => SetField(ref _diffSummary, value); }

    private bool _hasDiffResults;
    public bool HasDiffResults
    {
        get => _hasDiffResults;
        set
        {
            if (SetField(ref _hasDiffResults, value))
            {
                OnPropertyChanged(nameof(CanSaveOrApplyDiff));
                OnPropertyChanged(nameof(HasZeroDifferencesAfterCompare));
            }
        }
    }

    private bool _hasCompletedDiff;
    public bool HasCompletedDiff
    {
        get => _hasCompletedDiff;
        private set
        {
            if (SetField(ref _hasCompletedDiff, value))
                OnPropertyChanged(nameof(HasZeroDifferencesAfterCompare));
        }
    }

    public bool HasZeroDifferencesAfterCompare => HasCompletedDiff && !HasDiffResults;
    public bool CanRunDiff => !_isBusy() && !string.IsNullOrWhiteSpace(OemSourcePath) && !string.IsNullOrWhiteSpace(RetailSourcePath);
    public bool CanSaveOrApplyDiff => !_isBusy() && HasDiffResults;

    public void NotifyBusyStateChanged()
    {
        OnPropertyChanged(nameof(CanRunDiff));
        OnPropertyChanged(nameof(CanSaveOrApplyDiff));
    }

    private TuningDeltaItem? _selectedTuningItem;
    public TuningDeltaItem? SelectedTuningItem
    {
        get => _selectedTuningItem;
        set
        {
            if (SetField(ref _selectedTuningItem, value))
                OnPropertyChanged(nameof(SelectedItemInspectorText));
        }
    }

    public string SelectedItemInspectorText => FormatInspectorText(
        SelectedTuningItem,
        "Select a row above to inspect or copy its full key, value, and details.");

    public string RecommendedTabHeader => RecommendedItems.Count > 0
        ? $"Included OEM settings ({RecommendedItems.Count})"
        : "Included OEM settings";
    public string AdvancedTabHeader => AdvancedItems.Count > 0
        ? $"Unclassified (opt-in) ({AdvancedItems.Count})"
        : "Unclassified (opt-in)";
    public string BlockedTabHeader => BlockedItems.Count > 0
        ? $"Protected (skipped) ({BlockedItems.Count})"
        : "Protected (skipped)";

    public ICommand BrowseOemCommand { get; }
    public ICommand BrowseRetailCommand { get; }
    public ICommand ScanDriverStoreCommand { get; }
    public ICommand RunDiffCommand { get; }
    public ICommand ClearDiffFilterCommand { get; }

    public DiffWorkspaceViewModel(
        DriverTunerWorkspace workspace,
        IAppInteractionSeam ui,
        Action<Action> uiDispatch,
        Func<IReadOnlyList<GpuDeviceInfo>> getDetectedGpus,
        Func<string, Func<CancellationToken, Task>, bool, bool, Task> runOperation,
        Action<string> log,
        Action<string> setStatus,
        Action<string, Func<Task>> setAdvancedError,
        Func<bool>? isBusy = null)
    {
        _workspace = workspace;
        _ui = ui;
        _uiDispatch = uiDispatch;
        _getDetectedGpus = getDetectedGpus;
        _runOperation = runOperation;
        _log = log;
        _setStatus = setStatus;
        _setAdvancedError = setAdvancedError;
        _isBusy = isBusy ?? (() => false);

        BrowseOemCommand = new RelayCommand(() =>
        {
            var folder = _ui.BrowseFolder("Select OEM driver folder");
            if (folder is not null) OemSourcePath = folder;
        });

        BrowseRetailCommand = new RelayCommand(() =>
        {
            var file = _ui.BrowseFile(
                "Select newer driver installer or archive",
                "Driver installer (*.exe;*.7z)|*.exe;*.7z|All files (*.*)|*.*");
            if (file is not null) RetailSourcePath = file;
        });

        ScanDriverStoreCommand = new AsyncRelayCommand(() =>
            _runOperation("Find in DriverStore", _ => SelectLatestDriverStorePackageAsync(), false, false));

        RunDiffCommand = new AsyncRelayCommand(RunDiffAsync);
        ClearDiffFilterCommand = new RelayCommand(() => DiffFilterText = string.Empty);

        CollectionViewSource.GetDefaultView(RecommendedItems).Filter = MatchesDiffFilter;
        CollectionViewSource.GetDefaultView(AdvancedItems).Filter = MatchesDiffFilter;
        CollectionViewSource.GetDefaultView(BlockedItems).Filter = MatchesDiffFilter;

        _ = AutoSuggestWorkspacePathsAsync(_selectedVendor, overwriteOnlyIfAutoSuggested: false);
    }

    public static string FormatInspectorText(TuningDeltaItem? item, string fallback)
    {
        if (item is null) return fallback;
        var ret = string.IsNullOrEmpty(item.RetailValue) ? "not set" : item.RetailValue;
        var note = !string.IsNullOrWhiteSpace(item.BlockReason) ? item.BlockReason : item.Description;
        return string.IsNullOrWhiteSpace(note)
            ? $"{item.DisplayKeyPath}  ·  OEM: {item.OemValue}  ·  Newer: {ret}"
            : $"{item.DisplayKeyPath}  ·  OEM: {item.OemValue}  ·  Newer: {ret}\n{note}";
    }

    public async Task RunDiffAsync()
    {
        if (string.IsNullOrWhiteSpace(OemSourcePath) || string.IsNullOrWhiteSpace(RetailSourcePath))
        {
            _setAdvancedError("Select both OEM and newer driver sources before comparing.", RunDiffAsync);
            return;
        }

        if (!_getDetectedGpus().Any(g => g.Vendor == SelectedVendor))
        {
            _setAdvancedError(
                $"No {SelectedVendor.ToDisplayName()} GPU detected. Switch Target GPU above or refresh on Home.",
                RunDiffAsync);
            return;
        }

        await _runOperation("Compare drivers", async ct =>
        {
            var progress = new Progress<string>(m =>
            {
                _setStatus(m);
                _log($"[EXTRACT] {m}");
            });

            var diff = await Task.Run(() => _workspace.AnalyzeDriverPackagesAsync(
                SelectedVendor, OemSourcePath, RetailSourcePath, progress: progress, ct: ct), ct);

            PopulateDiffResults(diff,
                $"{diff.Vendor.ToDisplayName()}: OEM {diff.OemDriverVersion} vs Newer {diff.RetailDriverVersion} " +
                $"({diff.RecommendedCount} included, {diff.AdvancedCount} unclassified, {diff.BlockedCount} skipped)");

            foreach (var w in diff.Warnings) _log($"[DIFF WARN] {w}");
            _log($"[DIFF] {DiffSummary}");
        }, true, true);
    }

    public async Task<bool> RunLiveSnapshotDiffAsync(string snapshotPath)
    {
        var vendor = SelectedVendor;
        var diff = await Task.Run(() => _workspace.DiffAgainstSnapshot(snapshotPath, vendor));
        if (diff is null) return false;

        PopulateDiffResults(diff,
            $"Snapshot diff ({diff.Vendor.ToDisplayName()}): {diff.RecommendedCount} included, {diff.AdvancedCount} unclassified, {diff.BlockedCount} skipped");
        foreach (var w in diff.Warnings) _log($"[SNAPSHOT WARN] {w}");
        _log($"[SNAPSHOT DIFF] {DiffSummary}");
        return true;
    }

    private async Task SelectLatestDriverStorePackageAsync()
    {
        var vendor = SelectedVendor;
        var candidates = await Task.Run(() => _workspace.ScanDriverStore(vendor));
        if (candidates.Count == 0)
        {
            await _ui.ShowNoticeAsync(
                "No driver package found",
                "No matching package was found in Windows DriverStore. Choose an extracted OEM driver folder using Browse instead.");
            return;
        }

        OemSourcePath = candidates[0].FolderPath;
        _setStatus($"Selected latest DriverStore package: {candidates[0].InfFileName}");
        _log($"[DRIVERSTORE] Selected {candidates[0].FolderPath}");
    }

    private void PopulateDiffResults(DiffResult diff, string summary)
    {
        LastDiffResult = diff;
        RecommendedItems.Clear();
        AdvancedItems.Clear();
        BlockedItems.Clear();

        foreach (var item in diff.Items)
        {
            switch (item.Tier)
            {
                case SafetyTier.Recommended: RecommendedItems.Add(item); break;
                case SafetyTier.Advanced: AdvancedItems.Add(item); break;
                case SafetyTier.Blocked: BlockedItems.Add(item); break;
            }
        }

        DiffSummary = summary;
        _setStatus(summary);
        HasCompletedDiff = true;
        HasDiffResults = RecommendedItems.Count > 0 || AdvancedItems.Count > 0 || BlockedItems.Count > 0;

        if (RecommendedItems.Count > 0)
            SelectedDiffTier = SafetyTier.Recommended;
        else if (AdvancedItems.Count > 0)
            SelectedDiffTier = SafetyTier.Advanced;
        else if (BlockedItems.Count > 0)
            SelectedDiffTier = SafetyTier.Blocked;

        SelectedTuningItem = RecommendedItems.FirstOrDefault()
            ?? AdvancedItems.FirstOrDefault()
            ?? BlockedItems.FirstOrDefault();

        OnPropertyChanged(nameof(RecommendedTabHeader));
        OnPropertyChanged(nameof(AdvancedTabHeader));
        OnPropertyChanged(nameof(BlockedTabHeader));
        OnPropertyChanged(nameof(CanSaveOrApplyDiff));
        OnPropertyChanged(nameof(HasZeroDifferencesAfterCompare));
        RefreshDiffFilters();
    }

    private bool MatchesDiffFilter(object obj)
    {
        if (string.IsNullOrWhiteSpace(DiffFilterText)) return true;
        if (obj is not TuningDeltaItem item) return true;
        var q = DiffFilterText.Trim();
        return item.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.ValueName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.DisplayKeyPath.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.Description.Contains(q, StringComparison.OrdinalIgnoreCase)
            || (item.BlockReason?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private void RefreshDiffFilters()
    {
        CollectionViewSource.GetDefaultView(RecommendedItems).Refresh();
        CollectionViewSource.GetDefaultView(AdvancedItems).Refresh();
        CollectionViewSource.GetDefaultView(BlockedItems).Refresh();
        NotifyDiffFilterStates();
    }

    private void NotifyDiffFilterStates()
    {
        OnPropertyChanged(nameof(HasDiffFilterText));
        OnPropertyChanged(nameof(HasNoDiffFilterMatches));
        OnPropertyChanged(nameof(DiffFilterEmptyMessage));
    }

    private async Task AutoSuggestWorkspacePathsAsync(GpuVendor vendor, bool overwriteOnlyIfAutoSuggested)
    {
        var generation = Interlocked.Increment(ref _autoSuggestGeneration);
        var (suggestedOem, suggestedRetail) = await Task.Run(() =>
        {
            var cwd = Environment.CurrentDirectory;
            var oemRoot = Path.Combine(cwd, "OEM");
            var retailRoot = Path.Combine(cwd, "Retail");
            string? oem = null;
            string? retail = null;

            if (Directory.Exists(oemRoot))
            {
                var token = vendor == GpuVendor.Nvidia ? "nv" : "amd";
                var vendorSub = Directory.EnumerateDirectories(oemRoot)
                    .FirstOrDefault(d => Path.GetFileName(d).Contains(token, StringComparison.OrdinalIgnoreCase));
                oem = vendorSub ?? oemRoot;
            }

            if (Directory.Exists(retailRoot))
            {
                var pattern = vendor == GpuVendor.Nvidia ? "*notebook*.exe" : "*amd*.exe";
                retail = Directory.EnumerateFiles(retailRoot, pattern).FirstOrDefault() ?? retailRoot;
            }

            return (oem, retail);
        });

        _uiDispatch(() =>
        {
            if (Volatile.Read(ref _autoSuggestGeneration) != generation)
                return;

            if (suggestedOem is not null &&
                (!overwriteOnlyIfAutoSuggested || string.IsNullOrWhiteSpace(OemSourcePath) ||
                 string.Equals(OemSourcePath, _lastAutoSuggestedOem, StringComparison.OrdinalIgnoreCase)))
            {
                OemSourcePath = suggestedOem;
                _lastAutoSuggestedOem = suggestedOem;
            }

            if (suggestedRetail is not null &&
                (!overwriteOnlyIfAutoSuggested || string.IsNullOrWhiteSpace(RetailSourcePath) ||
                 string.Equals(RetailSourcePath, _lastAutoSuggestedRetail, StringComparison.OrdinalIgnoreCase)))
            {
                RetailSourcePath = suggestedRetail;
                _lastAutoSuggestedRetail = suggestedRetail;
            }
        });
    }
}
