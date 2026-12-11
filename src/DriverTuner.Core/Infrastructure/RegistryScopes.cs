namespace DriverTuner.Core.Infrastructure;

/// <summary>
/// Canonical logical scope and root tokens shared by INF parsing, snapshots, classification, and target resolution.
/// </summary>
public static class RegistryScopes
{
    public const string Device = "DEV";
    public const string System = "SYS";
    public const string ServicePrefix = "SVC:";
    public const string RootHkr = "HKR";
    public const string RootHklm = "HKLM";

    public static string Service(string serviceName) => $"{ServicePrefix}{serviceName}";

    public static bool IsDevice(string scope) => scope.Equals(Device, StringComparison.OrdinalIgnoreCase);

    public static bool IsService(string scope) => scope.StartsWith(ServicePrefix, StringComparison.OrdinalIgnoreCase);
}
