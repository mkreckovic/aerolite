<img src="docs/images/icon.png" width="80" alt="">

# AeroLite

A small replacement for Gigabyte Control Center on the **GIGABYTE AERO 15 XD (P75XD)**.

AeroLite does the parts of Control Center that matter day to day: fans, battery, GPU boost, keyboard lighting, display colours and the Fn keys. It does no background polling and installs no driver or service.

> Unofficial. Not affiliated with or endorsed by GIGABYTE. It runs on one laptop model only and changes firmware settings, so use it at your own risk.

<p>
  <img src="docs/images/overview.png" width="32%" alt="Overview tab">
  <img src="docs/images/power.png" width="32%" alt="Power tab">
  <img src="docs/images/keyboard.png" width="32%" alt="Keyboard tab with the theme gallery">
</p>

## Features

- **Sensors:** CPU and GPU temperature, both fan speeds, battery level and cycle count.
- **Fan profiles:** Quiet, Normal and Gaming, the firmware's own profiles, shown on a chart of their curves. **Max** runs both fans at full speed until another profile is chosen; Fn+Esc switches it on and off.
- **Battery charge limit:** 60 to 100%. The firmware forgets the limit during sleep, so AeroLite writes it again.
- **GPU Dynamic Boost:** on or off. Off fixes the graphics card's power limit.
- **Windows power plan,** optionally remembered separately for battery and charger.
- **Keyboard lighting:** effects, brightness and speed, a gallery of 14 built-in colour themes (code editors, games, moods), and a per-key editor for your own. Colours are converted so that the keys look like the colour picked on screen.
- **Display:** the screen's colour profile (the factory Pantone profile, sRGB, 5800 to 6800 K) and its brightness.
- **Fn keys** that need software without Control Center: screen brightness, Wi-Fi, lock, the fan key and the touchpad note. Each shows a small on-screen note styled like Windows' own.
- **Tray icon:** the temperatures in its tooltip, and a menu for the fan profiles, the keyboard theme and the keyboard brightness.
- **Gigabyte software switches:** Control Center, the Fusion keyboard lighting program and the hotkey program can each be kept closed while AeroLite runs. Nothing is uninstalled or disabled permanently.

## Supported hardware

| Requirement | Details |
| --- | --- |
| Laptop | GIGABYTE AERO 15 XD, SKU P75XD (sold as the AERO 15 OLED XD). Setup and app stop on any other model. |
| BIOS | Changes to fans, charging and GPU boost were tested on **FE08** only. On any other version the app shows readings and refuses those changes. |
| Windows | 64-bit Windows 10 version 2004 or later, or Windows 11. |
| Gigabyte Control Center | Must stay **installed**: it provides the file through which Windows reaches the firmware. It does not have to run. |

## Install

1. Download `AeroLite-Setup-<version>.exe` from the [latest release](https://github.com/mkreckovic/aerolite/releases/latest) and run it. The setup program is not signed, so Windows may show "Windows protected your PC": choose "More info", then "Run anyway".
2. Leave "Start AeroLite when I sign in to Windows" ticked. The charge limit and the Fn keys work only while AeroLite runs.
3. On the **Settings** tab, switch **Control Center** off. While Control Center runs, AeroLite does not change fans or charging, because the two would overwrite each other. Control Center also resets the charge limit and the colour profile each time it starts.

The app runs as administrator, because the firmware accepts commands only from elevated programs. Installing a newer version over an older one keeps all settings.

**Removing:** Windows Settings, Apps, Installed apps, AeroLite, Uninstall. Settings and keyboard themes stay in `%AppData%\AeroLite`. The laptop keeps what AeroLite set last: the keyboard keeps its colours, and the firmware keeps the charge limit until the next sleep or until Control Center starts.

**The colour profile** offered on the Display tab is the one Windows has for that laptop. Each panel was measured at the factory, so a profile must not be copied from one laptop to another.

## Safety

- One laptop model; firmware changes only on the BIOS version they were tested on.
- Only firmware-managed settings are written: the firmware's own fan profiles, never a custom curve or a fixed speed below maximum. The firmware's thermal protection stays in charge.
- Each kind of change was tried on the real laptop before it was added. Every write is read back, and the previous value is restored if the result differs.
- No kernel driver, no direct embedded-controller access, no firmware updates.
- No polling while the window is hidden. Firmware calls never run on the UI thread, and the app installs no keyboard hook.

Details are in [docs/architecture.md](docs/architecture.md).

## Building

Requirements: Windows, the .NET 10 SDK, and for the setup program Inno Setup 7 (`winget install JRSoftware.InnoSetup.7`).

```powershell
dotnet build AeroLite.slnx -c Release
installer\build.ps1          # writes installer\output\AeroLite-Setup-<version>.exe
```

The app and the CLI need administrator rights to talk to the firmware. See [docs/development.md](docs/development.md).

| Folder | Contents |
| --- | --- |
| `src/AeroLite.Core` | Firmware, keyboard and Windows access. The only code that talks to the hardware. |
| `src/AeroLite.App` | The WPF tray app (`AeroLite.exe`). |
| `src/AeroLite.Cli` | Diagnostic command line (`aerolite.exe`): readings, timing tests, and the firmware and keyboard settings. |
| `installer` | Inno Setup script, build script and the licence texts installed with the app. |
| `docs` | Architecture, hardware findings, keyboard protocol, development notes. |

## Documentation

- [Architecture](docs/architecture.md): structure, safety rules in code, runtime behaviour.
- [Hardware](docs/hardware.md): the firmware interface, what each setting does, Fn key codes, how Control Center behaves.
- [Keyboard](docs/keyboard.md): the lighting controller's protocol and the colour conversion.
- [Development](docs/development.md): building, testing on the laptop, releases, the icon.
- [Commit messages](.github/commit-instructions.md): types, scopes and rules.
- [Changelog](CHANGELOG.md): what each release added and fixed.
- [Security](SECURITY.md): reporting a vulnerability, and what the app does with administrator rights.

## Credits

Protocol knowledge comes from these projects. No code was copied from them.

- [AeroCtl](https://gitlab.com/wtwrp/aeroctl) (GPL-3.0): WMI method sequences for fans and charging, and the keyboard controller's commands.
- [AeroControl](https://github.com/lavann/AeroControl) (MIT): the safety model of a write allowlist bound to model and BIOS, with readback.
- [gigabyte-laptop-wmi](https://github.com/tangalbert919/gigabyte-laptop-wmi) (GPL-2.0): method IDs and value ranges.
- [fusion-kbd](https://github.com/magoomby/fusion-kbd) (Unlicense): keyboard lighting on the same controller.

The built-in themes Monokai, Dracula, Gruvbox, Tokyo Night and Synthwave '84 are adapted from the colours of the code editor themes of the same names.

Shipped with the app: [WPF-UI](https://github.com/lepoco/wpfui) (MIT), [H.NotifyIcon](https://github.com/HavenDV/H.NotifyIcon) (MIT), the [Khand](https://fonts.google.com/specimen/Khand) font (SIL Open Font License) and the .NET runtime (MIT). Their licence texts are in [installer/licenses](installer/licenses).

GIGABYTE, AERO and Control Center are trademarks of GIGA-BYTE Technology Co., Ltd.

## License

[MIT](LICENSE)
