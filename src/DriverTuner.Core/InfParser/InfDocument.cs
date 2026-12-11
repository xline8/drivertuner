using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;

namespace DriverTuner.Core.InfParser;

public sealed record InfHwidMatch(
    string ModelSectionName,
    string InstallSectionName,
    string HardwareId,
    int TargetBuildNumber,
    int SpecificityScore);

public sealed partial class InfDocument
{
    private static readonly Regex TokenRegex = CreateTokenRegex();
    private static readonly Regex BuildTargetRegex = CreateBuildTargetRegex();

    [GeneratedRegex(@"%([^%]+)%")]
    private static partial Regex CreateTokenRegex();

    [GeneratedRegex(@"NTamd64\.10\.0(?:\.\.\.(\d+))?", RegexOptions.IgnoreCase)]
    private static partial Regex CreateBuildTargetRegex();

    public string FilePath { get; }
    public string ClassName { get; }
    public string ExtensionId { get; }
    public string CatalogFile { get; }
    public string DriverVersion { get; }
    public bool IsExtensionInf => ClassName.Equals("Extension", StringComparison.OrdinalIgnoreCase);

    private readonly Dictionary<string, List<string>> _sections = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _originalSectionNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);

    private InfDocument(string filePath, string content)
    {
        FilePath = filePath;
        ParseContent(content);

        ClassName = GetVersionDirective("Class");
        ExtensionId = GetVersionDirective("ExtensionId");
        CatalogFile = GetVersionDirective("CatalogFile");
        var rawVer = GetVersionDirective("DriverVer");
        var verParts = rawVer.Split(',', StringSplitOptions.TrimEntries);
        DriverVersion = verParts.Length >= 2 ? verParts[1] : rawVer;
    }

    public static string ReadInfText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        return Encoding.UTF8.GetString(bytes);
    }

    public static InfDocument ParseFile(string path) => new(path, ReadInfText(path));

    public static InfDocument ParseText(string text, string virtualPath = "memory.inf") => new(virtualPath, text);

    public List<InfHwidMatch> FindMatchesBySubsystem(string subsystemId, int windowsBuildNumber = 26200)
    {
        var results = new List<InfHwidMatch>();
        if (string.IsNullOrWhiteSpace(subsystemId))
            return results;

        var token = $"SUBSYS_{subsystemId.Trim()}";
        foreach (var (secName, targetBuild) in ResolveManufacturerModelSections(windowsBuildNumber))
        {
            foreach (var line in GetSectionLines(secName))
            {
                if (!line.Contains(token, StringComparison.OrdinalIgnoreCase)) continue;
                var eq = line.IndexOf('=');
                if (eq < 0) continue;

                var parts = SplitInfCsv(line[(eq + 1)..]);
                if (parts.Count < 2) continue;

                results.Add(new InfHwidMatch(
                    _originalSectionNames.GetValueOrDefault(secName, secName),
                    parts[0].Trim(),
                    parts[1].Trim(),
                    targetBuild,
                    100));
            }
        }
        return results;
    }

    public IReadOnlyList<string> GetSectionLines(string sectionName) =>
        _sections.TryGetValue(sectionName, out var list) ? list : [];

    public bool HasSection(string sectionName) => _sections.ContainsKey(sectionName);

    public string ExpandStrings(string value)
    {
        if (string.IsNullOrEmpty(value) || !value.Contains('%'))
            return value;

        return TokenRegex.Replace(value, m =>
        {
            var key = m.Groups[1].Value;
            return _strings.TryGetValue(key, out var replacement) ? replacement : m.Value;
        });
    }

    public InfHwidMatch? FindBestMatchForHardwareId(string targetHardwareId, int windowsBuildNumber = 26200)
    {
        var matches = FindAllMatchesForHardwareId(targetHardwareId, windowsBuildNumber);
        return matches
            .OrderByDescending(m => m.SpecificityScore)
            .ThenByDescending(m => m.TargetBuildNumber)
            .FirstOrDefault();
    }

    public List<InfHwidMatch> FindAllMatchesForHardwareId(string targetHardwareId, int windowsBuildNumber = 26200)
    {
        var results = new List<InfHwidMatch>();
        var targetPci = PciHardwareId.Parse(targetHardwareId);

        var modelSections = ResolveManufacturerModelSections(windowsBuildNumber);
        foreach (var (secName, targetBuild) in modelSections)
        {
            foreach (var line in GetSectionLines(secName))
            {
                var eq = line.IndexOf('=');
                if (eq < 0) continue;

                var rhs = line[(eq + 1)..];
                var parts = SplitInfCsv(rhs);
                if (parts.Count < 2) continue;

                var installSection = parts[0].Trim();
                var rawHwid = parts[1].Trim();
                int score = targetPci.ScoreCandidateMatch(PciHardwareId.Parse(rawHwid));

                if (score > 0)
                {
                    results.Add(new InfHwidMatch(
                        _originalSectionNames.GetValueOrDefault(secName, secName),
                        installSection,
                        rawHwid,
                        targetBuild,
                        score));
                }
            }
        }

        return results;
    }

    public (Dictionary<string, InfRegistryEntry> Entries, List<(string ServiceName, string ServiceSection)> Services, List<string> DelRegKeys)
        ExtractInstallRegistry(string installSection, bool includeServices = true)
    {
        var addRegRefs = new List<(string Scope, string SectionName)>();
        var delRegRefs = new List<(string Scope, string SectionName)>();
        var services = new List<(string ServiceName, string ServiceSection)>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void WalkSection(string sectionName, string scope)
        {
            if (!visited.Add($"{scope}|{sectionName}"))
                return;

            foreach (var line in GetSectionLines(sectionName))
            {
                var eq = line.IndexOf('=');
                if (eq < 0) continue;

                var directive = line[..eq].Trim();
                var value = line[(eq + 1)..].Trim();

                if (directive.Equals("AddReg", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var r in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        addRegRefs.Add((scope, r));
                }
                else if (directive.Equals("DelReg", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var r in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        delRegRefs.Add((scope, r));
                }
                else if (includeServices && directive.Equals("AddService", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = SplitInfCsv(value);
                    if (parts.Count >= 3)
                    {
                        var svcName = Unquote(ExpandStrings(parts[0]));
                        var svcSec = parts[2].Trim();
                        services.Add((svcName, svcSec));
                        WalkSection(svcSec, RegistryScopes.Service(svcName));
                    }
                }
            }
        }

        WalkSection(installSection, RegistryScopes.Device);
        WalkSection($"{installSection}.HW", "HW");
        if (includeServices)
            WalkSection($"{installSection}.Services", "SVC_ROOT");

        var entries = new Dictionary<string, InfRegistryEntry>(StringComparer.OrdinalIgnoreCase);
        var infFileName = Path.GetFileName(FilePath);

        foreach (var (scope, refSec) in addRegRefs)
        {
            foreach (var line in GetSectionLines(refSec))
            {
                var parts = SplitInfCsv(line);
                if (parts.Count < 3) continue;

                var root = Unquote(parts[0]).ToUpperInvariant();
                var subkey = Unquote(ExpandStrings(parts[1]));
                var valName = Unquote(ExpandStrings(parts[2]));
                var flagsStr = parts.Count > 3 ? ExpandStrings(parts[3]).Trim() : string.Empty;
                var rawVal = parts.Count > 4 ? ExpandStrings(string.Join(",", parts.Skip(4)).Trim()) : string.Empty;

                var (kind, isAppend) = ParseRegistryFlags(flagsStr);
                var normalized = NormalizeValue(rawVal, kind);
                var keyId = $"{scope}|{root}|{subkey}|{valName}";

                if (isAppend && entries.TryGetValue(keyId, out var existing))
                {
                    entries[keyId] = existing with
                    {
                        NormalizedValue = string.IsNullOrEmpty(existing.NormalizedValue)
                            ? normalized
                            : $"{existing.NormalizedValue} | {normalized}",
                        RawValue = $"{existing.RawValue} | {rawVal}"
                    };
                }
                else
                {
                    entries[keyId] = new InfRegistryEntry
                    {
                        Scope = scope,
                        Root = root,
                        SubKey = subkey,
                        ValueName = valName,
                        ValueKind = kind,
                        FlagsRaw = flagsStr,
                        NormalizedValue = normalized,
                        RawValue = rawVal,
                        SourceInf = infFileName,
                        SourceSection = refSec,
                        IsFromExtensionInf = IsExtensionInf
                    };
                }
            }
        }

        var delRegKeys = new List<string>();
        foreach (var (_, refSec) in delRegRefs)
        {
            foreach (var line in GetSectionLines(refSec))
            {
                var parts = SplitInfCsv(line);
                if (parts.Count >= 3)
                    delRegKeys.Add($"{Unquote(parts[0]).ToUpperInvariant()}\\{Unquote(parts[1])}\\{Unquote(parts[2])}");
            }
        }

        return (entries, services, delRegKeys);
    }

    private List<(string SectionName, int BuildTarget)> ResolveManufacturerModelSections(int windowsBuildNumber)
    {
        var targets = new List<(string SectionName, int BuildTarget)>();
        foreach (var line in GetSectionLines("Manufacturer"))
        {
            var eq = line.IndexOf('=');
            if (eq < 0) continue;

            var parts = SplitInfCsv(line[(eq + 1)..]);
            if (parts.Count == 0) continue;

            var baseSec = parts[0].Trim();
            if (parts.Count == 1)
            {
                if (HasSection(baseSec))
                    targets.Add((baseSec, 0));
                continue;
            }

            foreach (var deco in parts.Skip(1).Select(p => p.Trim()).Where(p => !string.IsNullOrEmpty(p)))
            {
                var candidate = $"{baseSec}.{deco}";
                if (!HasSection(candidate)) continue;

                var m = BuildTargetRegex.Match(deco);
                if (m.Success)
                {
                    var buildNum = m.Groups[1].Success && int.TryParse(m.Groups[1].Value, out var b) ? b : 10000;
                    if (buildNum <= windowsBuildNumber)
                        targets.Add((candidate, buildNum));
                }
                else if (deco.StartsWith("NTamd64", StringComparison.OrdinalIgnoreCase))
                {
                    targets.Add((candidate, 1));
                }
            }
        }

        if (targets.Count == 0)
        {
            // Fallback: scan any section containing NTamd64
            foreach (var sec in _sections.Keys.Where(k => k.Contains("NTamd64", StringComparison.OrdinalIgnoreCase)))
                targets.Add((sec, 1));
        }

        return targets;
    }

    private string GetVersionDirective(string key)
    {
        foreach (var line in GetSectionLines("Version"))
        {
            var eq = line.IndexOf('=');
            if (eq < 0) continue;
            if (line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return Unquote(ExpandStrings(line[(eq + 1)..].Trim()));
        }
        return string.Empty;
    }

    private void ParseContent(string content)
    {
        var mergedLines = new List<string>();
        var buffer = new StringBuilder();

        using (var reader = new StringReader(content))
        {
            string? rawLine;
            while ((rawLine = reader.ReadLine()) is not null)
            {
                var cleaned = StripCommentOutsideQuotes(rawLine).Trim();
                if (cleaned.Length == 0)
                {
                    if (buffer.Length > 0)
                    {
                        mergedLines.Add(buffer.ToString());
                        buffer.Clear();
                    }
                    continue;
                }

                if (cleaned.EndsWith('\\'))
                {
                    buffer.Append(cleaned[..^1].TrimEnd());
                }
                else if (buffer.Length > 0)
                {
                    buffer.Append(cleaned);
                    mergedLines.Add(buffer.ToString());
                    buffer.Clear();
                }
                else
                {
                    mergedLines.Add(cleaned);
                }
            }
        }

        if (buffer.Length > 0)
            mergedLines.Add(buffer.ToString());

        string? currentSection = null;
        foreach (var line in mergedLines)
        {
            if (line.StartsWith('[') && line.Contains(']'))
            {
                var end = line.IndexOf(']');
                var secName = line[1..end].Trim();
                currentSection = secName;
                if (!_sections.ContainsKey(secName))
                {
                    _sections[secName] = [];
                    _originalSectionNames[secName] = secName;
                }
            }
            else if (currentSection is not null)
            {
                _sections[currentSection].Add(line);
            }
        }

        foreach (var sline in GetSectionLines("Strings"))
        {
            var eq = sline.IndexOf('=');
            if (eq < 0) continue;
            var k = sline[..eq].Trim();
            var v = Unquote(sline[(eq + 1)..].Trim());
            _strings[k] = v;
        }
    }

    private static string StripCommentOutsideQuotes(string line)
    {
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"') inQuotes = !inQuotes;
            else if (ch == ';' && !inQuotes) return line[..i];
        }
        return line;
    }

    public static List<string> SplitInfCsv(string line)
    {
        var parts = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;

        foreach (var ch in line)
        {
            if (ch == '"')
            {
                inQuotes = !inQuotes;
                sb.Append(ch);
            }
            else if (ch == ',' && !inQuotes)
            {
                parts.Add(sb.ToString().Trim());
                sb.Clear();
            }
            else
            {
                sb.Append(ch);
            }
        }

        parts.Add(sb.ToString().Trim());
        return parts;
    }

    public static (RegistryValueKindEx Kind, bool IsAppend) ParseRegistryFlags(string flagsStr)
    {
        if (string.IsNullOrWhiteSpace(flagsStr))
            return (RegistryValueKindEx.String, false);

        uint flags = ParseUInt(flagsStr);
        bool isAppend = (flags & 0x00000008) != 0 && (flags & 0x00010000) != 0;

        // Standard Windows INF AddReg flags
        uint baseType = flags & 0xFFFF0001;
        return baseType switch
        {
            0x00010001 => (RegistryValueKindEx.DWord, false),
            0x00000001 => (RegistryValueKindEx.Binary, false),
            0x00010000 => (RegistryValueKindEx.MultiString, isAppend),
            0x00020000 => (RegistryValueKindEx.ExpandString, false),
            0x00000000 => (RegistryValueKindEx.String, false),
            _ => (flags & 0x00010001) == 0x00010001
                ? (RegistryValueKindEx.DWord, false)
                : (RegistryValueKindEx.String, isAppend)
        };
    }

    public static string NormalizeValue(string rawVal, RegistryValueKindEx kind)
    {
        var unquoted = Unquote(rawVal);
        if (kind == RegistryValueKindEx.DWord)
        {
            if (RegistryCodec.TryParseUInt32(unquoted, out var num))
                return $"0x{num:x}";
        }
        else if (kind == RegistryValueKindEx.Binary)
        {
            var bytes = unquoted.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(b => byte.TryParse(b, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bv)
                    ? bv.ToString("X2")
                    : b.ToUpperInvariant());
            return string.Join(",", bytes);
        }
        else if (kind == RegistryValueKindEx.MultiString)
        {
            var items = SplitInfCsv(rawVal).Select(s => Unquote(s).Trim()).Where(s => s.Length > 0);
            return string.Join(RegistryCodec.DisplayMultiStringSeparator, items);
        }
        return unquoted;
    }

    private static string Unquote(string s)
    {
        s = s.Trim();
        return s.Length >= 2 && s[0] == '"' && s[^1] == '"' ? s[1..^1] : s;
    }

    private static uint ParseUInt(string s) => RegistryCodec.TryParseUInt32(s, out var v) ? v : 0;
}
