using System.Runtime.InteropServices;
using DriverTuner.Core.Infrastructure;
using DriverTuner.Core.Models;

namespace DriverTuner.Core.NvidiaDrs;

/// <summary>
/// Narrow seam isolating native nvapi64.dll DRS calls from Core workflow & snapshot logic.
/// </summary>
public interface INvApiDrsService
{
    (bool Available, List<DrsSettingEntry> Settings, string StatusMessage) ReadCuratedBaseProfileSettings();
    (bool Success, int AppliedCount, string StatusMessage) SetPowerManagementPreferMaxPerformance(bool preferMax);
    (bool Success, int AppliedCount, string StatusMessage) ApplyBaseProfileDwordSettings(IReadOnlyList<DrsSettingEntry> entries);
}

/// <summary>
/// Safe NVAPI (nvapi64.dll) DRS wrapper via dynamic nvapi_QueryInterface.
/// Reads and applies NVIDIA Base Profile DRS settings cleanly across driver versions
/// without ever overwriting binary nvdrsdb*.bin files.
/// </summary>
public sealed class NvApiDrsService : INvApiDrsService
{
    public static NvApiDrsService Instance { get; } = new();
    private const uint ID_NvAPI_Initialize = 0x0150E828;
    private const uint ID_NvAPI_Unload = 0xD22BDD7E;
    private const uint ID_NvAPI_DRS_CreateSession = 0x0694D52E;
    private const uint ID_NvAPI_DRS_DestroySession = 0xDAD9CFF8;
    private const uint ID_NvAPI_DRS_LoadSettings = 0x375DBD6B;
    private const uint ID_NvAPI_DRS_SaveSettings = 0xFCBC7E14;
    private const uint ID_NvAPI_DRS_GetBaseProfile = 0xDA8466A0;
    private const uint ID_NvAPI_DRS_GetSetting = 0x73BF8338;
    private const uint ID_NvAPI_DRS_SetSetting = 0x577DD202;

    private const int NVAPI_OK = 0;
    private static readonly uint NVDRS_SETTING_VER = (uint)Marshal.SizeOf<NVDRS_SETTING_DWORD>() | (1u << 16);

