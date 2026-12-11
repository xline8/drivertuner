using DriverTuner.Core.Models;

namespace DriverTuner.Core.Infrastructure;

/// <summary>
/// Canonical GPU selection policy: prefer the adapter matching a known hardware ID, otherwise
/// fall back to the first detected adapter of the vendor.
/// </summary>
public static class GpuSelector
{
    public static GpuDeviceInfo? Pick(
        IReadOnlyList<GpuDeviceInfo> gpus,
        GpuVendor vendor,
        string? hardwareId = null)
    {
        var sameVendor = gpus.Where(g => g.Vendor == vendor).ToList();
        if (sameVendor.Count <= 1 || string.IsNullOrWhiteSpace(hardwareId))
            return sameVendor.FirstOrDefault();

        var target = PciHardwareId.Parse(hardwareId);
        var best = sameVendor
            .Select(g => (Gpu: g, Score: target.ScoreCandidateMatch(PciHardwareId.Parse(g.MatchingDeviceId))))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Gpu)
            .FirstOrDefault();

        return best ?? sameVendor[0];
    }
}
