using System.Text;
using System.Text.Json;

namespace DriverTuner.Core.Infrastructure;

/// <summary>
/// Crash-safe JSON and text file persistence under a root directory using atomic temp-file replacement.
/// </summary>
public sealed class WorkspaceFileStore
{
    public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string RootDirectory { get; }

    public WorkspaceFileStore(string rootDirectory)
    {
        RootDirectory = rootDirectory;
    }

    public static string GetDefaultSubdirectory(string folderName) =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DriverTuner",
            folderName);

    public string ResolvePath(string fileNameOrPath) =>
        Path.IsPathRooted(fileNameOrPath)
            ? fileNameOrPath
            : Path.Combine(RootDirectory, fileNameOrPath);

    public string SaveJsonAtomic<T>(string fileNameOrPath, T value)
    {
        var fullPath = ResolvePath(fileNameOrPath);
        WriteTextAtomic(fullPath, JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8);
        return fullPath;
    }

    public void WriteTextAtomic(string fileNameOrPath, string content, Encoding encoding)
    {
        var fullPath = ResolvePath(fileNameOrPath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content, encoding);
            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }

    public T? LoadJson<T>(string filePath) where T : class
    {
        if (!File.Exists(filePath)) return null;
        return JsonSerializer.Deserialize<T>(File.ReadAllText(filePath), JsonOptions);
    }

    public List<(string FilePath, T Item)> ListJson<T>(string searchPattern) where T : class
    {
        var results = new List<(string, T)>();
        if (!Directory.Exists(RootDirectory)) return results;

        foreach (var file in Directory.EnumerateFiles(RootDirectory, searchPattern))
        {
            try
            {
                var item = LoadJson<T>(file);
                if (item is not null)
                    results.Add((file, item));
            }
            catch { }
        }

        return results;
    }
}
