using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace AeroLite.App;

/// <summary>
/// Tells when Windows switches the touchpad on or off. Windows reports the change itself, so nothing is polled.
/// </summary>
internal sealed class TouchpadWatcher
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Status";
    private const int ValueChanged = 0x4;
    private const int AnyThread = 0x10000000;

    private readonly RegistryKey? _key = Registry.CurrentUser.OpenSubKey(KeyPath);
    private readonly AutoResetEvent _changed = new(false);

    public TouchpadWatcher()
    {
        if (_key is null)
            return;

        ThreadPool.RegisterWaitForSingleObject(_changed, (_, _) => { Arm(); Changed?.Invoke(); }, null, Timeout.Infinite, false);
        Arm();
    }

    /// <summary>Raised on a thread-pool thread.</summary>
    public event Action? Changed;

    public bool? Enabled => _key?.GetValue("Enabled") is int enabled ? enabled != 0 : null;

    // A registration reports one change only, so it is renewed after each.
    private void Arm() =>
        RegNotifyChangeKeyValue(_key!.Handle, false, ValueChanged | AnyThread, _changed.SafeWaitHandle, true);

    [DllImport("advapi32.dll")]
    private static extern int RegNotifyChangeKeyValue(
        SafeRegistryHandle key,
        [MarshalAs(UnmanagedType.Bool)] bool subtree,
        int filter,
        SafeWaitHandle signal,
        [MarshalAs(UnmanagedType.Bool)] bool asynchronous);
}
