using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;
using DriverTuner.Core.Safety;

namespace DriverTuner.Core.DiffEngine;

public sealed record ComparableRegistryEntry(
    GpuVendor Vendor,
    string Scope,
    string Root,
    string SubKey,
    string ValueName,
    RegistryValueKindEx ValueKind,
    string Value,
    bool IsFromExtensionInf,
    string SourceLabel,
    string? TargetHardwareId = null);

public sealed class TuningDeltaComparer
{
    private readonly SafetyClassifier _classifier;

    public TuningDeltaComparer(SafetyClassifier? classifier = null)
    {
        _classifier = classifier ?? new SafetyClassifier();
    }

    public List<TuningDeltaItem> ComputeDeltas(
        IEnumerable<ComparableRegistryEntry> oemBaseline,
        IEnumerable<ComparableRegistryEntry> targetCurrent)
    {
        var oemList = oemBaseline.ToList();
        var targetList = targetCurrent.ToList();
        bool disambiguateByDevice =
            oemList.Any(e => !string.IsNullOrWhiteSpace(e.TargetHardwareId)) &&
            (targetList.Count == 0 || targetList.Any(e => !string.IsNullOrWhiteSpace(e.TargetHardwareId)));
        bool includeDeviceInId = disambiguateByDevice &&
            oemList.Select(x => PciHardwareId.Parse(x.TargetHardwareId ?? string.Empty).DeviceToken)
                .Where(t => t.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count() > 1;

        var oemMap = BuildNormalizedLookup(oemList, disambiguateByDevice);
        var targetMap = BuildNormalizedLookup(targetList, disambiguateByDevice);
        var items = new List<TuningDeltaItem>();

        foreach (var (normKey, oem) in oemMap.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            bool inTarget = targetMap.TryGetValue(normKey, out var target);
            if (inTarget && RegistryCodec.ValuesEqual(oem.ValueKind, oem.Value, target!.Value))
                continue;

            var cls = _classifier.Classify(oem.Scope, oem.Root, oem.SubKey, oem.ValueName, oem.Value);
            var devToken = includeDeviceInId && !string.IsNullOrWhiteSpace(oem.TargetHardwareId)
                ? PciHardwareId.Parse(oem.TargetHardwareId).DeviceToken
                : string.Empty;
            var id = string.IsNullOrEmpty(devToken)
                ? $"{oem.Vendor}:{oem.Scope}:{oem.Root}:{oem.SubKey}:{oem.ValueName}"
                : $"{oem.Vendor}:{devToken}:{oem.Scope}:{oem.Root}:{oem.SubKey}:{oem.ValueName}";

            items.Add(new TuningDeltaItem
            {
                Id = id,
                Vendor = oem.Vendor,
                Kind = inTarget ? DeltaKind.Changed : DeltaKind.OemOnly,
                Tier = cls.Tier,
                Category = cls.Category,
                Scope = oem.Scope,
                Root = oem.Root,
                SubKey = oem.SubKey,
                ValueName = oem.ValueName,
                ValueKind = oem.ValueKind,
                OemValue = oem.Value,
                RetailValue = inTarget ? target!.Value : null,
                TargetHardwareId = oem.TargetHardwareId,
                IsFromExtensionInf = oem.IsFromExtensionInf,
                RequiresReboot = cls.RequiresReboot,
                SourceInf = oem.SourceLabel,
                Title = cls.Title,
                Description = cls.Description,
                BlockReason = cls.BlockReason,
                IsSelected = cls.Tier == SafetyTier.Recommended
            });
        }

        return items
            .OrderBy(i => i.Tier)
            .ThenByDescending(i => i.IsFromExtensionInf)
            .ThenBy(i => i.Category)
            .ThenBy(i => i.ValueName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static Dictionary<string, ComparableRegistryEntry> BuildNormalizedLookup(
        IEnumerable<ComparableRegistryEntry> entries,
        bool disambiguateByDevice)
    {
        var map = new Dictionary<string, ComparableRegistryEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            var scope = RegistryTargetResolver.NormalizeLogicalScope(e.Scope, e.Vendor);
            var subkey = RegistryTargetResolver.NormalizeLogicalSubKey(scope, e.SubKey, e.Vendor);
            var devToken = disambiguateByDevice && !string.IsNullOrWhiteSpace(e.TargetHardwareId)
                ? PciHardwareId.Parse(e.TargetHardwareId).DeviceToken
                : string.Empty;
            var key = string.IsNullOrEmpty(devToken)
                ? $"{e.Vendor}|{scope}|{e.Root}|{subkey}|{e.ValueName}"
                : $"{e.Vendor}|{devToken}|{scope}|{e.Root}|{subkey}|{e.ValueName}";
            map[key] = e with { Scope = scope, SubKey = subkey };
        }
        return map;
    }
}
