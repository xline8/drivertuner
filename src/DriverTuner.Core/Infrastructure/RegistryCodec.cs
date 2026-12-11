using System.Globalization;
using System.Text;
using DriverTuner.Core.Models;
using Microsoft.Win32;

namespace DriverTuner.Core.Infrastructure;

/// <summary>
/// Pure registry value/hive encoding, parsing, and .reg file formatting (zero OS I/O).
/// </summary>
public static class RegistryCodec
{
    public const string DisplayMultiStringSeparator = " | ";

    public static RegistryHiveKind? ParseHive(string hiveText) => hiveText.Trim().ToUpperInvariant() switch
    {
        "HKLM" or "HKEY_LOCAL_MACHINE" => RegistryHiveKind.Hklm,
        "HKCU" or "HKEY_CURRENT_USER" => RegistryHiveKind.Hkcu,
        _ => null
    };

    public static string ToRegFileHiveName(RegistryHiveKind hive) => hive switch
    {
        RegistryHiveKind.Hklm => "HKEY_LOCAL_MACHINE",
        RegistryHiveKind.Hkcu => "HKEY_CURRENT_USER",
        _ => throw new ArgumentOutOfRangeException(nameof(hive), hive, "Unsupported registry hive.")
    };

    public static string ToShortHiveName(RegistryHiveKind hive) => hive switch
    {
        RegistryHiveKind.Hklm => "HKLM",
        RegistryHiveKind.Hkcu => "HKCU",
        _ => hive.ToString().ToUpperInvariant()
    };

    public static RegistryValueKindEx MapFromWin32Kind(RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.DWord => RegistryValueKindEx.DWord,
        RegistryValueKind.QWord => RegistryValueKindEx.QWord,
        RegistryValueKind.Binary => RegistryValueKindEx.Binary,
        RegistryValueKind.MultiString => RegistryValueKindEx.MultiString,
        RegistryValueKind.ExpandString => RegistryValueKindEx.ExpandString,
        _ => RegistryValueKindEx.String
    };

    public static string FormatWin32Value(object raw, RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.DWord => $"0x{unchecked((uint)(int)raw):x}",
        RegistryValueKind.QWord => $"0x{unchecked((ulong)(long)raw):x}",
        RegistryValueKind.Binary when raw is byte[] bytes => string.Join(",", bytes.Select(b => b.ToString("X2"))),
        RegistryValueKind.MultiString when raw is string[] arr => string.Join(DisplayMultiStringSeparator, arr),
        _ => raw.ToString() ?? string.Empty
    };

    public static (object Value, RegistryValueKind Win32Kind) ToWin32Value(string valueName, RegistryValueKindEx kind, string value) => kind switch
    {
        RegistryValueKindEx.DWord => TryParseUInt32(value, out var dword)
            ? (unchecked((int)dword), RegistryValueKind.DWord)
            : throw new FormatException($"Invalid DWORD value '{value}' for '{valueName}'."),

        RegistryValueKindEx.QWord => TryParseUInt64(value, out var qword)
            ? (unchecked((long)qword), RegistryValueKind.QWord)
            : throw new FormatException($"Invalid QWORD value '{value}' for '{valueName}'."),

        RegistryValueKindEx.Binary => (ParseHexBytes(value), RegistryValueKind.Binary),
        RegistryValueKindEx.MultiString => (SplitMultiString(value), RegistryValueKind.MultiString),
        RegistryValueKindEx.ExpandString => (value, RegistryValueKind.ExpandString),
        _ => (value, RegistryValueKind.String)
    };

    public static string FormatRegFileValue(RegistryValueKindEx kind, string value) => kind switch
    {
        RegistryValueKindEx.DWord => TryParseUInt32(value, out var num)
            ? $"dword:{num:x8}"
            : throw new FormatException($"Invalid DWORD value '{value}'."),

        RegistryValueKindEx.QWord => TryParseUInt64(value, out var qnum)
            ? $"hex(b):{string.Join(",", BitConverter.GetBytes(qnum).Select(b => b.ToString("x2")))}"
            : throw new FormatException($"Invalid QWORD value '{value}'."),

        RegistryValueKindEx.Binary =>
            $"hex:{string.Join(",", ParseHexBytes(value).Select(b => b.ToString("x2")))}",

        RegistryValueKindEx.ExpandString =>
            $"hex(2):{string.Join(",", Encoding.Unicode.GetBytes(value + "\0").Select(b => b.ToString("x2")))}",

        RegistryValueKindEx.MultiString =>
            $"hex(7):{string.Join(",", Encoding.Unicode.GetBytes(string.Join("\0", SplitMultiString(value)) + "\0\0").Select(b => b.ToString("x2")))}",

        _ => $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\""
    };

    public static bool TryParseUInt32(string text, out uint result)
    {
        var s = text.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result);
        return uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
    }

    public static bool TryParseUInt64(string text, out ulong result)
    {
        var s = text.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ulong.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result);
        return ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
    }

    public static byte[] ParseHexBytes(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(b => byte.Parse(b, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
            .ToArray();

    public static string[] SplitMultiString(string text) =>
        text.Split(DisplayMultiStringSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static bool ValuesEqual(RegistryValueKindEx kind, string? left, string? right)
    {
        if (left is null && right is null) return true;
        if (left is null || right is null) return false;

        if (kind == RegistryValueKindEx.MultiString)
            return SplitMultiString(left).SequenceEqual(SplitMultiString(right), StringComparer.OrdinalIgnoreCase);

        return string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
