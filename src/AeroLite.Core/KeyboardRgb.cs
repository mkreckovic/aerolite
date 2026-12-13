using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AeroLite.Core;

public enum KeyboardEffectType
{
    Static = 1,
    Breathing = 2,
    Wave = 3,
    FadeOnKeyPress = 4,
    Marquee = 5,
    Ripple = 6,
    FlashOnKeyPress = 7,
    Neon = 8,
    RainbowMarquee = 9,
    Raindrop = 10,
    CircleMarquee = 11,
    Hedge = 12,
    Rotate = 13,
    Custom0 = 51,
    Custom1 = 52,
    Custom2 = 53,
    Custom3 = 54,
    Custom4 = 55,
}

public readonly record struct KeyboardEffect(int Type, int Speed, int Brightness, int Color, int Direction)
{
    /// <summary>The custom image slot this effect shows, or null for a built-in effect.</summary>
    public int? CustomSlot => Type is >= (int)KeyboardEffectType.Custom0 and <= (int)KeyboardEffectType.Custom4
        ? Type - (int)KeyboardEffectType.Custom0
        : null;
}

/// <summary>
/// Access to the keyboard's ITE 829x lighting controller (USB 1044:7A3F, usage page FF01).
/// Only four read commands, SetEffect and SetImage can be sent; the controller also has commands that remap keys.
/// </summary>
public sealed class KeyboardRgb : IDisposable
{
    public const int ImageSlotCount = 5;
    public const int ImageSize = 512;
    public const int MaxBrightness = 50;
    public const int MinSpeed = 1;
    public const int MaxSpeed = 10;
    public const int MaxColor = 8;
    public const string VerifiedFirmwareVersion = "11.3.0";

    private const byte SetEffectCommand = 0x08;
    private const byte SetImageCommand = 0x12;

    private const string HardwareIdFragment = "vid_1044&pid_7a3f";
    private const ushort LightingUsagePage = 0xFF01;
    private const ushort LightingUsage = 1;
    private const int FeatureReportLength = 9;
    private const int DataReportLength = 65;
    private const int ImageChunkCount = 8;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(50);

    // A slot read 12 seconds after a write returned the new image; a read within a second did not.
    private static readonly TimeSpan StoreDelay = TimeSpan.FromSeconds(15);

    private readonly SafeFileHandle _handle;
    private readonly FileStream _stream;
    private readonly Lock _gate = new();
    private int? _displayedSlot;
    private DateTime _imageStoredAt = DateTime.MinValue;

