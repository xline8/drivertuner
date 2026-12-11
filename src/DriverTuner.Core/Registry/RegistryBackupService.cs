using System.Text;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;

namespace DriverTuner.Core.RegistryOps;

public sealed class RegistryBackupService
{
    private readonly WorkspaceFileStore _store;
    private readonly IRegistryStore _registry;

    public string BackupsRootDirectory => _store.RootDirectory;

    public RegistryBackupService(string? backupsRootDirectory = null, IRegistryStore? registry = null)
    {
        _store = new WorkspaceFileStore(backupsRootDirectory ?? WorkspaceFileStore.GetDefaultSubdirectory("backups"));
        _registry = registry ?? Win32RegistryStore.Instance;
    }

    public BackupManifest CapturePreApplyBackup(
        string description,
        IReadOnlyList<(RegistryHiveKind Hive, string FullSubKey, string ValueName, RegistryValueKindEx TargetKind, string TargetValue)> targets)
    {
        Directory.CreateDirectory(BackupsRootDirectory);

        var timestamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss");
        var id = $"{timestamp}_{Guid.NewGuid().ToString("N")[..6]}";
        var manifestPath = Path.Combine(BackupsRootDirectory, $"backup_{id}.json");
        var regPath = Path.Combine(BackupsRootDirectory, $"REVERT_{id}.reg");

        var entries = targets.Select(t =>
        {
            var prev = _registry.ReadValueStrict(t.Hive, t.FullSubKey, t.ValueName);
            return new BackupEntry
            {
                RegistryHive = t.Hive,
                FullSubKeyPath = t.FullSubKey,
                ValueName = t.ValueName,
                ExistedBefore = prev is not null,
                PreviousKind = prev?.Kind,
                PreviousValue = prev?.FormattedValue,
                AppliedKind = t.TargetKind,
                AppliedValue = t.TargetValue
            };
        }).ToList();

        var manifest = new BackupManifest
        {
            BackupId = id,
            CreatedAt = DateTimeOffset.UtcNow,
            Description = description,
            ManifestFilePath = manifestPath,
            EmergencyRegFilePath = regPath,
            Entries = entries
        };

        _store.SaveJsonAtomic(manifestPath, manifest);
        WriteEmergencyRegFile(regPath, manifest);

        return manifest;
    }

    public void UpdateManifest(BackupManifest manifest)
    {
        if (!string.IsNullOrWhiteSpace(manifest.ManifestFilePath))
            _store.SaveJsonAtomic(manifest.ManifestFilePath, manifest);
    }

    public (int RestoredCount, List<string> Logs) RestoreBackup(BackupManifest manifest, int? maxEntries = null)
    {
        var logs = new List<string>();
        int restored = 0;
        IEnumerable<BackupEntry> entries = maxEntries is int limit ? manifest.Entries.Take(limit) : manifest.Entries;

        foreach (var entry in entries)
        {
            var hiveLabel = RegistryCodec.ToShortHiveName(entry.RegistryHive);
            try
            {
                if (!entry.ExistedBefore)
                {
                    if (!_registry.DeleteValue(entry.RegistryHive, entry.FullSubKeyPath, entry.ValueName))
                        continue;

                    restored++;
                    logs.Add($"[REVERT-DEL] {hiveLabel}\\{entry.FullSubKeyPath}\\{entry.ValueName}");
                    continue;
                }

                if (entry.PreviousKind is not null && entry.PreviousValue is not null)
                {
                    _registry.WriteValue(entry.RegistryHive, entry.FullSubKeyPath, entry.ValueName, entry.PreviousKind.Value, entry.PreviousValue);
                    restored++;
                    logs.Add($"[REVERT-SET] {hiveLabel}\\{entry.FullSubKeyPath}\\{entry.ValueName} = {entry.PreviousValue}");
                }
            }
            catch (Exception ex)
            {
                logs.Add($"[REVERT-ERROR] {hiveLabel}\\{entry.FullSubKeyPath}\\{entry.ValueName}: {ex.Message}");
            }
        }

        return (restored, logs);
    }

    public List<BackupManifest> ListBackups() =>
        _store.ListJson<BackupManifest>("backup_*.json")
            .Select(x => x.Item)
            .OrderByDescending(b => b.CreatedAt)
            .ToList();

    private void WriteEmergencyRegFile(string path, BackupManifest manifest)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Windows Registry Editor Version 5.00");
        sb.AppendLine($"; DriverTuner Emergency Rollback Script - Backup {manifest.BackupId}");
        sb.AppendLine($"; Created: {manifest.CreatedAt:O}");
        sb.AppendLine();

        foreach (var group in manifest.Entries.GroupBy(
                     e => $"{RegistryCodec.ToRegFileHiveName(e.RegistryHive)}\\{e.FullSubKeyPath}",
                     StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine($"[{group.Key}]");
            foreach (var entry in group)
            {
                var escapedName = entry.ValueName.Replace("\\", "\\\\").Replace("\"", "\\\"");
                if (!entry.ExistedBefore)
                    sb.AppendLine($"\"{escapedName}\"=-");
                else
                    sb.AppendLine($"\"{escapedName}\"={RegistryCodec.FormatRegFileValue(entry.PreviousKind ?? RegistryValueKindEx.String, entry.PreviousValue ?? string.Empty)}");
            }
            sb.AppendLine();
        }

        _store.WriteTextAtomic(path, sb.ToString(), Encoding.Unicode);
    }
}
