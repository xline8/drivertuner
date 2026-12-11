using System.Text.RegularExpressions;
using DriverTuner.Core.Models;

namespace DriverTuner.Core.Infrastructure;

/// <summary>
/// Parses Windows PCI Hardware IDs (VEN/DEV/SUBSYS/REV) and resolves GPU vendor.
/// </summary>
public sealed partial record PciHardwareId(
    string Raw,
    string VendorId,
    string DeviceId,
    string SubsystemId,
    string Revision,
    GpuVendor Vendor)
{
    [GeneratedRegex(@"VEN_([0-9A-Fa-f]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex VenRegex();

    [GeneratedRegex(@"DEV_([0-9A-Fa-f]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex DevRegex();

    [GeneratedRegex(@"SUBSYS_([0-9A-Fa-f]{8})", RegexOptions.IgnoreCase)]
    private static partial Regex SubsysRegex();

    [GeneratedRegex(@"REV_([0-9A-Fa-f]{2})", RegexOptions.IgnoreCase)]
    private static partial Regex RevRegex();

    public string DeviceToken => string.IsNullOrEmpty(DeviceId) ? string.Empty : $"DEV_{DeviceId}";
    public string SubsystemToken => string.IsNullOrEmpty(SubsystemId) ? string.Empty : $"SUBSYS_{SubsystemId}";

    /// <summary>
    /// Scores how specifically an INF candidate Hardware ID matches this target device:
    /// 100 = exact, 80 = VEN+DEV+SUBSYS (ignoring REV), 40 = generic VEN+DEV (no SUBSYS), 0 = no match.
    /// </summary>
    public int ScoreCandidateMatch(PciHardwareId candidate)
    {
        if (string.IsNullOrEmpty(Raw) || string.IsNullOrEmpty(candidate.Raw))
            return 0;

        if (Raw.Equals(candidate.Raw, StringComparison.OrdinalIgnoreCase))
            return 100;

        if (!string.IsNullOrEmpty(VendorId) && !string.IsNullOrEmpty(DeviceId) &&
            VendorId.Equals(candidate.VendorId, StringComparison.OrdinalIgnoreCase) &&
            DeviceId.Equals(candidate.DeviceId, StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrEmpty(SubsystemId) &&
                SubsystemId.Equals(candidate.SubsystemId, StringComparison.OrdinalIgnoreCase))
                return 80;

            if (string.IsNullOrEmpty(candidate.SubsystemId) && string.IsNullOrEmpty(candidate.Revision))
                return 40;
        }

        return 0;
    }

    public bool MatchesLiveDevice(PciHardwareId liveDevice) =>
        liveDevice.ScoreCandidateMatch(this) > 0 || ScoreCandidateMatch(liveDevice) > 0;

    public static PciHardwareId Parse(string hardwareId)
    {
        var raw = hardwareId?.Trim() ?? string.Empty;
        var ven = ExtractGroup(VenRegex(), raw).ToUpperInvariant();
        var dev = ExtractGroup(DevRegex(), raw).ToUpperInvariant();
        var subsys = ExtractGroup(SubsysRegex(), raw).ToUpperInvariant();
        var rev = ExtractGroup(RevRegex(), raw).ToUpperInvariant();
        return new PciHardwareId(raw, ven, dev, subsys, rev, ResolveVendor(ven));
    }

    public static GpuVendor ResolveVendor(string vendorId) => vendorId.ToUpperInvariant() switch
    {
        "1002" or "1022" => GpuVendor.Amd,
        "10DE" => GpuVendor.Nvidia,
        "8086" => GpuVendor.Intel,
        _ => GpuVendor.Unknown
    };

    private static string ExtractGroup(Regex regex, string input)
    {
        var m = regex.Match(input);
        return m.Success ? m.Groups[1].Value : string.Empty;
    }
}
