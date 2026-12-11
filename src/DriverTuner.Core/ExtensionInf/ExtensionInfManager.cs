using System.Text.RegularExpressions;
using DriverTuner.Core.Hardware;
using DriverTuner.Core.InfParser;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;

namespace DriverTuner.Core.ExtensionInf;

/// <summary>
/// Manages OEM Extension INF discovery, WHQL signature & DriverStore pre-flight checks, staging, and rollback.
/// </summary>
public sealed partial class ExtensionInfManager
{
    private readonly HardwareDetector _hardware;
    private readonly IProcessRunner _processRunner;

    public ExtensionInfManager(
        HardwareDetector? hardware = null,
        IProcessRunner? processRunner = null)
    {
        _hardware = hardware ?? new HardwareDetector();
        _processRunner = processRunner ?? OsProcessRunner.Instance;
    }

    public static ExtensionInfInfo BuildExtensionInfo(
        InfDocument doc,
        IReadOnlyList<InfHwidMatch> matches,
        GpuVendor? vendorOverride = null,
        ExtensionCategory? categoryOverride = null) =>
        InfPackageCatalog.BuildExtensionInfo(doc, matches, vendorOverride, categoryOverride);

    public List<ExtensionInfInfo> DiscoverOemExtensions(
        string oemRootDirectory,
        string subsystemId,
        int? windowsBuildNumber = null) =>
        InfPackageCatalog.DiscoverExtensionsBySubsystem(
            oemRootDirectory,
            subsystemId,
            windowsBuildNumber ?? _hardware.GetWindowsBuildNumber());

    public async Task<List<ExtensionPreFlightResult>> RunPreFlightChecksAsync(
        IReadOnlyList<ExtensionInfInfo> extensions,
        CancellationToken ct = default)
    {
        if (extensions.Count == 0)
            return [];

        var driverStoreEnum = await EnumerateDriverStoreExtensionsAsync(ct);
        var allLiveHwids = _hardware.DetectGpus().Select(g => PciHardwareId.Parse(g.MatchingDeviceId))
            .Concat(_hardware.DetectAmdAcpAudioDevices().Select(a => PciHardwareId.Parse(a.HardwareId)))
            .ToList();

        var results = await Task.WhenAll(extensions.Select(ext =>
            RunPreFlightSingleAsync(ext, driverStoreEnum, allLiveHwids, ct)));
        return results.ToList();
    }

    public async Task<ExtensionPreFlightResult> RunPreFlightCheckAsync(
        ExtensionInfInfo ext,
        CancellationToken ct = default)
    {
        var results = await RunPreFlightChecksAsync([ext], ct);
        return results[0];
    }

    private async Task<ExtensionPreFlightResult> RunPreFlightSingleAsync(
        ExtensionInfInfo ext,
        (bool Available, string Stdout, string ErrorNote) driverStoreEnum,
        IReadOnlyList<PciHardwareId> allLiveHwids,
        CancellationToken ct)
    {
        var notes = new List<string>();
        var dir = Path.GetDirectoryName(ext.InfPath) ?? string.Empty;
        var catPath = string.IsNullOrWhiteSpace(ext.CatalogFile) ? string.Empty : Path.Combine(dir, ext.CatalogFile);
        bool catExists = !string.IsNullOrWhiteSpace(catPath) && File.Exists(catPath);

        var (sigValid, signer, sigNote) = catExists
            ? await VerifyCatalogSignatureAsync(catPath, ct)
            : (false, string.Empty, $"Missing catalog file '{ext.CatalogFile}' next to {ext.FileName} — cannot verify WHQL signature.");
        notes.Add(sigNote);

        var (existingPub, conflict, conflictNote) = CheckDriverStoreConflict(ext, driverStoreEnum);

        bool hwidMatches = ext.MatchedHardwareIds
            .Select(PciHardwareId.Parse)
            .Any(candidate => allLiveHwids.Any(candidate.MatchesLiveDevice));

        notes.Add(hwidMatches
            ? "Hardware ID matches an active device on this system."
            : "WARNING: None of this Extension INF's Hardware IDs matched currently detected GPU/Audio devices.");

        if (!string.IsNullOrWhiteSpace(conflictNote))
            notes.Add(conflictNote);

        return new ExtensionPreFlightResult
        {
            Extension = ext,
            CatalogExists = catExists,
            SignatureValid = sigValid,
            SignerName = signer,
            HardwareIdMatchesLiveSystem = hwidMatches,
            HasExtensionIdConflict = conflict,
            ExistingPublishedName = existingPub,
            ConflictDetails = conflict ? conflictNote : null,
            Notes = notes
        };
    }

