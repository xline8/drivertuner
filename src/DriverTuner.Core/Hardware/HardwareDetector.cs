using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;

namespace DriverTuner.Core.Hardware;

public sealed class HardwareDetector
{
    public const string DisplayClassPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
    public const string PciEnumPath = @"SYSTEM\CurrentControlSet\Enum\PCI";

    private readonly IRegistryStore _registry;

    public HardwareDetector(IRegistryStore? registry = null)
    {
        _registry = registry ?? Win32RegistryStore.Instance;
    }

    public int GetWindowsBuildNumber()
    {
        var buildStr = _registry.ReadValue(RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber")?.FormattedValue
                       ?? _registry.ReadValue(RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild")?.FormattedValue;
        return int.TryParse(buildStr, out var build) ? build : Environment.OSVersion.Version.Build;
    }

    public List<GpuDeviceInfo> DetectGpus()
    {
        var gpus = new List<GpuDeviceInfo>();
        var pciInstances = BuildPciInstanceMap();

        foreach (var subName in _registry.GetSubKeyNames(RegistryHiveKind.Hklm, DisplayClassPath)
                     .OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            if (subName.Length != 4 || !subName.All(char.IsDigit))
                continue;

            var devPath = $@"{DisplayClassPath}\{subName}";
            var desc = ReadString(devPath, "DriverDesc");
            var matchId = ReadString(devPath, "MatchingDeviceId");
            if (string.IsNullOrWhiteSpace(desc) || string.IsNullOrWhiteSpace(matchId))
                continue;

            var pci = PciHardwareId.Parse(matchId);
            var (instanceId, activeService) = ResolveInstanceAndService(pciInstances, subName, pci.Vendor);
            var usesParameters = pci.Vendor == GpuVendor.Nvidia && DetectNvidiaUsesParametersSubkey(activeService);

            gpus.Add(new GpuDeviceInfo
            {
                ClassKeyIndex = subName,
                ClassRegistryPath = devPath,
                Description = desc,
                Vendor = pci.Vendor,
                DriverVersion = ReadString(devPath, "DriverVersion") ?? string.Empty,
                DriverDate = ReadString(devPath, "DriverDate") ?? string.Empty,
                InfPath = ReadString(devPath, "InfPath") ?? string.Empty,
                InfSection = ReadString(devPath, "InfSection") ?? string.Empty,
                MatchingDeviceId = matchId,
                DeviceInstanceId = instanceId,
                VendorId = pci.VendorId,
                DeviceId = pci.DeviceId,
                SubsystemId = pci.SubsystemId,
                Revision = pci.Revision,
                ActiveServiceName = activeService,
                UsesParametersSubkey = usesParameters
            });
        }

        return gpus;
    }

    public List<AudioDeviceInfo> DetectAmdAcpAudioDevices()
    {
        var results = new List<AudioDeviceInfo>();

        foreach (var devIdName in _registry.GetSubKeyNames(RegistryHiveKind.Hklm, PciEnumPath))
        {
            if (!devIdName.Contains("VEN_1022", StringComparison.OrdinalIgnoreCase) ||
                !devIdName.Contains("DEV_15E2", StringComparison.OrdinalIgnoreCase))
                continue;

            var devPath = $@"{PciEnumPath}\{devIdName}";
            foreach (var instName in _registry.GetSubKeyNames(RegistryHiveKind.Hklm, devPath))
            {
                var instPath = $@"{devPath}\{instName}";
                var desc = ReadString(instPath, "DeviceDesc") ?? "AMD Audio CoProcessor";
                var rawHwids = ReadString(instPath, "HardwareID");
                var firstHwid = string.IsNullOrWhiteSpace(rawHwids)
                    ? $"PCI\\{devIdName}"
                    : RegistryCodec.SplitMultiString(rawHwids).FirstOrDefault() ?? $"PCI\\{devIdName}";

                var driverRef = ReadString(instPath, "Driver");
                var subsys = PciHardwareId.Parse(devIdName).SubsystemId;
                var (ver, inf) = ReadClassDriverMeta(driverRef);

                results.Add(new AudioDeviceInfo
                {
                    Description = desc.Contains(';') ? desc[(desc.LastIndexOf(';') + 1)..] : desc,
                    HardwareId = firstHwid,
                    DeviceInstanceId = $@"PCI\{devIdName}\{instName}",
                    SubsystemId = subsys,
                    DriverVersion = ver,
                    InfPath = inf
                });
            }
        }

        return results;
    }

    private string? ReadString(string subKeyPath, string valueName) =>
        _registry.ReadValue(RegistryHiveKind.Hklm, subKeyPath, valueName)?.FormattedValue;

    private bool DetectNvidiaUsesParametersSubkey(string serviceName)
    {
        var svc = string.IsNullOrWhiteSpace(serviceName) ? RegistryTargetResolver.GetDefaultServiceName(GpuVendor.Nvidia) : serviceName;
        var basePath = RegistryTargetResolver.BuildServicePath(svc);
        return _registry.KeyExists(RegistryHiveKind.Hklm, $@"{basePath}\Parameters\FTS") ||
               _registry.KeyExists(RegistryHiveKind.Hklm, $@"{basePath}\Parameters\Global");
    }

    private (string Ver, string Inf) ReadClassDriverMeta(string? driverRef)
    {
        if (string.IsNullOrWhiteSpace(driverRef)) return (string.Empty, string.Empty);
        var path = $@"SYSTEM\CurrentControlSet\Control\Class\{driverRef}";
        return (ReadString(path, "DriverVersion") ?? string.Empty, ReadString(path, "InfPath") ?? string.Empty);
    }

    private Dictionary<string, (string InstanceId, string Service)> BuildPciInstanceMap()
    {
        var map = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);

        foreach (var devIdName in _registry.GetSubKeyNames(RegistryHiveKind.Hklm, PciEnumPath))
        {
            if (PciHardwareId.Parse(devIdName).Vendor == GpuVendor.Unknown)
                continue;

            var devPath = $@"{PciEnumPath}\{devIdName}";
            foreach (var instName in _registry.GetSubKeyNames(RegistryHiveKind.Hklm, devPath))
            {
                var instPath = $@"{devPath}\{instName}";
                var driverRef = ReadString(instPath, "Driver");
                if (string.IsNullOrWhiteSpace(driverRef) ||
                    !driverRef.StartsWith("{4d36e968-e325-11ce-bfc1-08002be10318}\\", StringComparison.OrdinalIgnoreCase))
                    continue;

                var idx = driverRef.Split('\\')[^1];
                var svc = ReadString(instPath, "Service") ?? string.Empty;
                map[idx] = ($@"PCI\{devIdName}\{instName}", svc);
            }
        }

        return map;
    }

    private static (string InstanceId, string Service) ResolveInstanceAndService(
        Dictionary<string, (string InstanceId, string Service)> pciMap,
        string classIndex,
        GpuVendor vendor)
    {
        if (pciMap.TryGetValue(classIndex, out var hit))
            return hit;

        return (string.Empty, RegistryTargetResolver.GetDefaultServiceName(vendor));
    }
}
