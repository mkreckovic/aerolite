using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace AeroLite.App;

/// <summary>
/// Loads the tray icon at the size the taskbar draws it. The tray library's own loading divides that size by
/// the display scale and picks the 16-pixel image, which the taskbar then stretches into a blur.
/// </summary>
internal static class TrayIconImage
{
    private const int SmallIconWidth = 49;
    private static readonly Uri IconUri = new("pack://application:,,,/Assets/aerolite.ico");

    public static Icon Load()
    {
        int size = GetSystemMetricsForDpi(SmallIconWidth, TaskbarDpi());
        using Stream stream = Application.GetResourceStream(IconUri)!.Stream;
        return new Icon(stream, size, size);
    }

    private static uint TaskbarDpi()
    {
        IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
        uint dpi = taskbar == IntPtr.Zero ? 0 : GetDpiForWindow(taskbar);
        return dpi == 0 ? GetDpiForSystem() : dpi;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);
}
