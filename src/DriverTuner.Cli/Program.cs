using DriverTuner.Core.Models;
using DriverTuner.Core.Workflow;

var cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "help";
var workspace = new DriverTunerWorkspace();

switch (cmd)
{
    case "scan":
        RunScan();
        return 0;

    case "diff":
        return await RunDiffAsync(args[1..]);

    case "check-ext":
        return await RunCheckExtensionsAsync(args[1..]);

    case "drs":
        RunDrsDump();
        return 0;

    case "drift":
        return RunDriftCheck(args[1..]);

    case "snapshot-save":
        return RunSnapshotSave(args[1..]);

    case "snapshot-diff":
        return RunSnapshotDiff(args[1..]);

    default:
        PrintHelp();
        return 0;
}

void PrintHelp()
{
    Console.WriteLine("""
        DriverTuner CLI — OEM-to-Latest Driver Tuning Analyzer (Vanguard-Safe)

        Commands:
          scan                                       Detect active GPUs, Audio ACP, HWIDs, and live driver info
          diff --vendor <amd|nvidia> --oem <path> --retail <path> [--hwid <id>] [--save-profile <json>]
                                                     Extract (if .exe) & diff OEM vs Retail INF tuning deltas
          check-ext <oem-dir>                        Discover & run WHQL pre-flight checks on OEM Extension INFs
          drs                                        Read NVIDIA DRS Base Profile settings via nvapi64.dll
          drift <profile.json>                       Evaluate live registry drift against a saved OEM profile
          snapshot-save [--label <name>] [--out <file.json>]
                                                     Capture full read-only Live Registry + NVAPI DRS OEM baseline snapshot
          snapshot-diff <baseline.snapshot.json> [--vendor <amd|nvidia|all>]
                                                     Diff a saved OEM live snapshot against the current live system registry
        """);
}

void RunScan()
{
    var scan = workspace.ScanHardware();
    Console.WriteLine($"Windows Build: {scan.WindowsBuild}");
    Console.WriteLine("\n=== Detected GPUs ===");
    foreach (var gpu in scan.Gpus)
    {
        Console.WriteLine($"[{gpu.ClassKeyIndex}] {gpu.Description} ({gpu.Vendor})");
        Console.WriteLine($"    Version     : {gpu.DriverVersion} ({gpu.DriverDate})");
        Console.WriteLine($"    INF/Section : {gpu.InfPath} / {gpu.InfSection}");
        Console.WriteLine($"    MatchHWID   : {gpu.MatchingDeviceId}");
        Console.WriteLine($"    InstanceId  : {gpu.DeviceInstanceId}");
        Console.WriteLine($"    Service     : {gpu.ActiveServiceName} (UsesParameters={gpu.UsesParametersSubkey})");
    }

    Console.WriteLine("\n=== Detected AMD ACP Audio ===");
    foreach (var aud in scan.AudioDevices)
        Console.WriteLine($"  {aud.Description} | {aud.HardwareId} | Ver={aud.DriverVersion} | INF={aud.InfPath}");
}

