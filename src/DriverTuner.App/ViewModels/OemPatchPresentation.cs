using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using DriverTuner.App.Infrastructure;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;
using DriverTuner.Core.Safety;

namespace DriverTuner.App.ViewModels;

public enum HomePatchStatusFilter
{
    All,
    Active,
    Missing,
    Changed
}

/// <summary>
/// Presentation row around a TuningDeltaItem with live drift status and opt-in Home selection state.
/// </summary>
public sealed class OemPatchRow : INotifyPropertyChanged
{
    private readonly Action _onSelectionChanged;
    private bool _isSelected;

    public TuningDeltaItem Item { get; }
    public string Title { get; }
    public string PlainDescription { get; }
    public string CategoryLabel { get; }
    public string TechnicalSubtitle { get; }
    public string FullTechnicalValue { get; }
    public bool HasTruncatedValue { get; }
    public DriftStatus? SyncStatus { get; }

    public string StatusLabel => SyncStatus switch
    {
        DriftStatus.Synced => "Active",
        DriftStatus.Missing => "Missing",
        DriftStatus.Drifted => "Changed",
        _ => string.Empty
    };

    public bool HasStatusLabel => !string.IsNullOrEmpty(StatusLabel);
    public bool IsPending => SyncStatus is DriftStatus.Missing or DriftStatus.Drifted;
    public bool IsSynced => SyncStatus == DriftStatus.Synced;
    public bool IsMissing => SyncStatus == DriftStatus.Missing;
    public bool IsChanged => SyncStatus == DriftStatus.Drifted;

    /// <summary>
    /// Home opt-in selection state (starts unchecked on load per manual opt-in flow).
    /// Does not mutate Item.IsSelected on disk until Save selection is explicitly clicked.
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            _onSelectionChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public OemPatchRow(TuningDeltaItem item, DriftStatus? syncStatus, Action onSelectionChanged, bool initiallySelected = false)
    {
        Item = item;
        SyncStatus = syncStatus;
        _onSelectionChanged = onSelectionChanged;
        _isSelected = initiallySelected;

        var (title, desc) = SafetyClassifier.ResolveDisplayInfo(item);
        Title = title;
        PlainDescription = desc;
        CategoryLabel = FormatCategory(item.Category);

        var oemShort = TruncateValue(item.OemValue, 36);
        var retFull = string.IsNullOrEmpty(item.RetailValue) ? "not set" : item.RetailValue;
        var retShort = string.IsNullOrEmpty(item.RetailValue) ? "not set" : TruncateValue(item.RetailValue, 28);
        var rebootSuffix = item.RequiresReboot ? " · Reboot needed" : string.Empty;
        TechnicalSubtitle = $"{item.ValueName} · OEM: {oemShort} · Newer: {retShort}{rebootSuffix}";
        FullTechnicalValue = $"{item.DisplayKeyPath}\nOEM: {item.OemValue}\nNewer: {retFull}";
        HasTruncatedValue = item.OemValue.Length > 36 || (!string.IsNullOrEmpty(item.RetailValue) && item.RetailValue.Length > 28);
    }

    internal void SetSelectedSilent(bool value)
    {
        if (_isSelected == value) return;
        _isSelected = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
    }

    private static string FormatCategory(TuningCategory category) => category switch
    {
        TuningCategory.DisplayAndPanel => "Display & panel",
        TuningCategory.PowerAndClocks => "Power & clocks",
        TuningCategory.HybridAndOem => "Hybrid laptop",
        TuningCategory.ServiceTweaks => "Driver service",
        TuningCategory.SystemTweaks => "Windows display",
        TuningCategory.AudioExtension => "Audio",
        TuningCategory.NvidiaDrs => "NVIDIA profile",
        _ => "Other"
    };

    private static string TruncateValue(string value, int maxLen) =>
        value.Length <= maxLen ? value : value[..(maxLen - 1)] + "…";
}

