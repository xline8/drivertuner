using DriverTuner.Core.Applier;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;
using DriverTuner.Core.NvidiaDrs;

namespace DriverTuner.Core.Tests;

/// <summary>
/// Real in-memory adapter behind IRegistryStore for deterministic end-to-end Core tests
/// without ever reading or mutating the host Windows Registry.
/// </summary>
public sealed class InMemoryRegistryStore : IRegistryStore
{
    private readonly Dictionary<string, Dictionary<string, RegistryStoredValue>> _tree =
        new(StringComparer.OrdinalIgnoreCase);

    public string? FailOnWriteValueName { get; set; }
    public string? FailOnStrictReadValueName { get; set; }

    public void SeedKey(RegistryHiveKind hive, string subKeyPath)
    {
        var full = NormalizeKey(hive, subKeyPath);
        EnsureParentKeys(full);
    }

    public void SeedValue(RegistryHiveKind hive, string subKeyPath, string valueName, RegistryValueKindEx kind, string value)
    {
        var full = NormalizeKey(hive, subKeyPath);
        EnsureParentKeys(full);
        _tree[full][valueName] = new RegistryStoredValue(kind, value);
    }

    public bool KeyExists(RegistryHiveKind hive, string subKeyPath) =>
        _tree.ContainsKey(NormalizeKey(hive, subKeyPath));

    public IReadOnlyList<string> GetSubKeyNames(RegistryHiveKind hive, string subKeyPath)
    {
        var prefix = NormalizeKey(hive, subKeyPath) + "\\";
        var children = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in _tree.Keys)
        {
            if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var rem = key[prefix.Length..];
            var slash = rem.IndexOf('\\');
            children.Add(slash >= 0 ? rem[..slash] : rem);
        }
        return children.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public RegistryStoredValue? ReadValue(RegistryHiveKind hive, string subKeyPath, string valueName) =>
        _tree.TryGetValue(NormalizeKey(hive, subKeyPath), out var vals) &&
        vals.TryGetValue(valueName, out var found)
            ? found
            : null;

    public RegistryStoredValue? ReadValueStrict(RegistryHiveKind hive, string subKeyPath, string valueName)
    {
        if (!string.IsNullOrEmpty(FailOnStrictReadValueName) &&
            valueName.Equals(FailOnStrictReadValueName, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"Simulated read denial on '{valueName}'.");
        }

        return ReadValue(hive, subKeyPath, valueName);
    }

    public IReadOnlyDictionary<string, RegistryStoredValue> ReadAllValues(RegistryHiveKind hive, string subKeyPath) =>
        _tree.TryGetValue(NormalizeKey(hive, subKeyPath), out var vals)
            ? new Dictionary<string, RegistryStoredValue>(vals, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, RegistryStoredValue>(StringComparer.OrdinalIgnoreCase);

    public void WriteValue(RegistryHiveKind hive, string subKeyPath, string valueName, RegistryValueKindEx kind, string value)
    {
        if (!string.IsNullOrEmpty(FailOnWriteValueName) &&
            valueName.Equals(FailOnWriteValueName, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"Simulated write failure on '{valueName}'.");
        }

        _ = RegistryCodec.ToWin32Value(valueName, kind, value);
        SeedValue(hive, subKeyPath, valueName, kind, value);
    }

    public bool DeleteValue(RegistryHiveKind hive, string subKeyPath, string valueName) =>
        _tree.TryGetValue(NormalizeKey(hive, subKeyPath), out var vals) && vals.Remove(valueName);

    private void EnsureParentKeys(string fullKey)
    {
        var parts = fullKey.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = string.Empty;
        foreach (var part in parts)
        {
            current = string.IsNullOrEmpty(current) ? part : $@"{current}\{part}";
            if (!_tree.ContainsKey(current))
                _tree[current] = new Dictionary<string, RegistryStoredValue>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string NormalizeKey(RegistryHiveKind hive, string subKeyPath)
    {
        var trimmed = subKeyPath.Trim('\\');
        return string.IsNullOrEmpty(trimmed) ? hive.ToString() : $@"{hive}\{trimmed}";
    }
}

/// <summary>
/// Deterministic test adapter behind ISystemEffects (instant or controllable clock,
/// recorded restore points and GPU restarts).
/// </summary>
public sealed class FakeSystemEffects : ISystemEffects
{
    public List<string> RestorePoints { get; } = [];
    public List<string> RestartedDevices { get; } = [];
    public bool RestorePointSucceeds { get; set; } = true;
    public bool RestartSucceeds { get; set; } = true;
    public Func<CancellationToken, Task>? DelayHook { get; set; }

    public (bool Created, string Message) CreateRestorePoint(string description)
    {
        RestorePoints.Add(description);
        return (RestorePointSucceeds, RestorePointSucceeds ? $"Fake restore point: {description}" : "Restore disabled");
    }

    public Task<(bool Success, string Message)> RestartDisplayDeviceAsync(string deviceInstanceId, CancellationToken ct = default)
    {
        RestartedDevices.Add(deviceInstanceId);
        return Task.FromResult((RestartSucceeds, RestartSucceeds ? $"Restarted {deviceInstanceId}" : "Vetoed"));
    }

    public Task DelayAsync(TimeSpan delay, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return DelayHook is not null ? DelayHook(ct) : Task.CompletedTask;
    }
}

/// <summary>
/// Scripted test adapter behind IProcessRunner for testing pnputil, Authenticode, and 7-Zip/tar fallback.
/// </summary>
public sealed class ScriptedProcessRunner : IProcessRunner
{
    private readonly Func<string, IReadOnlyList<string>, ProcessResult> _handler;
    public List<(string FileName, string[] Args)> Invocations { get; } = [];

    public ScriptedProcessRunner(Func<string, IReadOnlyList<string>, ProcessResult> handler)
    {
        _handler = handler;
    }

    public Task<ProcessResult> RunAsync(string fileName, IEnumerable<string> arguments, CancellationToken ct = default)
    {
        var arr = arguments.ToArray();
        Invocations.Add((fileName, arr));
        return Task.FromResult(_handler(fileName, arr));
    }
}

/// <summary>
/// In-memory test adapter behind INvApiDrsService so tests never load native nvapi64.dll.
/// </summary>
public sealed class FakeNvApiDrsService : INvApiDrsService
{
    public bool Available { get; set; } = true;
    public bool ApplySucceeds { get; set; } = true;
    public List<DrsSettingEntry> Settings { get; set; } = [];
    public List<IReadOnlyList<DrsSettingEntry>> AppliedBatches { get; } = [];

    public (bool Available, List<DrsSettingEntry> Settings, string StatusMessage) ReadCuratedBaseProfileSettings() =>
        (Available, Settings.ToList(), Available ? $"Fake NVAPI read {Settings.Count} settings." : "Unavailable");

    public (bool Success, int AppliedCount, string StatusMessage) SetPowerManagementPreferMaxPerformance(bool preferMax) =>
        ApplyBaseProfileDwordSettings([
            new DrsSettingEntry
            {
                SettingId = 0x1057EB71,
                SettingName = "Power management mode",
                ProfileName = "Base Profile",
                ValueType = "DWORD",
                Value = preferMax ? "0x00000001" : "0x00000005"
            }
        ]);

    public (bool Success, int AppliedCount, string StatusMessage) ApplyBaseProfileDwordSettings(IReadOnlyList<DrsSettingEntry> entries)
    {
        AppliedBatches.Add(entries.ToList());
        return ApplySucceeds
            ? (true, entries.Count, $"Fake applied {entries.Count} DRS setting(s).")
            : (false, 0, "Simulated NVAPI save failure.");
    }
}