async Task<int> RunDiffAsync(string[] rest)
{
    var vendorStr = GetArg(rest, "--vendor");
    var oemPath = GetArg(rest, "--oem");
    var retailPath = GetArg(rest, "--retail");
    var explicitHwid = GetArg(rest, "--hwid");
    var saveProfilePath = GetArg(rest, "--save-profile");

    if (string.IsNullOrWhiteSpace(vendorStr) || string.IsNullOrWhiteSpace(oemPath) || string.IsNullOrWhiteSpace(retailPath))
    {
        Console.Error.WriteLine("Usage: diff --vendor <amd|nvidia> --oem <dir|exe> --retail <dir|exe> [--hwid <id>] [--save-profile <file.json>]");
        return 1;
    }

    if (!TryParseVendor(vendorStr, allowAll: false, out var vendor))
    {
        Console.Error.WriteLine($"Invalid --vendor '{vendorStr}'. Expected 'amd' or 'nvidia'.");
        return 1;
    }

    var progress = new Progress<string>(msg => Console.WriteLine($"[EXTRACT] {msg}"));
    var diff = await workspace.AnalyzeDriverPackagesAsync(vendor, oemPath, retailPath, explicitHwid, progress);

    Console.WriteLine($"\n================ {diff.Vendor} OEM vs RETAIL DIFF ================");
    Console.WriteLine($"Target HWID    : {diff.TargetHardwareId}");
    Console.WriteLine($"OEM Base INF   : {Path.GetFileName(diff.OemBaseInf)} ({diff.OemDriverVersion}, {diff.OemInstallSection})");
    if (diff.OemExtensionInf is not null)
        Console.WriteLine($"OEM Ext INF    : {Path.GetFileName(diff.OemExtensionInf)}");
    Console.WriteLine($"Retail INF     : {Path.GetFileName(diff.RetailBaseInf)} ({diff.RetailDriverVersion}, {diff.RetailInstallSection})");
    Console.WriteLine($"Summary        : Recommended={diff.RecommendedCount}, Advanced={diff.AdvancedCount}, Blocked={diff.BlockedCount}");

    foreach (var w in diff.Warnings)
        Console.WriteLine($"[WARN] {w}");

    Console.WriteLine("\n--- RECOMMENDED (Curated Whitelist, enabled by default) ---");
    foreach (var item in diff.Items.Where(i => i.Tier == SafetyTier.Recommended))
    {
        var extTag = item.IsFromExtensionInf ? "[EXT]" : "[BASE]";
        var rbTag = item.RequiresReboot ? "[REBOOT]" : "[LIVE]";
        Console.WriteLine($"  {extTag}{rbTag} [{item.Category}] {item.DisplayKeyPath} = {Trunc(item.OemValue, 70)} (Retail: {Trunc(item.RetailValue ?? "<missing>", 40)})");
    }

    Console.WriteLine("\n--- ADVANCED (Opt-in, unchecked by default) ---");
    foreach (var item in diff.Items.Where(i => i.Tier == SafetyTier.Advanced).Take(25))
        Console.WriteLine($"  [{item.Category}] {item.Scope} {item.DisplayKeyPath} = {Trunc(item.OemValue, 60)}");

    if (diff.DiscoveredExtensions.Count > 0)
    {
        Console.WriteLine("\n--- DISCOVERED OEM EXTENSION INFs ---");
        foreach (var ext in diff.DiscoveredExtensions)
            Console.WriteLine($"  [{ext.Category}] {ext.FileName} (Ver={ext.DriverVersion}, ExtId={ext.ExtensionId})");
    }

    if (!string.IsNullOrWhiteSpace(saveProfilePath))
    {
        var existing = File.Exists(saveProfilePath) ? workspace.LoadProfile(saveProfilePath) : null;
        var (_, saved) = workspace.SaveProfileFromDiff(existing, diff, outputPath: saveProfilePath);
        Console.WriteLine($"\nSaved OEM profile to: {saved}");
    }

    return 0;
}

async Task<int> RunCheckExtensionsAsync(string[] rest)
{
    if (rest.Length == 0)
    {
        Console.Error.WriteLine("Usage: check-ext <oem-directory>");
        return 1;
    }

    var results = await workspace.InspectExtensionsAsync(rest[0]);
    Console.WriteLine($"Discovered {results.Count} OEM Extension INF(s):");
    foreach (var pre in results)
    {
        var ext = pre.Extension;
        Console.WriteLine($"\n[{ext.Category}] {ext.FileName} (SafeToStage={pre.IsSafeToStage})");
        Console.WriteLine($"  ExtensionId : {ext.ExtensionId}");
        Console.WriteLine($"  Catalog     : {ext.CatalogFile} (Exists={pre.CatalogExists}, SigValid={pre.SignatureValid})");
        Console.WriteLine($"  HWID Match  : {pre.HardwareIdMatchesLiveSystem}");
        Console.WriteLine($"  Conflict    : {pre.HasExtensionIdConflict} (Existing={pre.ExistingPublishedName ?? "none"})");
        foreach (var note in pre.Notes)
            Console.WriteLine($"  - {note}");
    }
    return 0;
}

void RunDrsDump()
{
    var (avail, settings, msg) = workspace.ReadNvidiaDrs();
    Console.WriteLine(msg);
    if (!avail) return;
    foreach (var s in settings)
        Console.WriteLine($"  0x{s.SettingId:X8} | {s.SettingName,-38} = {s.Value} (Predefined={s.IsPredefined})");
}