/// <summary>
/// Per-GPU collapsible group shown on Home with live counts, status badge, and bulk selection controls.
/// </summary>
public sealed class OemPatchGroup : INotifyPropertyChanged
{
    private readonly Action _onGroupSelectionChanged;
    private readonly string _categoryBreakdown;

    public string HeaderTitle { get; }
    public ObservableCollection<OemPatchRow> Items { get; }
    public ICommand SelectAllCommand { get; }
    public ICommand ClearAllCommand { get; }
    public ICommand ToggleExpandCommand { get; }

    private bool _isExpanded;
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }

    public int TotalCount => Items.Count;
    public int SelectedCount => Items.Count(r => r.IsSelected);
    public int ActiveCount => Items.Count(r => r.IsSynced);
    public int MissingCount => Items.Count(r => r.IsMissing);
    public int ChangedCount => Items.Count(r => r.IsChanged);
    public int PendingCount => Items.Count(r => r.IsPending);
    public bool HasPending => PendingCount > 0;
    public bool IsAllSynced => PendingCount == 0;

    public string GpuStatusBadgeText => HasPending ? "Needs attention" : "Synced";

    public string GpuSummaryLine => HasPending
        ? $"{ActiveCount} of {TotalCount} active · {PendingCount} {(PendingCount == 1 ? "change" : "changes")}"
        : $"{ActiveCount} of {TotalCount} settings active";

    public string SummaryText
    {
        get
        {
            var selected = SelectedCount;
            var total = TotalCount;
            var pending = PendingCount;
            if (selected > 0)
            {
                var pendingNote = pending > 0 ? $" · {pending} pending" : string.Empty;
                return $"{selected} of {total} selected{pendingNote} · {_categoryBreakdown}";
            }

            if (pending > 0)
                return $"{pending} of {total} need attention · {_categoryBreakdown}";

            return $"{total} {(total == 1 ? "setting" : "settings")} active · {_categoryBreakdown}";
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public OemPatchGroup(
        string headerTitle,
        IEnumerable<TuningDeltaItem> tunings,
        IReadOnlyDictionary<string, DriftStatus> statusById,
        Action onGroupSelectionChanged)
    {
        HeaderTitle = headerTitle;
        _onGroupSelectionChanged = onGroupSelectionChanged;

        var rows = tunings.Select(t =>
        {
            DriftStatus? status = statusById.TryGetValue(t.Id, out var s) ? s : null;
            return new OemPatchRow(t, status, NotifySelectionChanged, initiallySelected: false);
        }).ToList();

        Items = new ObservableCollection<OemPatchRow>(rows);
        SelectAllCommand = new RelayCommand(SelectAll);
        ClearAllCommand = new RelayCommand(ClearAll);
        ToggleExpandCommand = new RelayCommand(() => IsExpanded = !IsExpanded);

        var parts = rows
            .GroupBy(r => r.CategoryLabel)
            .OrderByDescending(g => g.Count())
            .Select(g => $"{g.Count()} {g.Key.ToLowerInvariant()}");
        _categoryBreakdown = string.Join(", ", parts);
    }

    public void SelectAll()
    {
        foreach (var row in Items) row.SetSelectedSilent(true);
        NotifySelectionChanged();
    }

    public void ClearAll()
    {
        foreach (var row in Items) row.SetSelectedSilent(false);
        NotifySelectionChanged();
    }

    public void SelectPendingOnly()
    {
        foreach (var row in Items) row.SetSelectedSilent(row.IsPending);
        NotifySelectionChanged();
    }

    private void NotifySelectionChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedCount)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SummaryText)));
        _onGroupSelectionChanged();
    }
}

/// <summary>
/// Presentation row for one saved registry entry inside a History backup disclosure.
/// </summary>
public sealed class BackupSettingPreview
{
    public string ValueName { get; }
    public string TargetPath { get; }
    public string RestoreSummary { get; }