    public static readonly IReadOnlyDictionary<uint, string> CuratedDrsSettings = new Dictionary<uint, string>
    {
        [0x1057EB71] = "Power management mode",
        [0x00A879CF] = "Vertical Sync",
        [0x10B9259D] = "Preferred refresh rate",
        [0x10A879CF] = "G-SYNC / VRR Application Mode",
        [0x10A879AC] = "G-SYNC / VRR Global Mode",
        [0x0005F543] = "Low Latency Mode",
        [0x10835002] = "Frame Rate Limiter V3",
        [0x1095DEF8] = "Multi-display / mixed-GPU acceleration",
        [0x20324987] = "Threaded optimization",
        [0x00A06946] = "Shader Cache Size"
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NVDRS_SETTING_DWORD
    {
        public uint version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 2048)]
        public string settingName;
        public uint settingId;
        public uint settingType;
        public uint settingLocation;
        public uint isCurrentPredefined;
        public uint isPredefinedValid;
        public uint predefinedDwordValue;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4096)]
        public byte[] predefinedPadding;
        public uint currentDwordValue;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4096)]
        public byte[] currentPadding;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr QueryInterfaceDel(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SimpleApiDel();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CreateSessionDel(out IntPtr hSession);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SessionOpDel(IntPtr hSession);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetBaseProfileDel(IntPtr hSession, out IntPtr hProfile);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetSettingDel(IntPtr hSession, IntPtr hProfile, uint settingId, ref NVDRS_SETTING_DWORD pSetting);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetSettingDel(IntPtr hSession, IntPtr hProfile, ref NVDRS_SETTING_DWORD pSetting);

    private sealed record DrsSessionContext(
        IntPtr Session,
        IntPtr BaseProfile,
        QueryInterfaceDel Query);

    public (bool Available, List<DrsSettingEntry> Settings, string StatusMessage) ReadCuratedBaseProfileSettings()
    {
        var results = new List<DrsSettingEntry>();
        var (ok, err) = ExecuteInBaseProfileSession(ctx =>
        {
            var getSetting = GetFunc<GetSettingDel>(ctx.Query, ID_NvAPI_DRS_GetSetting);
            foreach (var (settingId, friendlyName) in CuratedDrsSettings)
            {
                var setting = CreateEmptyDwordSetting(settingId);
                if (getSetting(ctx.Session, ctx.BaseProfile, settingId, ref setting) == NVAPI_OK)
                {
                    results.Add(new DrsSettingEntry
                    {
                        SettingId = settingId,
                        SettingName = string.IsNullOrWhiteSpace(setting.settingName) ? friendlyName : setting.settingName,
                        ProfileName = "Base Profile",
                        ValueType = "DWORD",
                        Value = $"0x{setting.currentDwordValue:X8}",
                        IsPredefined = setting.isCurrentPredefined != 0
                    });
                }
            }
            return (true, $"Read {results.Count} NVIDIA DRS Base Profile settings via nvapi64.dll.");
        });

        return (ok, results, err);
    }

    public (bool Success, int AppliedCount, string StatusMessage) SetPowerManagementPreferMaxPerformance(bool preferMax)
    {
        var entry = new DrsSettingEntry
        {
            SettingId = 0x1057EB71,
            SettingName = "Power management mode",
            ProfileName = "Base Profile",
            ValueType = "DWORD",
            Value = preferMax ? "0x00000001" : "0x00000005", // 0x1 = Prefer Max Performance, 0x5 = Normal
            IsPredefined = false
        };
        return ApplyBaseProfileDwordSettings([entry]);
    }

    public (bool Success, int AppliedCount, string StatusMessage) ApplyBaseProfileDwordSettings(
        IReadOnlyList<DrsSettingEntry> entries)
    {
        if (entries.Count == 0)
            return (true, 0, "No NVIDIA DRS settings to apply.");

        int applied = 0;
        var (ok, msg) = ExecuteInBaseProfileSession(ctx =>
        {
            var setSetting = GetFunc<SetSettingDel>(ctx.Query, ID_NvAPI_DRS_SetSetting);
            var saveSettings = GetFunc<SessionOpDel>(ctx.Query, ID_NvAPI_DRS_SaveSettings);

            foreach (var entry in entries.Where(e => e.ValueType.Equals("DWORD", StringComparison.OrdinalIgnoreCase)))
            {
                if (!RegistryCodec.TryParseUInt32(entry.Value, out var dwordVal))
                    continue;

                var setting = CreateEmptyDwordSetting(entry.SettingId);
                setting.currentDwordValue = dwordVal;
                if (setSetting(ctx.Session, ctx.BaseProfile, ref setting) == NVAPI_OK)
                    applied++;
            }

            if (applied > 0 && saveSettings(ctx.Session) != NVAPI_OK)
                return (false, "NvAPI_DRS_SaveSettings failed.");

            return (true, $"Applied and saved {applied} NVIDIA DRS Base Profile settings via NVAPI.");
        });

        return (ok, applied, msg);
    }

    private static (bool Success, string Message) ExecuteInBaseProfileSession(
        Func<DrsSessionContext, (bool Success, string Message)> action)
    {
        if (!NativeLibrary.TryLoad("nvapi64.dll", out var lib))
            return (false, "nvapi64.dll not present on this system.");

        IntPtr hSession = IntPtr.Zero;
        bool initialized = false;
        SimpleApiDel? unload = null;
        SessionOpDel? destroySession = null;

        try
        {
            var queryPtr = NativeLibrary.GetExport(lib, "nvapi_QueryInterface");
            var query = Marshal.GetDelegateForFunctionPointer<QueryInterfaceDel>(queryPtr);

            var init = GetFunc<SimpleApiDel>(query, ID_NvAPI_Initialize);
            unload = GetFunc<SimpleApiDel>(query, ID_NvAPI_Unload);
            var createSession = GetFunc<CreateSessionDel>(query, ID_NvAPI_DRS_CreateSession);
            destroySession = GetFunc<SessionOpDel>(query, ID_NvAPI_DRS_DestroySession);
            var loadSettings = GetFunc<SessionOpDel>(query, ID_NvAPI_DRS_LoadSettings);
            var getBase = GetFunc<GetBaseProfileDel>(query, ID_NvAPI_DRS_GetBaseProfile);

            if (init() != NVAPI_OK)
                return (false, "NvAPI_Initialize failed (no active NVIDIA driver).");
            initialized = true;
            if (createSession(out hSession) != NVAPI_OK || loadSettings(hSession) != NVAPI_OK)
                return (false, "NvAPI_DRS_LoadSettings failed.");
            if (getBase(hSession, out var hProfile) != NVAPI_OK)
                return (false, "NvAPI_DRS_GetBaseProfile failed.");

            return action(new DrsSessionContext(hSession, hProfile, query));
        }
        catch (Exception ex)
        {
            return (false, $"NVAPI DRS error: {ex.Message}");
        }
        finally
        {
            if (hSession != IntPtr.Zero && destroySession is not null)
                try { destroySession(hSession); } catch { }
            if (initialized && unload is not null)
                try { unload(); } catch { }
            NativeLibrary.Free(lib);
        }
    }

    private static NVDRS_SETTING_DWORD CreateEmptyDwordSetting(uint settingId) => new()
    {
        version = NVDRS_SETTING_VER,
        settingName = string.Empty,
        settingId = settingId,
        settingType = 0,
        predefinedPadding = new byte[4096],
        currentPadding = new byte[4096]
    };

    private static T GetFunc<T>(QueryInterfaceDel query, uint id) where T : Delegate
    {
        var ptr = query(id);
        return ptr == IntPtr.Zero
            ? throw new EntryPointNotFoundException($"NVAPI interface 0x{id:X8} not found.")
            : Marshal.GetDelegateForFunctionPointer<T>(ptr);
    }
}
