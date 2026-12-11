using DriverTuner.Core.Models;

namespace DriverTuner.Core.Infrastructure;

public sealed record ResolvedRegistryTarget(RegistryHiveKind Hive, string FullSubKeyPath);

public static class GpuVendorExtensions
{
    public static string ToDisplayName(this GpuVendor vendor) => vendor switch
    {
        GpuVendor.Amd => "AMD",
        GpuVendor.Nvidia => "NVIDIA",
        GpuVendor.Intel => "Intel",
        _ => "Windows"
    };

    public static string ToGraphicsLabel(this GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => "NVIDIA Graphics",
        GpuVendor.Amd => "AMD Graphics",
        GpuVendor.Intel => "Intel Graphics",
        _ => "Graphics Adapter"
    };
}

/// <summary>
/// Canonical owner of vendor-specific INF scope/subkey normalization, live target path resolution,
/// and reverse backup-to-GPU matching.
/// </summary>
public static class RegistryTargetResolver
{
    public static string BuildServicePath(string serviceName) =>
        $@"SYSTEM\CurrentControlSet\Services\{serviceName}";

    public static string GetDefaultServiceName(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => "nvlddmkm",
        GpuVendor.Amd => "amduw23g",
        _ => string.Empty
    };

    public static string[] GetDriverStorePrefixes(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Amd => ["u0", "amduw", "amdacp", "c0"],
        GpuVendor.Nvidia => ["nv"],
        GpuVendor.Intel => ["iigd", "igdlh"],
        _ => ["u0", "amduw", "nv"]
    };

    public static List<GpuDeviceInfo> FindAffectedGpus(
        IEnumerable<BackupEntry> entries,
        IReadOnlyList<GpuDeviceInfo> liveGpus)
    {
        var entryList = entries as IReadOnlyList<BackupEntry> ?? entries.ToList();
        return liveGpus
            .Where(gpu => entryList.Any(e =>
                e.FullSubKeyPath.StartsWith(gpu.ClassRegistryPath, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(gpu.ActiveServiceName) &&
                 e.FullSubKeyPath.StartsWith(BuildServicePath(gpu.ActiveServiceName), StringComparison.OrdinalIgnoreCase))))
            .ToList();
    }
    public static string NormalizeLogicalScope(string scope, GpuVendor vendor)
    {
        if (vendor == GpuVendor.Amd && scope.StartsWith("SVC:amduw23g", StringComparison.OrdinalIgnoreCase))
            return "SVC:amduw23g";
        return scope;
    }

    public static string NormalizeLogicalSubKey(string scope, string subKey, GpuVendor vendor)
    {
        if (vendor == GpuVendor.Nvidia && IsNvidiaParametersMigratedService(scope))
        {
            if (subKey.StartsWith(@"Parameters\", StringComparison.OrdinalIgnoreCase))
                return subKey[11..];
            if (subKey.Equals("Parameters", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
        }
        return subKey;
    }

    public static ResolvedRegistryTarget? ResolveLiveTarget(
        TuningDeltaItem item,
        IReadOnlyList<GpuDeviceInfo> liveGpus)
    {
        var explicitHive = RegistryCodec.ParseHive(item.Root);
        if (explicitHive is not null)
            return new ResolvedRegistryTarget(explicitHive.Value, item.SubKey);

        if (!item.Root.Equals(RegistryScopes.RootHkr, StringComparison.OrdinalIgnoreCase))
            return null;

        var gpu = GpuSelector.Pick(liveGpus, item.Vendor, item.TargetHardwareId);
        if (gpu is null)
            return null;

        if (RegistryScopes.IsDevice(item.Scope))
        {
            var full = string.IsNullOrEmpty(item.SubKey)
                ? gpu.ClassRegistryPath
                : $@"{gpu.ClassRegistryPath}\{item.SubKey}";
            return new ResolvedRegistryTarget(RegistryHiveKind.Hklm, full);
        }

        if (RegistryScopes.IsService(item.Scope))
        {
            var svcLogical = item.Scope[4..];
            var actualSvc = item.Vendor == GpuVendor.Amd && svcLogical.StartsWith("amduw23g", StringComparison.OrdinalIgnoreCase)
                ? (string.IsNullOrWhiteSpace(gpu.ActiveServiceName) ? "amduw23g" : gpu.ActiveServiceName)
                : svcLogical;

            var baseSvcPath = BuildServicePath(actualSvc);
            var rel = item.SubKey;

            if (item.Vendor == GpuVendor.Nvidia &&
                IsNvidiaParametersMigratedService(item.Scope) &&
                gpu.UsesParametersSubkey &&
                !rel.StartsWith(@"Parameters\", StringComparison.OrdinalIgnoreCase) &&
                !rel.Equals("Parameters", StringComparison.OrdinalIgnoreCase))
            {
                rel = string.IsNullOrEmpty(rel) ? "Parameters" : $@"Parameters\{rel}";
            }

            var full = string.IsNullOrEmpty(rel) ? baseSvcPath : $@"{baseSvcPath}\{rel}";
            return new ResolvedRegistryTarget(RegistryHiveKind.Hklm, full);
        }

        return null;
    }

    private static bool IsNvidiaParametersMigratedService(string scope) =>
        scope.Equals("SVC:nvlddmkm", StringComparison.OrdinalIgnoreCase) ||
        scope.StartsWith("SVC:NVDisplay.Container", StringComparison.OrdinalIgnoreCase);
}