    public BackupSettingPreview(BackupEntry entry)
    {
        ValueName = entry.ValueName;
        TargetPath = $@"{entry.RegistryHive}\{entry.FullSubKeyPath}";
        RestoreSummary = entry.ExistedBefore
            ? $"Restores {entry.PreviousValue ?? "(empty)"} (applied {entry.AppliedValue})"
            : $"Removes key (did not exist before · applied {entry.AppliedValue})";
    }
}

/// <summary>
/// Presentation wrapper around a BackupManifest for the Stitch History list.
/// </summary>
public sealed class BackupHistoryEntry : INotifyPropertyChanged
{
    private bool _isExpanded;

    public BackupManifest Manifest { get; }
    public string TimestampLabel { get; }
    public string Description { get; }
    public string SummarySubtitle { get; }
    public string IncludedSettingsHeader { get; }
    public string FolderPath { get; }
    public IReadOnlyList<BackupSettingPreview> Entries { get; }
    public ICommand ToggleExpandCommand { get; }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public BackupHistoryEntry(BackupManifest manifest, string fallbackBackupsDirectory)
    {
        Manifest = manifest;
        TimestampLabel = manifest.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        Description = string.IsNullOrWhiteSpace(manifest.Description)
            ? "Automatic pre-apply backup"
            : manifest.Description;

        var count = manifest.Entries.Count;
        var countText = $"{count} {(count == 1 ? "saved setting" : "saved settings")}";
        var restorePointText = manifest.RestorePointCreated ? " · Restore point created" : string.Empty;
        SummarySubtitle = $"{countText}{restorePointText}";
        IncludedSettingsHeader = $"Included settings ({count})";

        var manifestDir = string.IsNullOrWhiteSpace(manifest.ManifestFilePath)
            ? null
            : Path.GetDirectoryName(manifest.ManifestFilePath);
        FolderPath = !string.IsNullOrWhiteSpace(manifestDir) && Directory.Exists(manifestDir)
            ? manifestDir
            : fallbackBackupsDirectory;

        Entries = manifest.Entries.Select(e => new BackupSettingPreview(e)).ToList();
        ToggleExpandCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
    }
}

/// <summary>
/// Presentation row for an Optional manual override in Advanced › Optional settings.
/// </summary>
public sealed class OptionalOverrideRow : INotifyPropertyChanged
{
    private readonly Action _onChanged;

    public TuningDeltaItem Item { get; }
    public string Title => Item.Title;
    public string Description => Item.Description;
    public string TargetLabel => Item.Vendor == GpuVendor.Unknown ? "Windows" : Item.Vendor.ToDisplayName();
    public string MetadataLine { get; }

    public bool IsSelected
    {
        get => Item.IsSelected;
        set
        {
            if (Item.IsSelected == value) return;
            Item.IsSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            _onChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public OptionalOverrideRow(TuningDeltaItem item, Action onChanged)
    {
        Item = item;
        _onChanged = onChanged;
        var def = string.IsNullOrWhiteSpace(item.RetailValue) ? "driver default" : item.RetailValue;
        var reboot = item.RequiresReboot ? " · Reboot required" : string.Empty;
        MetadataLine = $"Target: {TargetLabel} · Key: {item.ValueName} ({item.OemValue}) · Default: {def}{reboot}";
    }

    internal void NotifyExternalSelectionSync() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
}

/// <summary>
/// Grouped Settings-style section in Advanced › Optional settings.
/// </summary>
public sealed class OptionalOverrideGroup
{
    public string Title { get; }
    public string Subtitle { get; }
    public ObservableCollection<OptionalOverrideRow> Items { get; }

    public OptionalOverrideGroup(string title, string subtitle, IEnumerable<OptionalOverrideRow> items)
    {
        Title = title;
        Subtitle = subtitle;
        Items = new ObservableCollection<OptionalOverrideRow>(items);
    }
}

/// <summary>
/// Saved live registry snapshot choice for Advanced › Snapshots & tools.
/// </summary>
public sealed record SavedSnapshotOption(string FilePath, string DisplayName, DateTimeOffset CapturedAt)
{
    public override string ToString() => DisplayName;
}
