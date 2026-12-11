using System.Security.Cryptography;
using System.Text;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;

namespace DriverTuner.Core.Extraction;

public sealed record DriverStoreCandidate(
    string FolderPath,
    string InfFilePath,
    string InfFileName,
    DateTime LastModifiedUtc);

public sealed class PackageExtractor
{
    private static readonly byte[] SevenZipMagic = [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C];
    public const string DefaultDriverStorePath = @"C:\Windows\System32\DriverStore\FileRepository";

    private readonly IProcessRunner _processRunner;
    private readonly Func<string?> _sevenZipLocator;
    private readonly Func<string?> _tarLocator;

    public PackageExtractor(
        IProcessRunner? processRunner = null,
        Func<string?>? sevenZipLocator = null,
        Func<string?>? tarLocator = null)
    {
        _processRunner = processRunner ?? OsProcessRunner.Instance;
        _sevenZipLocator = sevenZipLocator ?? FindSevenZipExecutable;
        _tarLocator = tarLocator ?? FindBuiltInTarExecutable;
    }

    public static string? FindBuiltInTarExecutable()
    {
        var tarPath = Path.Combine(Environment.SystemDirectory, "tar.exe");
        return File.Exists(tarPath) ? tarPath : null;
    }

    public static string? FindSevenZipExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "tools", "7za.exe"),
            Path.Combine(AppContext.BaseDirectory, "7za.exe"),
            Path.Combine(AppContext.BaseDirectory, "7z.exe"),
            @"C:\Program Files\7-Zip\7z.exe",
            @"C:\Program Files (x86)\7-Zip\7z.exe"
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path)) return path;
        }

        var envPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in envPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var p1 = Path.Combine(dir.Trim(), "7z.exe");
            if (File.Exists(p1)) return p1;
            var p2 = Path.Combine(dir.Trim(), "7za.exe");
            if (File.Exists(p2)) return p2;
        }

        return null;
    }

    public async Task<string> ResolveOrExtractAsync(
        string inputPath,
        string workDirectory,
        bool infAndCatOnly = true,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (Directory.Exists(inputPath))
            return inputPath;

        if (!File.Exists(inputPath))
            throw new FileNotFoundException($"Driver package not found: {inputPath}", inputPath);

        var ext = Path.GetExtension(inputPath);
        if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".7z", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"Unsupported driver package format: {ext}");
        }

        var targetDir = Path.Combine(workDirectory, BuildCacheFolderName(inputPath, infAndCatOnly));
        if (Directory.Exists(targetDir) && Directory.EnumerateFiles(targetDir, "*.inf", SearchOption.AllDirectories).Any())
        {
            progress?.Report($"Using cached extracted package at {targetDir}");
            return targetDir;
        }

        Directory.CreateDirectory(workDirectory);
        var stagingDir = $"{targetDir}.staging_{Guid.NewGuid():N}";
        Directory.CreateDirectory(stagingDir);

        try
        {
            var extracted = false;
            var sevenZip = _sevenZipLocator();
            if (!string.IsNullOrWhiteSpace(sevenZip))
            {
                progress?.Report($"Extracting {Path.GetFileName(inputPath)} using {Path.GetFileName(sevenZip)}...");
                var szArgs = new List<string> { "x", inputPath, $"-o{stagingDir}", "-y" };
                if (infAndCatOnly)
                    szArgs.AddRange(["-r", "*.inf", "*.cat", "*.xml", "*.txt"]);

                var res = await _processRunner.RunAsync(sevenZip, szArgs, ct);
                if (res.ExitCode == 0 && Directory.EnumerateFiles(stagingDir, "*.inf", SearchOption.AllDirectories).Any())
                    extracted = true;
                else
                    progress?.Report($"7-Zip returned code {res.ExitCode} ({res.Stderr.Trim()}); falling back to Windows built-in tar...");
            }

            if (!extracted)
                await ExtractViaBuiltInTarAsync(inputPath, stagingDir, infAndCatOnly, progress, ct);

            if (!Directory.EnumerateFiles(stagingDir, "*.inf", SearchOption.AllDirectories).Any())
                throw new InvalidOperationException($"No .inf files were extracted from {Path.GetFileName(inputPath)}.");

            if (Directory.Exists(targetDir))
                Directory.Delete(targetDir, recursive: true);

            Directory.Move(stagingDir, targetDir);
            return targetDir;
        }
        catch
        {
            try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true); } catch { }
            throw;
        }
    }

    private static string BuildCacheFolderName(string inputPath, bool infAndCatOnly)
    {
        var fi = new FileInfo(inputPath);
        var fingerprint = $"{fi.Name}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{infAndCatOnly}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)))[..10].ToLowerInvariant();
        return $"{Path.GetFileNameWithoutExtension(inputPath)}_{hash}";
    }

    public async Task<string> ExtractViaBuiltInTarAsync(
        string archiveOrExePath,
        string targetDir,
        bool infAndCatOnly,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        var tarPath = _tarLocator();
        if (string.IsNullOrWhiteSpace(tarPath))
            throw new InvalidOperationException("Neither 7-Zip nor Windows built-in tar.exe was found.");

        string archiveToRead = archiveOrExePath;
        string? temp7zPath = null;

        try
        {
            if (Path.GetExtension(archiveOrExePath).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report($"Scanning {Path.GetFileName(archiveOrExePath)} for embedded 7-Zip SFX payload...");
                var offset = FindEmbeddedSevenZipOffset(archiveOrExePath);
                if (offset < 0)
                    throw new InvalidOperationException(
                        $"Could not find embedded 7-Zip signature in {Path.GetFileName(archiveOrExePath)}. Install 7-Zip or extract manually.");

                temp7zPath = Path.Combine(targetDir, "_sfx_payload.7z");
                progress?.Report($"Slicing 7-Zip payload from byte offset {offset:N0}...");
                await SliceFileAsync(archiveOrExePath, temp7zPath, offset, ct);
                archiveToRead = temp7zPath;
            }

            if (infAndCatOnly)
            {
                progress?.Report("Listing INF/CAT entries inside archive...");
                var listRes = await _processRunner.RunAsync(tarPath, ["-tf", archiveToRead], ct);
                if (listRes.ExitCode != 0)
                    throw new InvalidOperationException($"tar -tf failed ({listRes.ExitCode}): {listRes.Stderr}");

                var selected = listRes.Stdout
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Where(s => s.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) ||
                                s.EndsWith(".cat", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (selected.Count == 0)
                    throw new InvalidOperationException("No .inf files were found inside the archive.");

                progress?.Report($"Extracting {selected.Count} INF/CAT files via Windows tar.exe...");
                const int batchSize = 35;
                for (int i = 0; i < selected.Count; i += batchSize)
                {
                    var batchArgs = new List<string> { "-xf", archiveToRead, "-C", targetDir };
                    batchArgs.AddRange(selected.Skip(i).Take(batchSize));
                    var exRes = await _processRunner.RunAsync(tarPath, batchArgs, ct);
                    if (exRes.ExitCode != 0)
                        throw new InvalidOperationException($"tar -xf failed ({exRes.ExitCode}): {exRes.Stderr}");
                }
            }
            else
            {
                progress?.Report("Extracting full archive via Windows tar.exe...");
                var exRes = await _processRunner.RunAsync(tarPath, ["-xf", archiveToRead, "-C", targetDir], ct);
                if (exRes.ExitCode != 0)
                    throw new InvalidOperationException($"tar -xf failed ({exRes.ExitCode}): {exRes.Stderr}");
            }

            return targetDir;
        }
        finally
        {
            if (temp7zPath is not null && File.Exists(temp7zPath))
            {
                try { File.Delete(temp7zPath); } catch { }
            }
        }
    }

    public List<DriverStoreCandidate> ScanDriverStoreForVendor(GpuVendor vendor, string? driverStoreRoot = null)
    {
        var root = driverStoreRoot ?? DefaultDriverStorePath;
        var results = new List<DriverStoreCandidate>();
        if (!Directory.Exists(root)) return results;

        var prefixes = RegistryTargetResolver.GetDriverStorePrefixes(vendor);

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var dirName = Path.GetFileName(dir);
                if (!prefixes.Any(p => dirName.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                    continue;

                foreach (var inf in Directory.EnumerateFiles(dir, "*.inf", SearchOption.TopDirectoryOnly))
                {
                    var fi = new FileInfo(inf);
                    results.Add(new DriverStoreCandidate(dir, inf, fi.Name, fi.LastWriteTimeUtc));
                }
            }
        }
        catch { }

        return results.OrderByDescending(r => r.LastModifiedUtc).ToList();
    }

    public static long FindEmbeddedSevenZipOffset(string filePath, int maxScanBytes = 8 * 1024 * 1024)
    {
        using var fs = File.OpenRead(filePath);
        var toRead = (int)Math.Min(fs.Length, maxScanBytes);
        var buffer = new byte[toRead];
        var read = 0;
        while (read < toRead)
        {
            var n = fs.Read(buffer, read, toRead - read);
            if (n <= 0) break;
            read += n;
        }
        return buffer.AsSpan(0, read).IndexOf(SevenZipMagic);
    }

    private static async Task SliceFileAsync(string srcPath, string dstPath, long offset, CancellationToken ct)
    {
        await using var src = new FileStream(srcPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, useAsync: true);
        await using var dst = new FileStream(dstPath, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, useAsync: true);
        src.Seek(offset, SeekOrigin.Begin);
        await src.CopyToAsync(dst, 1024 * 1024, ct);
    }
}
