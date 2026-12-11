using DriverTuner.Core.Models;
using Microsoft.Win32;

namespace DriverTuner.Core.Infrastructure;

public sealed record RegistryStoredValue(
    RegistryValueKindEx Kind,
    string FormattedValue);

/// <summary>
/// Single seam isolating all OS Registry I/O from Core domain logic.
/// Backed by Win32RegistryStore in production and InMemoryRegistryStore in tests.
/// </summary>
public interface IRegistryStore
{
    bool KeyExists(RegistryHiveKind hive, string subKeyPath);
    IReadOnlyList<string> GetSubKeyNames(RegistryHiveKind hive, string subKeyPath);
    RegistryStoredValue? ReadValue(RegistryHiveKind hive, string subKeyPath, string valueName);

    /// <summary>
    /// Like <see cref="ReadValue"/> but returns null only when the key or value truly does not exist;
    /// access and IO failures propagate so callers such as backup capture can fail closed.
    /// </summary>
    RegistryStoredValue? ReadValueStrict(RegistryHiveKind hive, string subKeyPath, string valueName);
    IReadOnlyDictionary<string, RegistryStoredValue> ReadAllValues(RegistryHiveKind hive, string subKeyPath);
    void WriteValue(RegistryHiveKind hive, string subKeyPath, string valueName, RegistryValueKindEx kind, string value);
    bool DeleteValue(RegistryHiveKind hive, string subKeyPath, string valueName);
}

public sealed class Win32RegistryStore : IRegistryStore
{
    public static Win32RegistryStore Instance { get; } = new();

    public bool KeyExists(RegistryHiveKind hive, string subKeyPath)
    {
        try
        {
            using var key = OpenHive(hive)?.OpenSubKey(subKeyPath);
            return key is not null;
        }
        catch { return false; }
    }

    public IReadOnlyList<string> GetSubKeyNames(RegistryHiveKind hive, string subKeyPath)
    {
        try
        {
            using var key = OpenHive(hive)?.OpenSubKey(subKeyPath);
            return key?.GetSubKeyNames() ?? [];
        }
        catch { return []; }
    }

    public RegistryStoredValue? ReadValue(RegistryHiveKind hive, string subKeyPath, string valueName)
    {
        try { return ReadValueStrict(hive, subKeyPath, valueName); }
        catch { return null; }
    }

    public RegistryStoredValue? ReadValueStrict(RegistryHiveKind hive, string subKeyPath, string valueName)
    {
        using var key = OpenHive(hive)?.OpenSubKey(subKeyPath);
        if (key is null) return null;

        var raw = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (raw is null) return null;

        var winKind = key.GetValueKind(valueName);
        return new RegistryStoredValue(
            RegistryCodec.MapFromWin32Kind(winKind),
            RegistryCodec.FormatWin32Value(raw, winKind));
    }

    public IReadOnlyDictionary<string, RegistryStoredValue> ReadAllValues(RegistryHiveKind hive, string subKeyPath)
    {
        var results = new Dictionary<string, RegistryStoredValue>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = OpenHive(hive)?.OpenSubKey(subKeyPath);
            if (key is null) return results;

            foreach (var name in key.GetValueNames())
            {
                if (string.IsNullOrEmpty(name)) continue;
                try
                {
                    var raw = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (raw is null) continue;
                    var winKind = key.GetValueKind(name);
                    results[name] = new RegistryStoredValue(
                        RegistryCodec.MapFromWin32Kind(winKind),
                        RegistryCodec.FormatWin32Value(raw, winKind));
                }
                catch { }
            }
        }
        catch { }
        return results;
    }

    public void WriteValue(RegistryHiveKind hive, string subKeyPath, string valueName, RegistryValueKindEx kind, string value)
    {
        var baseKey = OpenHive(hive)
            ?? throw new InvalidOperationException($"Unsupported registry hive: {hive}");

        using var key = baseKey.CreateSubKey(subKeyPath, writable: true)
            ?? throw new UnauthorizedAccessException($"Cannot open writable registry key {hive}\\{subKeyPath}. Run as Administrator.");

        var (typedValue, winKind) = RegistryCodec.ToWin32Value(valueName, kind, value);
        key.SetValue(valueName, typedValue, winKind);
    }

    public bool DeleteValue(RegistryHiveKind hive, string subKeyPath, string valueName)
    {
        var baseKey = OpenHive(hive);
        if (baseKey is null) return false;

        using var key = baseKey.OpenSubKey(subKeyPath, writable: true);
        if (key is null || key.GetValue(valueName) is null) return false;

        key.DeleteValue(valueName, throwOnMissingValue: false);
        return true;
    }

    private static RegistryKey? OpenHive(RegistryHiveKind hive) => hive switch
    {
        RegistryHiveKind.Hklm => Registry.LocalMachine,
        RegistryHiveKind.Hkcu => Registry.CurrentUser,
        _ => null
    };
}
