using System.ComponentModel;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace AeroLite.Core;

/// <param name="HardwareId">The panel model as Windows names it, for example SDC4143.</param>
/// <param name="DeviceKey">The registry key Windows colour management knows the monitor by.</param>
/// <param name="InstanceName">The monitor's instance name in the root\wmi monitor classes.</param>
public sealed record InternalPanel(string HardwareId, string DeviceKey, string InstanceName);

/// <summary>
/// The laptop's own screen: its colour profile in Windows colour management and its brightness.
/// These are Windows settings for the current user; nothing here talks to the firmware.
/// </summary>
public static class WindowsDisplay
{
    // WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER, CPT_ICC, CPST_PERCEPTUAL and the class id 'mntr'.
    private const int CurrentUser = 1;
    private const int IccProfile = 0;
    private const int DefaultSubType = 0;
    private const uint MonitorClass = 0x6D6E7472;

    // D3DKMDT_VIDEO_OUTPUT_TECHNOLOGY values of built-in panels.
    private const uint Lvds = 6;
    private const uint EmbeddedDisplayPort = 11;
    private const uint InternalConnection = 0x80000000;

    public static string ColorFolder { get; } =
        Path.Combine(Environment.SystemDirectory, "spool", "drivers", "color");

    /// <summary>The built-in panel, or null while it is off (lid closed) or cannot be identified.</summary>
    public static InternalPanel? FindInternalPanel()
    {
        string? instanceName = null;
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\wmi", "SELECT InstanceName, VideoOutputTechnology FROM WmiMonitorConnectionParams");
            foreach (ManagementBaseObject monitor in searcher.Get())
            {
                using (monitor)
                {
                    if ((uint)monitor["VideoOutputTechnology"] is Lvds or EmbeddedDisplayPort or InternalConnection)
                        instanceName = (string)monitor["InstanceName"];
                }
            }
        }
        catch (ManagementException)
        {
            return null;
        }

        // The instance name looks like DISPLAY\SDC4143\4&b667a7&0&UID8388688_0.
        string[] parts = instanceName?.Split('\\') ?? [];
        if (parts.Length < 2)
            return null;

        string hardwareId = parts[1];
        for (uint adapterIndex = 0; ; adapterIndex++)
        {
            DisplayDevice adapter = DisplayDevice.Create();
            if (!EnumDisplayDevices(null, adapterIndex, ref adapter, 0))
                return null;

            for (uint monitorIndex = 0; ; monitorIndex++)
            {
                DisplayDevice monitor = DisplayDevice.Create();
                if (!EnumDisplayDevices(adapter.DeviceName, monitorIndex, ref monitor, 0))
                    break;

                // The id looks like MONITOR\SDC4143\{class guid}\0001.
                if (monitor.DeviceId.Contains($@"\{hardwareId}\", StringComparison.OrdinalIgnoreCase))
                    return new InternalPanel(hardwareId, monitor.DeviceKey, instanceName!);
            }
        }
    }

    /// <summary>File name of the panel's default colour profile for the current user, or null.</summary>
    public static string? GetDefaultProfile(InternalPanel panel)
    {
        if (!WcsGetDefaultColorProfileSize(CurrentUser, panel.DeviceKey, IccProfile, DefaultSubType, 0, out uint bytes)
            || bytes == 0)
        {
            return null;
        }

        var name = new StringBuilder((int)bytes / sizeof(char) + 1);
        return WcsGetDefaultColorProfile(CurrentUser, panel.DeviceKey, IccProfile, DefaultSubType, 0, bytes, name)
            ? name.ToString()
            : null;
    }

    /// <summary>Makes a profile from <see cref="ColorFolder"/> the panel's default for the current user.</summary>
    public static void SetDefaultProfile(InternalPanel panel, string profileFileName)
    {
        // Without this Windows ignores the per-user list and uses the system-wide one.
        if (!WcsGetUsePerUserProfiles(panel.DeviceKey, MonitorClass, out bool perUser) || !perUser)
            WcsSetUsePerUserProfiles(panel.DeviceKey, MonitorClass, true);

        // Fails harmlessly when the profile is already in the panel's list.
        WcsAssociateColorProfileWithDevice(CurrentUser, profileFileName, panel.DeviceKey);
        if (!WcsSetDefaultColorProfile(CurrentUser, panel.DeviceKey, IccProfile, DefaultSubType, 0, profileFileName))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Windows did not accept {profileFileName} as the screen's colour profile.");

        // The calibration curves inside a profile are only loaded while this Windows setting is on.
        if (WcsGetCalibrationManagementState(out bool calibrationLoaded) && !calibrationLoaded)
            WcsSetCalibrationManagementState(true);
    }

    /// <summary>Copies a profile file into <see cref="ColorFolder"/>. Needs administrator rights.</summary>
    public static void InstallProfile(string profilePath)
    {
        if (!InstallColorProfile(null, profilePath))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Windows could not install the colour profile {profilePath}.");
    }

    /// <summary>The panel's brightness in percent, or null when Windows cannot report it.</summary>
    public static int? ReadBrightness(InternalPanel panel)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\wmi", "SELECT InstanceName, CurrentBrightness FROM WmiMonitorBrightness");
            foreach (ManagementBaseObject monitor in searcher.Get())
            {
                using (monitor)
                {
                    if (IsPanel(monitor, panel))
                        return (byte)monitor["CurrentBrightness"];
                }
            }
        }
        catch (ManagementException)
        {
        }

        return null;
    }

    public static void SetBrightness(InternalPanel panel, int percent)
    {
        using var searcher = new ManagementObjectSearcher(
            @"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods");
        foreach (ManagementBaseObject found in searcher.Get())
        {
            using var monitor = (ManagementObject)found;
            if (IsPanel(monitor, panel))
            {
                const uint timeoutSeconds = 1;
                monitor.InvokeMethod("WmiSetBrightness", [timeoutSeconds, (byte)Math.Clamp(percent, 0, 100)]);
                return;
            }
        }

        throw new InvalidOperationException("Windows offers no brightness control for the laptop screen.");
    }

    private static bool IsPanel(ManagementBaseObject monitor, InternalPanel panel) =>
        string.Equals((string)monitor["InstanceName"], panel.InstanceName, StringComparison.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;

        public static DisplayDevice Create() => new() { Size = Marshal.SizeOf<DisplayDevice>() };
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice info, uint flags);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WcsAssociateColorProfileWithDevice(int scope, string profile, string device);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WcsSetDefaultColorProfile(
        int scope, string device, int profileType, int subType, uint profileId, string profile);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WcsGetDefaultColorProfileSize(
        int scope, string device, int profileType, int subType, uint profileId, out uint bytes);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WcsGetDefaultColorProfile(
        int scope, string device, int profileType, int subType, uint profileId, uint bytes, StringBuilder profile);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    private static extern bool WcsGetUsePerUserProfiles(string device, uint deviceClass, out bool usePerUserProfiles);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    private static extern bool WcsSetUsePerUserProfiles(string device, uint deviceClass, bool usePerUserProfiles);

    [DllImport("mscms.dll")]
    private static extern bool WcsGetCalibrationManagementState(out bool enabled);

    [DllImport("mscms.dll")]
    private static extern bool WcsSetCalibrationManagementState(bool enabled);

    [DllImport("mscms.dll", EntryPoint = "InstallColorProfileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool InstallColorProfile(string? machine, string profilePath);
}
