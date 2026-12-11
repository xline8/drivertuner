using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;

namespace DriverTuner.Core.InfParser;

public sealed record IndexedInfPackage(
    (InfDocument Doc, InfHwidMatch Match)? BaseDisplay,
    List<(InfDocument Doc, InfHwidMatch Match)> DisplayExtensions,
    List<ExtensionInfInfo> AllExtensions,
    List<string> ParseWarnings);

/// <summary>
/// Indexes driver package directories for matching base Display INFs and OEM Extension INFs.
/// </summary>
public static class InfPackageCatalog
{
    public static ExtensionInfInfo BuildExtensionInfo(
        InfDocument doc,
        IReadOnlyList<InfHwidMatch> matches,
        GpuVendor? vendorOverride = null,
        ExtensionCategory? categoryOverride = null)
    {
        var lowerPath = doc.FilePath.ToLowerInvariant();
        var category = categoryOverride ?? (lowerPath.Contains("audio") || lowerPath.Contains("acp")
            ? ExtensionCategory.Audio
            : ExtensionCategory.Display);

        var vendor = vendorOverride ?? matches
            .Select(m => PciHardwareId.Parse(m.HardwareId).Vendor)
            .FirstOrDefault(v => v != GpuVendor.Unknown);

        return new ExtensionInfInfo
        {
            InfPath = doc.FilePath,
            FileName = Path.GetFileName(doc.FilePath),
            Category = category,
            Vendor = vendor,
            ExtensionId = doc.ExtensionId,
            DriverVersion = doc.DriverVersion,
            CatalogFile = doc.CatalogFile,
            MatchedHardwareIds = matches.Select(m => m.HardwareId).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            InstallSection = matches[0].InstallSectionName
        };
    }

    public static IndexedInfPackage IndexForHardwareId(
        string directory,
        PciHardwareId target,
        GpuVendor vendor,
        int windowsBuild,
        bool collectSidecarExtensions)
    {
        (InfDocument Doc, InfHwidMatch Match)? bestBase = null;
        var displayExtensions = new List<(InfDocument Doc, InfHwidMatch Match)>();
        var allExtInfos = new List<ExtensionInfInfo>();
        var warnings = new List<string>();

        var devToken = target.DeviceToken;
        var subsysToken = target.SubsystemToken;

        foreach (var infPath in Directory.EnumerateFiles(directory, "*.inf", SearchOption.AllDirectories))
        {
            try
            {
                var text = InfDocument.ReadInfText(infPath);
                bool hasDev = string.IsNullOrEmpty(devToken) || text.Contains(devToken, StringComparison.OrdinalIgnoreCase);
                bool hasSidecarSubsys = collectSidecarExtensions && !string.IsNullOrEmpty(subsysToken) &&
                                        text.Contains(subsysToken, StringComparison.OrdinalIgnoreCase);

                if (!hasDev && !hasSidecarSubsys)
                    continue;

                var doc = InfDocument.ParseText(text, infPath);
                var match = hasDev ? doc.FindBestMatchForHardwareId(target.Raw, windowsBuild) : null;

                if (match is null)
                {
                    if (!hasSidecarSubsys || !doc.IsExtensionInf)
                        continue;

                    var subMatches = doc.FindMatchesBySubsystem(target.SubsystemId, windowsBuild);
                    if (subMatches.Count > 0)
                        allExtInfos.Add(BuildExtensionInfo(doc, subMatches));
                    continue;
                }

                if (doc.IsExtensionInf)
                {
                    displayExtensions.Add((doc, match));
                    allExtInfos.Add(BuildExtensionInfo(doc, [match], vendorOverride: vendor, categoryOverride: ExtensionCategory.Display));
                    continue;
                }

                if (!doc.ClassName.Equals("Display", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (bestBase is null ||
                    match.SpecificityScore > bestBase.Value.Match.SpecificityScore ||
                    (match.SpecificityScore == bestBase.Value.Match.SpecificityScore &&
                     match.TargetBuildNumber > bestBase.Value.Match.TargetBuildNumber))
                {
                    bestBase = (doc, match);
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"Skipped unreadable INF '{Path.GetFileName(infPath)}': {ex.Message}");
            }
        }

        return new IndexedInfPackage(bestBase, displayExtensions, DeduplicateExtensions(allExtInfos), warnings);
    }

    public static List<ExtensionInfInfo> DiscoverExtensionsBySubsystem(
        string oemRootDirectory,
        string subsystemId,
        int windowsBuild)
    {
        var results = new List<ExtensionInfInfo>();
        if (!Directory.Exists(oemRootDirectory) || string.IsNullOrWhiteSpace(subsystemId))
            return results;

        var subsysToken = $"SUBSYS_{subsystemId.Trim()}";

        foreach (var infPath in Directory.EnumerateFiles(oemRootDirectory, "*.inf", SearchOption.AllDirectories))
        {
            try
            {
                var text = InfDocument.ReadInfText(infPath);
                if (!text.Contains(subsysToken, StringComparison.OrdinalIgnoreCase))
                    continue;

                var doc = InfDocument.ParseText(text, infPath);
                if (!doc.IsExtensionInf) continue;

                var matches = doc.FindMatchesBySubsystem(subsystemId, windowsBuild);
                if (matches.Count > 0)
                    results.Add(BuildExtensionInfo(doc, matches));
            }
            catch { }
        }

        return DeduplicateExtensions(results);
    }

    private static List<ExtensionInfInfo> DeduplicateExtensions(IEnumerable<ExtensionInfInfo> extensions) =>
        extensions
            .GroupBy(e => $"{e.Category}|{e.ExtensionId}|{e.FileName}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
}