    public async Task<(bool Success, string? PublishedInfName, string Output)> StageAndInstallAsync(
        ExtensionInfInfo ext,
        CancellationToken ct = default)
    {
        var pre = await RunPreFlightCheckAsync(ext, ct);
        if (!pre.IsSafeToStage)
        {
            return (false, null,
                $"Pre-flight check failed — refusing to stage unsigned or mismatched Extension INF.\n{string.Join("\n", pre.Notes)}");
        }

        var res = await _processRunner.RunAsync("pnputil.exe", ["/add-driver", ext.InfPath, "/install"], ct);
        var combined = $"{res.Stdout}\n{res.Stderr}".Trim();
        var match = PublishedNameRegex().Match(combined);
        return (res.ExitCode is 0 or 3010, match.Success ? match.Groups[1].Value : null, combined);
    }

    public async Task<(bool Success, string Output)> UninstallRollbackAsync(
        string publishedOemInfName,
        CancellationToken ct = default)
    {
        if (!OemInfNameRegex().IsMatch(publishedOemInfName))
            return (false, $"Invalid published INF name '{publishedOemInfName}'. Expected format like 'oem12.inf'.");

        var res = await _processRunner.RunAsync("pnputil.exe", ["/delete-driver", publishedOemInfName, "/uninstall"], ct);
        return (res.ExitCode is 0 or 3010, $"{res.Stdout}\n{res.Stderr}".Trim());
    }

    private async Task<(bool Valid, string Signer, string Note)> VerifyCatalogSignatureAsync(
        string catPath,
        CancellationToken ct)
    {
        try
        {
            var escaped = catPath.Replace("'", "''");
            var script = $"$s = Get-AuthenticodeSignature -LiteralPath '{escaped}'; Write-Output ($s.Status.ToString() + '|' + $s.SignerCertificate.Subject)";
            var res = await _processRunner.RunAsync("powershell.exe", ["-NoProfile", "-Command", script], ct);

            var line = res.Stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? string.Empty;
            var parts = line.Split('|', 2);
            var status = parts.Length > 0 ? parts[0].Trim() : string.Empty;
            var subject = parts.Length > 1 ? parts[1].Trim() : string.Empty;

            if (res.ExitCode == 0 && status.Equals("Valid", StringComparison.OrdinalIgnoreCase))
                return (true, subject, $"WHQL/Authenticode signature VALID ({subject}).");

            return (false, subject,
                $"Catalog signature status: {(string.IsNullOrEmpty(status) ? "Unknown" : status)} {(string.IsNullOrEmpty(res.Stderr) ? subject : res.Stderr.Trim())}".Trim());
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Signature verification failed: {ex.Message}");
        }
    }

    private async Task<(bool Available, string Stdout, string ErrorNote)> EnumerateDriverStoreExtensionsAsync(
        CancellationToken ct)
    {
        try
        {
            var res = await _processRunner.RunAsync("pnputil.exe", ["/enum-drivers", "/class", "Extension"], ct);
            return res.ExitCode == 0
                ? (true, res.Stdout, string.Empty)
                : (false, string.Empty, "Could not enumerate DriverStore extensions via pnputil.");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"DriverStore conflict check skipped: {ex.Message}");
        }
    }

    private static (string? PublishedName, bool Conflict, string Note) CheckDriverStoreConflict(
        ExtensionInfInfo ext,
        (bool Available, string Stdout, string ErrorNote) driverStoreEnum)
    {
        if (!driverStoreEnum.Available)
            return (null, false, driverStoreEnum.ErrorNote);

        var fileTokenPattern = $@"(?i)(?:^|[\s:\\/]){Regex.Escape(ext.FileName)}(?:$|[\s\r\n])";
        foreach (var block in driverStoreEnum.Stdout.Split(["\r\n\r\n", "\n\n"], StringSplitOptions.RemoveEmptyEntries))
        {
            bool sameOriginal = !string.IsNullOrWhiteSpace(ext.FileName) && Regex.IsMatch(block, fileTokenPattern);
            bool sameExtId = !string.IsNullOrWhiteSpace(ext.ExtensionId) &&
                             block.Contains(ext.ExtensionId, StringComparison.OrdinalIgnoreCase);

            if (!sameOriginal && !sameExtId)
                continue;

            var publishedLine = block.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(l => l.Contains("Published", StringComparison.OrdinalIgnoreCase));
            var pubMatch = PublishedNameRegex().Match(publishedLine ?? block);
            var pub = pubMatch.Success ? pubMatch.Groups[1].Value : null;
            return (pub, true, $"Already staged in DriverStore as {pub ?? "unknown"} ({ext.FileName}).");
        }

        return (null, false, "No conflicting ExtensionId currently staged in DriverStore.");
    }

    [GeneratedRegex(@"(oem\d+\.inf)", RegexOptions.IgnoreCase)]
    private static partial Regex PublishedNameRegex();

    [GeneratedRegex(@"^oem\d+\.inf$", RegexOptions.IgnoreCase)]
    private static partial Regex OemInfNameRegex();
}
