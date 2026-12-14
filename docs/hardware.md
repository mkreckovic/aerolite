# Hardware

Findings on the GIGABYTE AERO 15 XD (P75XD), BIOS FE08, EC 3.6, i7-11800H with RTX 3070 Laptop GPU. "Verified" means tried on that laptop and read back; anything else is marked as taken from other projects or from Control Center.

## Firmware interface

- WMI classes in `root\WMI`: `GB_WMIACPI_Get`, `GB_WMIACPI_Set`, `GB_WMIACPI_Event`, `GB_WMIACPI_Data`. Methods are called by name. `Get` lists about 75 methods and `Set` about 70; some listed methods are not implemented by this firmware and return "Invalid object".
- Every call needs administrator rights; even listing the instances without them returns "Access denied".
- The classes are described by `acpimof.dll`, registered as `HKLM\SYSTEM\CurrentControlSet\Services\WmiAcpi\MofImagePath` = `\SystemRoot\SysWOW64\acpimof.dll`. Control Center's installer puts it there. The driver itself is Microsoft's `wmiacpi.sys`. AeroLite does not ship the file, so Control Center has to stay installed. Whether the file survives an uninstall of Control Center is not known.
- The interface works with Control Center closed.
- Calls typically take 5–10 ms, at times 30–230 ms. Reads right after waking from sleep return zeros for a while.

## Reads

| Value | Method | Notes |
| --- | --- | --- |
| CPU temperature | `getCpuTemp` | °C |
| GPU temperature | `getGpuTemp1` | °C. 0 while the graphics card is powered down. `getGpuTemp2` always returns 0. |
| Fan speeds | `getRpm1`, `getRpm2` | The two bytes are swapped: raw 15115 is 2875 RPM. |
| Fan mode flags | `GetAutoFanStatus`, `GetStepFanStatus`, `GetFixedFanStatus`, `GetNvThermalTarget` | Tell the profile apart; see below. |
| Charge limit | `GetChargePolicy`, `GetChargeStop` | Policy 0 = charge to full, 4 = stop at `ChargeStop`. |
| Battery cycles | `getBattCyc1` | `getBattCyc` and Windows' battery API return 0. |
| Dynamic Boost | `GetDynamicBoostStatus` | **Inverted:** 0 while on, 1 while off. |
| Fan duty | `GetFanPWMStatus` | Stays at 57 whatever the fans do. Not used. |
| Battery health | `GetBatteryHealth` | Returns 1; meaning unknown. Not used. |
| Not implemented | `GetNvPowerConfig`, `GetFanHealth` | "Invalid object". |

Battery level, charger state, capacity and charge rate come from Windows. Windows reports the design and full-charge capacity as the same value (99013 mWh), so a health value would always be 100 %. The app shows none.

## Writes

All verified on the laptop with readback.

| Setting | Sequence | Notes |
| --- | --- | --- |
| Charge limit | `SetChargeStop(60–100)`, then `SetChargePolicy(4)`; off with `SetChargePolicy(0)` | Charging stops at the limit. **Forgotten during sleep:** afterwards the firmware reports policy 0 and stop 97 again, so AeroLite writes it back. |
| Fan profile Normal | `SetFixedFanStatus(0)`, `SetStepFanStatus(0)`, `SetAutoFanStatus(0)`, `SetNvThermalTarget(0)` | All flags 0. |
| Fan profile Quiet | As Normal, then `SetNvThermalTarget(1)` | |
| Fan profile Gaming | As Normal, then `SetAutoFanStatus(1)` | |
| Full fan speed | `SetNvThermalTarget(0)`, `SetAutoFanStatus(0)`, `SetCurrentFanStep(0)`, `SetStepFanStatus(1)`, `SetFixedFanStatus(1)`, `SetFixedFanSpeed(229)`, `SetGPUFanDuty(229)` | The sequence of Control Center's fan hotkey. About 5300 RPM on both fans within 4 seconds; back to about 2100 RPM within 4 seconds of writing Normal. Flags read auto 0, step 1, fixed 1. |
| Dynamic Boost | `SetDynamicBoostStatus(1)` on, `(0)` off | Off pins the graphics card's enforced power limit at exactly 80 W (`nvidia-smi`); on lets it move, seen between 65 and 95 W (maximum 105 W). The choice stays after Control Center is closed. |

At light load the profiles are hard to tell apart: Normal and Gaming both ran at about 2600–2850 RPM, Quiet at about 2100 RPM. Whether the firmware keeps a profile, full speed or Dynamic Boost across a restart has not been tested; AeroLite writes its saved values anyway.

