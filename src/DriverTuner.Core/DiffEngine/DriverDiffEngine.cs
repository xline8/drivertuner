using DriverTuner.Core.Hardware;
using DriverTuner.Core.InfParser;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;
using DriverTuner.Core.Safety;

namespace DriverTuner.Core.DiffEngine;

public sealed class DriverDiffEngine
{
    private readonly TuningDeltaComparer _comparer;
    private readonly HardwareDetector _hardware;

    public DriverDiffEngine(
        SafetyClassifier? classifier = null,
        HardwareDetector? hardware = null,
        TuningDeltaComparer? comparer = null)
    {
        _hardware = hardware ?? new HardwareDetector();
        _comparer = comparer ?? new TuningDeltaComparer(classifier);
    }

    public DiffResult ComparePackages(
        GpuVendor vendor,
        string targetHardwareId,
        string oemDirectory,
        string retailDirectory,
        int? windowsBuildNumber = null)
    {
        var build = windowsBuildNumber ?? _hardware.GetWindowsBuildNumber();
        var targetPci = PciHardwareId.Parse(targetHardwareId);
        var warnings = new List<string>();

        IndexedInfPackage oemPkg = null!;
        IndexedInfPackage retPkg = null!;
        Parallel.Invoke(
            () => oemPkg = InfPackageCatalog.IndexForHardwareId(oemDirectory, targetPci, vendor, build, collectSidecarExtensions: true),
            () => retPkg = InfPackageCatalog.IndexForHardwareId(retailDirectory, targetPci, vendor, build, collectSidecarExtensions: false));

        warnings.AddRange(oemPkg.ParseWarnings);
        warnings.AddRange(retPkg.ParseWarnings);

        if (oemPkg.BaseDisplay is null)
            throw new InvalidOperationException($"No matching OEM base Display INF found in '{oemDirectory}' for {targetHardwareId}.");
        if (retPkg.BaseDisplay is null)
            throw new InvalidOperationException($"No matching Retail base Display INF found in '{retailDirectory}' for {targetHardwareId}.");

        var oemBase = oemPkg.BaseDisplay.Value;
        var retBase = retPkg.BaseDisplay.Value;
        var oemEntries = MergeToComparableEntries(vendor, targetHardwareId, oemBase.Doc, oemBase.Match.InstallSectionName, oemPkg.DisplayExtensions);
        var retEntries = MergeToComparableEntries(vendor, targetHardwareId, retBase.Doc, retBase.Match.InstallSectionName, retPkg.DisplayExtensions);

        if (oemPkg.DisplayExtensions.Count > 0 && retPkg.DisplayExtensions.Count == 0)
        {
            warnings.Add(
                $"OEM package includes Extension INF ({string.Join(", ", oemPkg.DisplayExtensions.Select(e => Path.GetFileName(e.Doc.FilePath)))}) " +
                $"which is MISSING in the Retail package. All OEM extension tunings are captured as deltas.");
        }

        var items = _comparer.ComputeDeltas(oemEntries, retEntries);

        return new DiffResult
        {
            Vendor = vendor,
            TargetHardwareId = targetHardwareId,
            OemSourcePath = oemDirectory,
            RetailSourcePath = retailDirectory,
            OemBaseInf = oemBase.Doc.FilePath,
            OemExtensionInf = oemPkg.DisplayExtensions.FirstOrDefault().Doc?.FilePath,
            OemInstallSection = oemBase.Match.InstallSectionName,
            RetailBaseInf = retBase.Doc.FilePath,
            RetailInstallSection = retBase.Match.InstallSectionName,
            OemDriverVersion = oemBase.Doc.DriverVersion,
            RetailDriverVersion = retBase.Doc.DriverVersion,
            Items = items,
            DiscoveredExtensions = oemPkg.AllExtensions,
            Warnings = warnings
        };
    }

    private static List<ComparableRegistryEntry> MergeToComparableEntries(
        GpuVendor vendor,
        string targetHardwareId,
        InfDocument baseDoc,
        string baseInstallSection,
        List<(InfDocument Doc, InfHwidMatch Match)> extensions)
    {
        var (merged, _, _) = baseDoc.ExtractInstallRegistry(baseInstallSection, includeServices: true);

        foreach (var (extDoc, extMatch) in extensions)
        {
            var (extEntries, _, _) = extDoc.ExtractInstallRegistry(extMatch.InstallSectionName, includeServices: false);
            foreach (var (k, v) in extEntries)
                merged[k] = v with { IsFromExtensionInf = true };
        }

        return merged.Values
            .Select(e => new ComparableRegistryEntry(
                vendor,
                e.Scope,
                e.Root,
                e.SubKey,
                e.ValueName,
                e.ValueKind,
                e.NormalizedValue,
                e.IsFromExtensionInf,
                e.SourceInf,
                targetHardwareId))
            .ToList();
    }
}
