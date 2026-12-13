# Architecture

## Stack

- C# on .NET 10 (`net10.0-windows`), WPF with [WPF-UI](https://github.com/lepoco/wpfui) for the Windows 11 look and [H.NotifyIcon](https://github.com/HavenDV/H.NotifyIcon) for the tray icon.
- Firmware access through the `GB_WMIACPI_Get` and `GB_WMIACPI_Set` WMI classes (`System.Management`); see [hardware.md](hardware.md).
- Keyboard lighting through HID feature and output reports on the keyboard's lighting interface; see [keyboard.md](keyboard.md).
- Everything else through documented Windows APIs: battery, power plans, colour management, display brightness, Wi-Fi radio, raw input, Task Scheduler.
- No kernel driver, no direct embedded-controller access, no service.

Why not the alternatives:

- **Rust with Tauri** would have needed an elevated WebView2 and three toolchains.
- **WinUI 3** has the Windows 11 look and smooth scrolling built in. It has a heavier deployment, and it has no simple way to make the transparent window that the on-screen note uses. Neither WinUI 3 nor WPF has a tray icon of its own.
- **AeroCtl** as it is would have written a fan profile at start, and it offers software fan control.

## Projects

| Project | Role |
| --- | --- |
| `AeroLite.Core` | Device identity check (`DeviceIdentity`), the firmware bridge (`GigabyteWmi`, the only code that touches `GB_WMIACPI_*`), keyboard lighting (`KeyboardRgb`, `KeyboardLayout`, `KeyboardColor`) and the Windows helpers (`WindowsPower`, `WindowsDisplay`, `WindowsWifi`). |
| `AeroLite.Cli` | `aerolite.exe`, a diagnostic tool: identity, one-off reads with timing, a timed monitoring run that measures how long the calls take, and the firmware and keyboard settings. |
| `AeroLite.App` | `AeroLite.exe`, the tray app. One main window with five tabs, a theme editor window and the on-screen note. |

## Safety rules in code

- **Allowlist:** callers pass a `GigabyteGetter` value, never a method name, so a getter that is not in the enum cannot be called. Setters are private to `GigabyteWmi` and reachable only through typed operations with validated ranges, such as `SetChargeLimit` or `SetFanProfile`.
- **Model gate:** `GigabyteWmi` and `KeyboardRgb` refuse any device that is not GIGABYTE / AERO 15 XD / P75XD. Firmware writes also require BIOS FE08 (`DeviceIdentity.IsVerifiedFirmware`).
- **One caller at a time:** every firmware call goes through one lock, so calls never overlap.
- **Readback:** each write is followed by a read. On a mismatch or an error the previous values are written again.
- **Ownership:** firmware writes are refused while `ControlCenter.exe` runs (`ControlCenterRunningException`), and the keyboard is not touched while `FusionStation.exe` or `ControlCenter.exe` runs. The Settings tab can keep each Gigabyte program closed while AeroLite runs; nothing is uninstalled, and no autostart entry or service setting is changed.
- **Fans:** only the firmware's own profiles, plus full speed. A crash while at full speed leaves the laptop with more cooling than needed, never less. See [hardware.md](hardware.md), "Excluded".

## Runtime

- Firmware calls take 5–10 ms, sometimes up to 230 ms. They run on thread-pool threads, never on the UI thread.
- **No background polling.** Sensors are read every 2 seconds only while the window is visible, and a read is skipped while the previous one is still running. The tray tooltip reads once when the pointer is over the icon, at most every 5 seconds. Nothing asks the NVIDIA driver anything, because that would wake a sleeping graphics card.
- **Settings** are in `%AppData%\AeroLite\settings.json`: charge limit, fan profile, Dynamic Boost, keyboard lighting and theme, display profile, the Gigabyte switches, and the optional fan profile and power plan per power source.
- **Reconcile:** at start, 10 seconds after resume, 3 seconds after a power source change, and whenever the window is shown, the app reads the firmware settings and writes back any saved one that differs. The delays exist because reads right after waking return zeros. The triggers are Windows events.
- **Max fans** is not saved. After a restart or sleep, or when the firmware is found at full speed without it having been asked for in the running session, the saved profile is written.
- **Control Center take-over:** when Control Center is stopped from the Settings tab, or found gone, the saved settings are written again, because Control Center resets the charge limit and the colour profile at its start. Turning the switch back on starts Control Center through its own service (see [hardware.md](hardware.md)).
- **Keyboard:** `KeyboardRgb` tracks which slot the keyboard shows and waits 15 seconds after an image write before reading any slot. The app listens for the backlight hotkey report and reads the lighting again when it arrives.
- **Themes:** the user's themes are JSON files in `%AppData%\AeroLite\themes`. The built-in themes are defined in `BuiltInThemes` and can only be copied. Choosing a theme in the gallery only shows its picture. The keyboard's memory is written on "Apply" on the Keyboard tab, when a theme is chosen in the tray menu, on "Use on keyboard" in the editor, or when the theme shown by the keyboard is saved. The write always goes to slot 1. The editor works on a draft that changes the file only on Save.
- **Theme or effect:** the Keyboard tab shows either the gallery or the settings of the built-in effects. Switching between them selects the theme in slot 1 or the effect used last, and does not write the memory. With no theme in the slot, the gallery opens and the running effect stays.
- **Display profile:** the chosen profile is put back at start, when the window is shown, and 3 seconds after Windows reports a display change. A copy of the factory profile is kept in `%AppData%\AeroLite\display` and installed again if it disappears from Windows' colour folder.
- **Fn keys:** raw input on the keyboard's vendor collection (`KeyboardHotkeyListener`, `FnKeyHandler`). A key is handled only while the Gigabyte program that would handle it is not running. The touchpad state comes from a registry change notification (`TouchpadWatcher`).
- **Memory:** the working set is released when the window is hidden. About 250 MB working set with the window open; in the tray 10–80 MB working set and about 110 MB private.
- Unhandled errors are written to `%LocalAppData%\AeroLite\crash.log`.

## Privileges and installation

- The app manifest requests administrator rights, because the firmware rejects other callers.
- "Start with Windows" is a Task Scheduler task (`AeroLite`, logon trigger, highest privileges), which starts the app in the tray without a UAC prompt. It runs whatever file is at the recorded path as administrator, so it is offered only by a copy in Program Files (`AppInfo.IsInProgramFiles`), where other programs cannot replace the file.
- The setup program (Inno Setup, `installer/AeroLite.iss`) installs a self-contained build in `C:\Program Files\AeroLite`. It checks the model and warns when the firmware's WMI class is missing. Two app arguments exist for it: `--exit` asks the running copy to exit and waits for it, and `--enable-startup` creates the startup task.
- The keycaps are printed in Agency FB, a Font Bureau font that comes with Microsoft Office and may not be redistributed. The keyboard picture uses it when Windows has it (`KeyboardPictureView.LegendFont`), and otherwise the bundled Khand SemiBold.
