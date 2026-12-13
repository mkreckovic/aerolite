using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using AeroLite.Core;
using Wpf.Ui.Controls;

namespace AeroLite.App;

/// <summary>
/// Does the work of the Fn keys that Gigabyte's programs handle, for as long as those programs are not
/// running. The codes were read from the keyboard on the target laptop, 2026-12-13:
/// report 04 00 00 &lt;code&gt;. Volume, sleep, projection, airplane mode and the touchpad key are
/// handled by Windows or the keyboard itself. Fn+F12 (code 0x88) is left without a function.
/// </summary>
internal sealed class FnKeyHandler
{
    private const byte ReportId = 0x04;
    private const byte Wifi = 0x7C;
    private const byte ScreenDimmer = 0x7D;
    private const byte ScreenBrighter = 0x7E;
    private const byte Lock = 0x80;
    private const byte Touchpad = 0x81;
    private const byte Fan = 0x84;

    private const int BrightnessStep = 10;
    private static readonly TimeSpan TouchpadWindow = TimeSpan.FromMilliseconds(700);

    private readonly MainViewModel _viewModel;
    private readonly OsdWindow _osd;
    private readonly TouchpadWatcher _touchpad = new();
    private long? _touchpadKeyAt;
    private long? _touchpadChangeAt;

    public FnKeyHandler(MainViewModel viewModel, OsdWindow osd)
    {
        _viewModel = viewModel;
        _osd = osd;
        _touchpad.Changed += () => osd.Dispatcher.BeginInvoke(OnTouchpadChanged);
    }

    public void OnReport(byte[] report)
    {
        if (report.Length < 4 || report[0] != ReportId || report[1] != 0 || report[2] != 0)
            return;

        switch (report[3])
        {
            case ScreenDimmer when !GigabyteHandlesScreenKeys:
                _ = StepBrightnessAsync(-BrightnessStep);
                break;
            case ScreenBrighter when !GigabyteHandlesScreenKeys:
                _ = StepBrightnessAsync(BrightnessStep);
                break;
            case Wifi when !ControlCenterRuns:
                _ = ToggleWifiAsync();
                break;
            case Lock when !ControlCenterRuns:
                LockWorkStation();
                break;
            case Fan when !ControlCenterRuns:
                if (_viewModel.ToggleMaxFans() is { } state)
                    _osd.Show(SymbolRegular.WeatherSnowflake24, state);
                break;
            case Touchpad when !GigabyteHandlesScreenKeys:
                OnTouchpadKey();
                break;
        }
    }

    private static bool GigabyteHandlesScreenKeys => GigabyteSoftware.IsProgramRunning(GigabyteComponent.Hotkeys);

    private static bool ControlCenterRuns => GigabyteSoftware.IsProgramRunning(GigabyteComponent.ControlCenter);

    private async Task StepBrightnessAsync(int change)
    {
        if (await _viewModel.Display.StepBrightnessAsync(change) is { } percent)
            _osd.Show(SymbolRegular.BrightnessHigh24, "Brightness", percent);
    }

    private async Task ToggleWifiAsync()
    {
        try
        {
            if (await Task.Run(WindowsWifi.ToggleRadio) is { } on)
                _osd.Show(on ? SymbolRegular.Wifi124 : SymbolRegular.WifiOff24, on ? "Wi-Fi on" : "Wi-Fi off");
        }
        catch (Win32Exception ex)
        {
            _osd.Show(SymbolRegular.WifiOff24, $"Wi-Fi: {ex.Message}");
        }
    }

    // The keyboard switches the touchpad itself; this only says which way it went. The key report and
    // Windows' own change arrive in either order, so the note waits for whichever comes second.
    private void OnTouchpadKey()
    {
        if (IsRecent(_touchpadChangeAt))
            ShowTouchpadState();
        else
            _touchpadKeyAt = Stopwatch.GetTimestamp();
    }

    private void OnTouchpadChanged()
    {
        if (IsRecent(_touchpadKeyAt))
            ShowTouchpadState();
        else
            _touchpadChangeAt = Stopwatch.GetTimestamp();
    }

    private static bool IsRecent(long? timestamp) =>
        timestamp is { } at && Stopwatch.GetElapsedTime(at) < TouchpadWindow;

    private void ShowTouchpadState()
    {
        _touchpadKeyAt = _touchpadChangeAt = null;
        if (_touchpad.Enabled is { } enabled)
            _osd.Show(SymbolRegular.Tablet24, enabled ? "Touchpad on" : "Touchpad off");
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();
}