## Excluded

| What | Why |
| --- | --- |
| Custom fan curves, a fixed speed below maximum, software fan control, `SetDeepFan`, `SetFanSpeed`, `TurnOffFan` | If the app hung or crashed, the fans would stay in a manual state with too little cooling. |
| `SetNvPowerConfig`, Gigabyte's "AI" modes, Intel XTU, overclocking | Not needed. |
| Every other `GB_WMIACPI_Set` method | Not needed, and not tested. |

## Fn keys

The keys arrive on the keyboard's vendor HID collection (usage page `FF02`, usage 1) as `04 00 00 <code>`. The volume keys send `04 00 01 <code>` on press and `04 00 00 <code>` on release. Codes read with every Gigabyte program closed:

| Key | Code | Without Gigabyte software | AeroLite |
| --- | --- | --- | --- |
| Fn+Esc (fan) | 0x84 | nothing | full fan speed on, then back to the saved profile |
| Fn+F1 (sleep) | none | works | – |
| Fn+F2 (Wi-Fi) | 0x7C | nothing | switches the Wi-Fi radio |
| Fn+F3 / F4 (screen brightness) | 0x7D / 0x7E | nothing | brightness −10 / +10 % |
| Fn+F5 (projection) | none | works | – |
| Fn+F6 | 0x80 | nothing | locks Windows, as Control Center does |
| Fn+F7 / F8 / F9 (volume) | 0x85 / 0x86 / 0x87 | work | – |
| Fn+F10 (touchpad) | 0x81 | the keyboard switches the touchpad itself, without a sign on screen | shows the new state |
| Fn+F11 (airplane mode) | none | works | – |
| Fn+F12 | 0x88 | nothing | nothing; Control Center cycles its modes |
| Fn+Space (backlight) | `04 01 <level> 00` | works; levels 25, 50, 0 | reads the new level |

The touchpad state is the `Enabled` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Status`.

## Control Center

What matters for running next to it. Taken from its decompiled .NET assemblies (for interoperability; no code copied) and from watching it run.

- **Processes.** `ControlCenter.exe` is the main window. `FusionStation.exe` owns the keyboard lighting and switches the backlight off after idle time. `FusionShortcut.exe` and `OSDwindow.exe` handle hotkeys and draw the brightness picture. `GMSG.exe` and `CloudMatrixControlCenter.exe` run alongside.
- **Who handles which key.** `OSDwindow.exe`: screen brightness. `ControlCenter.exe`: Wi-Fi, lock, fan, mode cycle. With Control Center closed those four do nothing, which is why AeroLite handles them.
- **Start-up chain.** The Run entry `AorusFusion` starts `FusionStartUp.exe`, which starts the service `SMV4_Service`, which starts the rest. Autostart is therefore all or nothing, and AeroLite closes processes instead of changing autostart.
- **Starting Control Center.** Its shortcut runs `ShowAP.exe`, which sends control code 225 to `SMV4_Service`. With the service stopped, and without administrator rights, the shortcut does nothing. AeroLite starts the service and sends the code itself.
- **What it resets at start.** The charge limit (policy 0, stop 97 while it runs), and the screen's colour profile back to the choice stored in its own settings. It also writes its stored Dynamic Boost choice at start and on every power source change.
- **AI GPU Boost list.** Only calls `SetDynamicBoostStatus`: 1 for "NVIDIA Dynamic Boost", 0 for "GIGABYTE AI GPU Boost" and "OFF".
- **Fan Information "Status: OK"** is a constant, not a reading.

Fan curves as Control Center draws them (temperature, fan speed). They are not read from the firmware; AeroLite only uses them for its chart:

| Profile | First point | Last point | Points |
| --- | --- | --- | --- |
| Quiet | 50 °C, 25 % | 75 °C, 41 % | 6 |
| Normal | 47 °C, 25 % | 88 °C, 56 % | 11 |
| Gaming | 47 °C, 25 % | 89 °C, 85 % | 14 |

## Display

- "Panel Color" in Control Center is plain Windows colour management (`AssociateColorProfileWithDevice`) for the internal panel, with no firmware call. AeroLite does the same through `WindowsDisplay`, for the current user.
- The Pantone profile is `GGG_<panel>.icc` (for example `GGG_SDC4143.icc`). It was made by X-Rite software for each laptop at the factory and holds that panel's measurements and calibration curves, so it belongs to one unit.
- The colour-temperature options are Windows' `D5800.icm` to `D6800.icm`, offered when they are installed.
