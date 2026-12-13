# Development

## Building and running

- Windows with the .NET 10 SDK. `dotnet build AeroLite.slnx -c Release`.
- Both programs need administrator rights for the firmware. The app's manifest asks for them, so starting it shows a UAC prompt; run the CLI from an elevated terminal.
- Only one copy of the app runs at a time. Starting a second one brings the first one's window up, so close the installed copy (tray menu, Exit) before starting a build.
- "Start with Windows" is available only to a copy in Program Files, so test it with the setup program.
- On any laptop other than the AERO 15 XD (P75XD) the app and the CLI stop at start. There is no simulator.

## Command line

`aerolite.exe` with no arguments prints its help. The commands that write (`charge-limit`, `fan-profile`, `dynamic-boost`, and `keyboard` with an effect or an image) refuse to while Control Center runs.

| Command | Does |
| --- | --- |
| `info [--json <file>]` | Model, BIOS, elevation and running Gigabyte processes. No firmware calls. |
| `read [--json <file>]` | Every allowlisted getter once, with the time each call took. |
| `monitor [--interval s] [--duration s] [--json <file>]` | Temperatures and fan speeds repeatedly, with call timing and a detector for pauses of the whole processor. |
| `charge-limit [off \| 60–100]` | Show or set the charge limit. |
| `fan-profile [normal \| quiet \| gaming \| max]` | Show the fan flags or set a profile. |
| `dynamic-boost [on \| off]` | Show or set Dynamic Boost. |
| `keyboard [...]` | Read the lighting, back up the five image slots, write an effect or an image. |
| `color <RRGGBB>...` | Show how colours convert for the keyboard. |

## Rules for hardware changes

- A getter is added to `GigabyteGetter` only when its meaning is known and it has no side effect.
- A new kind of write is first tried on the laptop through the CLI, with readback, and its way back is known before the app offers it. Record the sequence and the result in [hardware.md](hardware.md) or [keyboard.md](keyboard.md).
- Never call `SetDeepFan`, `SetFanSpeed`, `TurnOffFan` or a fixed speed below maximum, and never send the keyboard `SetKeyMatrix`, `Reset` or macro commands.
- Do not poll in the background, and do not ask the NVIDIA driver for anything: it wakes the graphics card.
- Keep firmware calls off the UI thread.

## Checking the UI

Synthetic mouse clicks are unreliable on a laptop with several monitors at different scaling, so UI checks use UI Automation to switch tabs and press buttons, and `PrintWindow` to capture the windows. They have to run elevated, like the app.

## Releases

1. Raise `<Version>` in `Directory.Build.props`. Windows shows it under Installed apps, and the app shows it at the bottom of the Settings tab.
2. Run `installer\build.ps1` (needs Inno Setup 7). It publishes a self-contained build into `installer\publish` and writes `installer\output\AeroLite-Setup-<version>.exe`.
3. Install it over the previous version and check that the settings are kept and the startup task is still there.
4. Attach the setup program to a GitHub release. Build output is not committed.

When a library or font is added, put its licence text in `installer\licenses`; the setup program installs that folder next to the app.

## Commits

Commit messages follow [.github/commit-instructions.md](../.github/commit-instructions.md). The commit message generation in VS Code reads the same guide, through `.vscode/settings.json`.

## Icon

The icon is drawn once, as `AppIconImage` in `src\AeroLite.App\Assets\AppIcon.xaml`. The title bars use that drawing directly. After changing it, run `tools\make-icon.ps1`, which renders it into `aerolite.ico` (15 sizes, used for the executable, the windows, the tray and the setup program) and `docs\images\icon.png`.
