using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace AeroLite.App;

/// <summary>
/// Hears the keyboard say that its own hotkey changed the backlight. The keyboard changes the brightness
/// by itself and then sends a short report on a vendor HID collection; Windows delivers it as raw input,
/// so nothing has to be polled.
/// </summary>
internal sealed partial class KeyboardHotkeyListener
{
    // The collection Gigabyte's own programs listen on, on the keyboard with this hardware id.
    private const ushort VendorUsagePage = 0xFF02;
    private const ushort VendorUsage = 1;
    private const string KeyboardHardwareId = "VID_1044&PID_7A3F";

    // Report 04 01 <brightness> 00, or 04 09 02 <level> on some firmware.
    private const byte ReportId = 0x04;
    private const byte BrightnessReport = 0x01;
    private const byte BrightnessLevelReport = 0x09;

    private const int WmInput = 0x00FF;
    private const uint RidInput = 0x10000003;
    private const uint RidiDeviceName = 0x20000007;
    private const uint RimTypeHid = 2;
    private const uint RidevInputSink = 0x00000100;

    /// <summary>Raised on the UI thread after the keyboard reported a backlight change.</summary>
    public event Action? BacklightChanged;

    /// <summary>Raised on the UI thread for every report on the keyboard's vendor collection.</summary>
    public event Action<byte[]>? ReportReceived;

    /// <summary>Starts listening. The reports arrive at <paramref name="window"/> even while it is hidden.</summary>
    public void Attach(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).EnsureHandle();
        HwndSource.FromHwnd(handle)?.AddHook(OnMessage);

        var device = new RawInputDevice
        {
            UsagePage = VendorUsagePage,
            Usage = VendorUsage,
            Flags = RidevInputSink,
            Target = handle,
        };
        RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<RawInputDevice>());
    }

    private IntPtr OnMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmInput && ReadReport(lParam) is { } report)
        {
            ReportReceived?.Invoke(report);
            if (report.Length >= 2 && report[0] == ReportId && report[1] is BrightnessReport or BrightnessLevelReport)
                BacklightChanged?.Invoke();
        }

        return IntPtr.Zero;
    }

    /// <summary>The report bytes when the raw input came from the keyboard's vendor collection, else null.</summary>
    private static byte[]? ReadReport(IntPtr rawInput)
    {
        uint headerSize = (uint)Marshal.SizeOf<RawInputHeader>();
        uint size = 0;
        GetRawInputData(rawInput, RidInput, IntPtr.Zero, ref size, headerSize);
        if (size == 0 || size > 1024)
            return null;

        byte[] buffer = new byte[size];
        if (GetRawInputData(rawInput, RidInput, buffer, ref size, headerSize) != size)
            return null;

        RawInputHeader header = MemoryMarshal.Read<RawInputHeader>(buffer);
        if (header.Type != RimTypeHid || !IsKeyboard(header.Device))
            return null;

        // After the header: the size of one report, the number of reports, then the report bytes.
        int reportStart = (int)headerSize + 2 * sizeof(uint);
        int reportSize = (int)BitConverter.ToUInt32(buffer, (int)headerSize);
        return reportSize > 0 && buffer.Length >= reportStart + reportSize
            ? buffer.AsSpan(reportStart, reportSize).ToArray()
            : null;
    }

    private static bool IsKeyboard(IntPtr device)
    {
        uint length = 0;
        GetRawInputDeviceInfo(device, RidiDeviceName, IntPtr.Zero, ref length);
        if (length == 0 || length > 1024)
            return false;

        // The length is in characters and the name is UTF-16.
        byte[] name = new byte[length * 2];
        return GetRawInputDeviceInfo(device, RidiDeviceName, name, ref length) > 0
            && Encoding.Unicode.GetString(name).Contains(KeyboardHardwareId, StringComparison.OrdinalIgnoreCase);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Type;
        public uint Size;
        public IntPtr Device;
        public IntPtr WParam;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterRawInputDevices(
        [In] RawInputDevice[] devices, uint count, uint size);

    [LibraryImport("user32.dll")]
    private static partial uint GetRawInputData(
        IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);

    [LibraryImport("user32.dll")]
    private static partial uint GetRawInputData(
        IntPtr rawInput, uint command, [Out] byte[] data, ref uint size, uint headerSize);

    [LibraryImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
    private static partial uint GetRawInputDeviceInfo(
        IntPtr device, uint command, IntPtr data, ref uint size);

    [LibraryImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
    private static partial uint GetRawInputDeviceInfo(
        IntPtr device, uint command, [Out] byte[] data, ref uint size);
}
