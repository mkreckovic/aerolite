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

GitHub builds the releases, with the workflows in `.github/workflows`.

1. Every push to `main` is built by `ci.yml`. The push also updates a pull request named `build: release <version>`. Release Please writes that pull request from the `feat` and `fix` commits since the last release. It raises `<Version>` in `Directory.Build.props` and adds the changes to `CHANGELOG.md`.
2. Merge the pull request when it is time for a release. `release.yml` then tags the commit, builds the setup program and attaches it to a draft release.
3. Download the setup program from the draft and install it over the previous version on the laptop. Check that the settings are kept and the startup task is still there. GitHub cannot test anything that needs the hardware.
4. Publish the draft. Pull `main`, because the merge added a commit to it.

`installer\build.ps1` builds the same setup program on the laptop and needs Inno Setup 7. The script publishes a self-contained build into `installer\publish` and writes `installer\output\AeroLite-Setup-<version>.exe`. Build output is not committed.

Windows shows the version under Installed apps, and the app shows it at the bottom of the Settings tab.

Dependabot opens a pull request each week when a package or a GitHub action has a new version. The build in that pull request shows only that the code compiles. A new version of WPF-UI is also checked by eye, because the app relies on details of its templates.

When a library or font is added, put its licence text in `installer\licenses`; the setup program installs that folder next to the app.

## Commits

Commit messages follow [.github/commit-instructions.md](../.github/commit-instructions.md). The commit message generation in VS Code reads the same guide, through `.vscode/settings.json`.

## Icon

The icon is drawn once, as `AppIconImage` in `src\AeroLite.App\Assets\AppIcon.xaml`. The title bars use that drawing directly. After changing it, run `tools\make-icon.ps1`, which renders it into `aerolite.ico` (15 sizes, used for the executable, the windows, the tray and the setup program) and `docs\images\icon.png`.