    private KeyboardRgb(SafeFileHandle handle)
    {
        _handle = handle;
        _stream = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 0, isAsync: true);
    }

    private enum ReadCommand : byte
    {
        GetFirmwareVersion = 0x80,
        GetEffect = 0x88,
        GetImage = 0x92,
        GetKeyMatrix = 0x8D,
    }

    public static KeyboardRgb Open(DeviceIdentity identity)
    {
        if (!identity.IsTargetModel)
            throw new UnsupportedDeviceException(identity, "Unsupported device");

        EnsureNoOtherController();

        foreach (string path in HidInterfacePaths())
        {
            if (!path.Contains(HardwareIdFragment, StringComparison.OrdinalIgnoreCase) || !IsLightingInterface(path))
                continue;

            SafeFileHandle handle = CreateFileW(
                path, GenericRead | GenericWrite, FileShareRead | FileShareWrite, 0, OpenExisting, FileFlagOverlapped, 0);
            if (handle.IsInvalid)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return new KeyboardRgb(handle);
        }

        throw new InvalidOperationException("The keyboard lighting interface was not found.");
    }

    public string ReadFirmwareVersion()
    {
        byte[] response = Exchange(ReadCommand.GetFirmwareVersion);
        return response[3] >= 10
            ? $"{response[2]}.{response[3] / 10}.{response[3] % 10}"
            : $"{response[2]}.{response[3]}";
    }

    public KeyboardEffect ReadEffect()
    {
        byte[] response = Exchange(ReadCommand.GetEffect);
        return new KeyboardEffect(response[3], response[4], response[5], response[6], response[7]);
    }

    /// <summary>
    /// Selects an effect. Direction is not changed. The result is read back;
    /// on a mismatch the previous effect is written again.
    /// </summary>
    public KeyboardEffect SetEffect(KeyboardEffectType type, int brightness, int color, int speed)
    {
        if (!Enum.IsDefined(type))
            throw new ArgumentOutOfRangeException(nameof(type), type, null);
        ArgumentOutOfRangeException.ThrowIfNegative(brightness);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(brightness, MaxBrightness);
        ArgumentOutOfRangeException.ThrowIfNegative(color);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(color, MaxColor);
        ArgumentOutOfRangeException.ThrowIfLessThan(speed, MinSpeed);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(speed, MaxSpeed);
        EnsureNoOtherController();

        lock (_gate)
        {
            EnsureVerifiedFirmware();
            KeyboardEffect previous = ReadEffect();
            var target = new KeyboardEffect((int)type, speed, brightness, color, previous.Direction);

            // A custom effect shows whichever image was read or written last, not the slot in its number.
            if (target.CustomSlot is { } slot && _displayedSlot != slot)
                ReadImage(slot);

            WriteEffect(target);
            KeyboardEffect actual = ReadEffect();
            if (actual == target)
                return actual;

            WriteEffect(previous);
            throw new InvalidOperationException($"Readback mismatch: wrote {target}, keyboard reports {actual}.");
        }
    }

    /// <summary>Reads one custom image: 128 entries of a zero byte, red, green, blue.</summary>
    /// <remarks>Reading a slot also makes it the image that custom effects display.</remarks>
    public byte[] ReadImage(int slot)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, ImageSlotCount);
        return ReadBlock(ReadCommand.GetImage, (byte)slot);
    }

    /// <summary>
    /// Sends a custom image for a slot and selects that slot's custom effect, which is what makes the
    /// keyboard take the image. Reading the slot straight after sending, before the effect is selected,
    /// returned the old contents, so the image itself is not read back here.
    /// </summary>
    public KeyboardEffect WriteImage(int slot, ReadOnlySpan<byte> image, int brightness)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, ImageSlotCount);
        ArgumentOutOfRangeException.ThrowIfNegative(brightness);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(brightness, MaxBrightness);
        if (image.Length != ImageSize)
            throw new ArgumentException($"An image is {ImageSize} bytes.", nameof(image));
        for (int entry = 0; entry < ImageSize; entry += 4)
        {
            if (image[entry] != 0)
                throw new ArgumentException("The first byte of every image entry must be zero.", nameof(image));
        }

        EnsureNoOtherController();
        byte[] target = image.ToArray();

        lock (_gate)
        {
            EnsureVerifiedFirmware();
            KeyboardEffect previous = ReadEffect();
            var effect = new KeyboardEffect(
                (int)KeyboardEffectType.Custom0 + slot,
                Math.Clamp(previous.Speed, MinSpeed, MaxSpeed),
                brightness,
                previous.Color,
                previous.Direction);

            SendImage(slot, target);
            WriteEffect(effect);

            KeyboardEffect actual = ReadEffect();
            if (actual != effect)
                throw new InvalidOperationException($"Readback mismatch: wrote {effect}, keyboard reports {actual}.");
            return actual;
        }
    }
    /// <summary>
    /// Reads the key matrix: 128 entries of four bytes, the third being the HID usage of the key at that
    /// position. Image entries use the same positions, so this tells which key each image entry colours.
    /// </summary>
    public byte[] ReadKeyMatrix() => ReadBlock(ReadCommand.GetKeyMatrix, 0);

    private byte[] ReadBlock(ReadCommand command, byte argument)
    {
        lock (_gate)
        {
            // Reading while the keyboard is still storing a new image discards that image.
            TimeSpan untilStored = _imageStoredAt - DateTime.UtcNow;
            if (untilStored > TimeSpan.Zero)
                Thread.Sleep(untilStored);

            Exchange(command, argument, ImageChunkCount);
            _displayedSlot = command == ReadCommand.GetImage ? argument : null;

            byte[] block = new byte[ImageSize];
            byte[] report = new byte[DataReportLength];
            for (int chunk = 0; chunk < ImageChunkCount; chunk++)
            {
                using var timeout = new CancellationTokenSource(ReadTimeout);
                int read = _stream.ReadAsync(report, timeout.Token).AsTask().GetAwaiter().GetResult();
                if (read != DataReportLength)
                    throw new IOException($"Chunk {chunk} was {read} bytes instead of {DataReportLength}.");
                report.AsSpan(1).CopyTo(block.AsSpan(chunk * (DataReportLength - 1)));
            }

            return block;
        }
    }

    public void Dispose()
    {
        _stream.Dispose();
        _handle.Dispose();
    }

    // Another program talking to the controller at the same time would interleave with these exchanges.
    private static void EnsureNoOtherController()
    {
        foreach (string name in new[] { "FusionStation", "ControlCenter" })
        {
            Process[] running = Process.GetProcessesByName(name);
            foreach (Process process in running)
                process.Dispose();
            if (running.Length > 0)
                throw new InvalidOperationException($"{name}.exe is running. Close it to control the keyboard lighting.");
        }
    }

    private void EnsureVerifiedFirmware()
    {
        string firmware = ReadFirmwareVersion();
        if (firmware != VerifiedFirmwareVersion)
            throw new InvalidOperationException($"Keyboard firmware {firmware} is not verified for writes.");
    }

    private void SendImage(int slot, byte[] image)
    {
        byte[] request = new byte[FeatureReportLength];
        request[1] = SetImageCommand;
        request[3] = (byte)slot;
        request[4] = ImageChunkCount;
        Send(request);
        _displayedSlot = slot;
        _imageStoredAt = DateTime.UtcNow + StoreDelay;

        byte[] report = new byte[DataReportLength];
        for (int chunk = 0; chunk < ImageChunkCount; chunk++)
        {
            image.AsSpan(chunk * (DataReportLength - 1), DataReportLength - 1).CopyTo(report.AsSpan(1));
            using var timeout = new CancellationTokenSource(ReadTimeout);
            _stream.WriteAsync(report, timeout.Token).AsTask().GetAwaiter().GetResult();
        }

        Thread.Sleep(SettleDelay);
    }

    private void WriteEffect(KeyboardEffect effect)
    {
        byte[] request = new byte[FeatureReportLength];
        request[1] = SetEffectCommand;
        request[3] = checked((byte)effect.Type);
        request[4] = checked((byte)effect.Speed);
        request[5] = checked((byte)effect.Brightness);
        request[6] = checked((byte)effect.Color);
        request[7] = checked((byte)effect.Direction);
        Send(request);
        Thread.Sleep(SettleDelay);
    }

    private void Send(byte[] request)
    {
        request[8] = (byte)(0xFF - request.Take(8).Sum(value => value));
        if (!HidD_SetFeature(_handle, request, request.Length))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private byte[] Exchange(ReadCommand command, byte argument3 = 0, byte argument4 = 0)
    {
        byte[] request = new byte[FeatureReportLength];
        request[1] = (byte)command;
        request[3] = argument3;
        request[4] = argument4;

        lock (_gate)
        {
            Send(request);

            byte[] response = new byte[FeatureReportLength];
            if (!HidD_GetFeature(_handle, response, response.Length))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return response;
        }
    }

    private static bool IsLightingInterface(string path)
    {
        // Opened without access rights: enough to read capability metadata, and no report can be sent.
        using SafeFileHandle handle = CreateFileW(path, 0, FileShareRead | FileShareWrite, 0, OpenExisting, 0, 0);
        if (handle.IsInvalid || !HidD_GetPreparsedData(handle, out nint preparsedData))
            return false;

        try
        {
            return HidP_GetCaps(preparsedData, out HidCapabilities capabilities) == HidpStatusSuccess
                && capabilities.UsagePage == LightingUsagePage
                && capabilities.Usage == LightingUsage
                && capabilities.FeatureReportByteLength == FeatureReportLength
                && capabilities.InputReportByteLength == DataReportLength;
        }
        finally
        {
            HidD_FreePreparsedData(preparsedData);
        }
    }

    private static string[] HidInterfacePaths()
    {
        HidD_GetHidGuid(out Guid hidGuid);
        if (CM_Get_Device_Interface_List_SizeW(out uint length, in hidGuid, null, 0) != 0 || length <= 1)
            return [];

        char[] buffer = new char[length];
        if (CM_Get_Device_Interface_ListW(in hidGuid, null, buffer, length, 0) != 0)
            return [];

        return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 1;
    private const uint FileShareWrite = 2;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;
    private const int HidpStatusSuccess = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    private struct HidCapabilities
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)]
        public ushort[] Remaining;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName, uint access, uint share, nint securityAttributes, uint disposition, uint flags, nint template);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, in Guid interfaceClass, string? deviceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_Interface_ListW(
        in Guid interfaceClass, string? deviceId, [Out] char[] buffer, uint length, uint flags);

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out nint preparsedData);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(nint preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(nint preparsedData, out HidCapabilities capabilities);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_SetFeature(SafeFileHandle device, byte[] buffer, int length);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetFeature(SafeFileHandle device, [In, Out] byte[] buffer, int length);
}
