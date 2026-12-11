using System.Runtime.InteropServices;

namespace DriverTuner.Core.Applier;

/// <summary>
/// Narrow seam isolating OS system-level side effects (System Restore Point, Display Adapter restart,
/// and Watchdog countdown clock) from transactional apply/rollback logic.
/// </summary>
public interface ISystemEffects
{
    (bool Created, string Message) CreateRestorePoint(string description);
    Task<(bool Success, string Message)> RestartDisplayDeviceAsync(string deviceInstanceId, CancellationToken ct = default);
    Task DelayAsync(TimeSpan delay, CancellationToken ct = default);
}

public sealed class Win32SystemEffects : ISystemEffects
{
    public static Win32SystemEffects Instance { get; } = new();

    private const uint BEGIN_SYSTEM_CHANGE = 100;
    private const uint END_SYSTEM_CHANGE = 101;
    private const uint MODIFY_SETTINGS = 12;

    private const uint CR_SUCCESS = 0;
    private const uint CM_LOCATE_DEVNODE_NORMAL = 0;
    private const uint CM_DISABLE_UI_NOT_OK = 0x00000004;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RESTOREPOINTINFOW
    {
        public uint dwEventType;
        public uint dwRestorePtType;
        public long llSequenceNumber;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szDescription;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STATEMGRSTATUS
    {
        public uint nStatus;
        public long llSequenceNumber;
    }

    [DllImport("srclient.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SRSetRestorePointW(
        ref RESTOREPOINTINFOW pRestorePtSpec,
        out STATEMGRSTATUS pSMgrStatus);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Disable_DevNode(uint dnDevInst, uint ulFlags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Enable_DevNode(uint dnDevInst, uint ulFlags);

    public (bool Created, string Message) CreateRestorePoint(string description)
    {
        try
        {
            var info = new RESTOREPOINTINFOW
            {
                dwEventType = BEGIN_SYSTEM_CHANGE,
                dwRestorePtType = MODIFY_SETTINGS,
                llSequenceNumber = 0,
                szDescription = description.Length > 250 ? description[..250] : description
            };

            if (!SRSetRestorePointW(ref info, out var status))
                return (false, $"System Restore unavailable or disabled (status code {status.nStatus}). Registry backup is still active.");

            var endInfo = new RESTOREPOINTINFOW
            {
                dwEventType = END_SYSTEM_CHANGE,
                dwRestorePtType = MODIFY_SETTINGS,
                llSequenceNumber = status.llSequenceNumber,
                szDescription = string.Empty
            };

            SRSetRestorePointW(ref endInfo, out _);
            return (true, $"Created Windows System Restore Point #{status.llSequenceNumber}: {description}");
        }
        catch (Exception ex)
        {
            return (false, $"System Restore skipped ({ex.Message}). Registry backup is still active.");
        }
    }

    public async Task<(bool Success, string Message)> RestartDisplayDeviceAsync(string deviceInstanceId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(deviceInstanceId))
            return (false, "DeviceInstanceId is empty; manual reboot is required to reload driver settings.");

        try
        {
            var locateRes = CM_Locate_DevNodeW(out var devInst, deviceInstanceId, CM_LOCATE_DEVNODE_NORMAL);
            if (locateRes != CR_SUCCESS)
                return (false, $"CM_Locate_DevNodeW failed (code 0x{locateRes:X}).");

            var disableRes = CM_Disable_DevNode(devInst, CM_DISABLE_UI_NOT_OK);
            if (disableRes != CR_SUCCESS)
                return (false, $"CM_Disable_DevNode failed (code 0x{disableRes:X}) — ensure running as Administrator.");

            await Task.Delay(750, ct);

            var enableRes = CM_Enable_DevNode(devInst, 0);
            if (enableRes != CR_SUCCESS)
                return (false, $"CM_Enable_DevNode failed (code 0x{enableRes:X}) — device may need manual re-enable.");

            await Task.Delay(500, ct);
            return (true, $"Restarted display adapter ({deviceInstanceId}).");
        }
        catch (Exception ex)
        {
            return (false, $"Driver restart failed: {ex.Message}");
        }
    }

    public Task DelayAsync(TimeSpan delay, CancellationToken ct = default) => Task.Delay(delay, ct);
}