int RunDriftCheck(string[] rest)
{
    if (rest.Length == 0)
    {
        Console.Error.WriteLine("Usage: drift <profile.json>");
        return 1;
    }
    var profile = workspace.LoadProfile(rest[0]);
    if (profile is null)
    {
        Console.Error.WriteLine($"Profile not found: {rest[0]}");
        return 1;
    }

    var report = workspace.EvaluateDrift(profile);
    Console.WriteLine($"Profile: {report.ProfileName}");
    Console.WriteLine($"Driver Version Changed: {report.HasDriverVersionChanged}");
    foreach (var vc in report.VersionChangeSummaries)
        Console.WriteLine($"  ! {vc}");
    Console.WriteLine($"Synced={report.SyncedCount}, Missing={report.MissingCount}, Drifted={report.DriftedCount}");
    foreach (var item in report.Items.Where(i => i.Status != DriftStatus.Synced))
        Console.WriteLine($"  [{item.Status}] {item.Vendor} {item.Expected.DisplayKeyPath}: Expected={item.Expected.OemValue}, Live={item.ActualLiveValue ?? "<missing>"}");
    return 0;
}

int RunSnapshotSave(string[] rest)
{
    var label = GetArg(rest, "--label") ?? "Pure OEM Baseline";
    var outPath = GetArg(rest, "--out");
    var (snap, saved) = workspace.CaptureLiveSnapshot(label, outPath);
    Console.WriteLine($"Captured Live Registry Snapshot '{snap.Label}':");
    Console.WriteLine($"  GPUs        : {snap.Gpus.Count}");
    Console.WriteLine($"  Audio ACP   : {snap.AudioDevices.Count}");
    Console.WriteLine($"  Reg Entries : {snap.Entries.Count}");
    Console.WriteLine($"  NVAPI DRS   : {snap.NvidiaDrsSettings.Count}");
    Console.WriteLine($"  Saved To    : {saved}");
    return 0;
}

int RunSnapshotDiff(string[] rest)
{
    if (rest.Length == 0)
    {
        Console.Error.WriteLine("Usage: snapshot-diff <baseline.snapshot.json> [--vendor <amd|nvidia|all>]");
        return 1;
    }

    var vendorStr = GetArg(rest, "--vendor") ?? "all";
    if (!TryParseVendor(vendorStr, allowAll: true, out var vendor))
    {
        Console.Error.WriteLine($"Invalid --vendor '{vendorStr}'. Expected 'amd', 'nvidia', or 'all'.");
        return 1;
    }

    var diff = workspace.DiffAgainstSnapshot(rest[0], vendor);
    if (diff is null)
    {
        Console.Error.WriteLine($"Snapshot not found: {rest[0]}");
        return 1;
    }

    Console.WriteLine($"=== LIVE SNAPSHOT DIFF ({diff.OemSourcePath} -> Current Live, Filter={vendor}) ===");
    Console.WriteLine($"Summary: Recommended={diff.RecommendedCount}, Advanced={diff.AdvancedCount}, Blocked={diff.BlockedCount}");
    foreach (var w in diff.Warnings)
        Console.WriteLine($"[WARN] {w}");

    Console.WriteLine("\n--- RECOMMENDED ---");
    foreach (var item in diff.Items.Where(i => i.Tier == SafetyTier.Recommended))
        Console.WriteLine($"  [{item.Vendor}][{item.Category}] {item.Scope} {item.DisplayKeyPath}: OEM={Trunc(item.OemValue, 55)} -> Live={Trunc(item.RetailValue ?? "<missing>", 40)}");

    Console.WriteLine("\n--- ADVANCED (Top 30) ---");
    foreach (var item in diff.Items.Where(i => i.Tier == SafetyTier.Advanced).Take(30))
        Console.WriteLine($"  [{item.Vendor}][{item.Category}] {item.Scope} {item.DisplayKeyPath}: OEM={Trunc(item.OemValue, 55)} -> Live={Trunc(item.RetailValue ?? "<missing>", 40)}");

    return 0;
}

static string? GetArg(string[] args, string flag)
{
    for (int i = 0; i < args.Length - 1; i++)
    {
        if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    }
    return null;
}

static bool TryParseVendor(string raw, bool allowAll, out GpuVendor vendor)
{
    switch (raw.Trim().ToLowerInvariant())
    {
        case "amd":
            vendor = GpuVendor.Amd;
            return true;
        case "nvidia":
            vendor = GpuVendor.Nvidia;
            return true;
        case "all" when allowAll:
            vendor = GpuVendor.Unknown;
            return true;
        default:
            vendor = GpuVendor.Unknown;
            return false;
    }
}

static string Trunc(string s, int max) => s.Length <= max ? s : s[..max] + "...";
