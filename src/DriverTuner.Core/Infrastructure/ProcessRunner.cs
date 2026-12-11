using System.Diagnostics;

namespace DriverTuner.Core.Infrastructure;

public sealed record ProcessResult(int ExitCode, string Stdout, string Stderr);

/// <summary>
/// Narrow seam isolating external process execution (7z, tar, pnputil, powershell)
/// using ArgumentList. Backed by OsProcessRunner in production and scripted adapters in tests.
/// </summary>
public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(string fileName, IEnumerable<string> arguments, CancellationToken ct = default);
}

public sealed class OsProcessRunner : IProcessRunner
{
    public static OsProcessRunner Instance { get; } = new();

    public async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        CancellationToken ct = default)
    {
        using var proc = new Process();
        proc.StartInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        foreach (var arg in arguments)
            proc.StartInfo.ArgumentList.Add(arg);

        proc.Start();
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);

        return new ProcessResult(proc.ExitCode, await stdoutTask, await stderrTask);
    }
}
