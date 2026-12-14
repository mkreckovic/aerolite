# Contributing

How to set up, change, check and release AeroLite.

The app runs only on the GIGABYTE AERO 15 XD (P75XD), and there is no simulator. Without that laptop you can check only that the code compiles. Say in the pull request what was tried on the laptop and what was not.

[AGENTS.md](AGENTS.md) holds the rules for every change, made by a person or by an agent. Read its [Hardware](AGENTS.md#hardware) section before you change anything that writes to the firmware or the keyboard. A mistake there can harm the laptop.

## Setup

You need Windows, the .NET 10 SDK and Node.js. Node.js is used only to check commit messages.

```powershell
git config core.hooksPath .githooks
dotnet build AeroLite.slnx -c Release
```

The first command enables the `commit-msg` hook of this repository.

- Both programs need administrator rights for the firmware. The app asks for them with a UAC prompt. Run the CLI from an elevated terminal.
- Only one copy of the app runs at a time, and starting a second one shows the window of the first. Close the installed copy with Exit in the tray menu before you start a build.
- "Start with Windows" is available only to a copy in Program Files, so test it with the setup program.

**The setup program.** `installer\build.ps1` builds it and needs Inno Setup 7 (`winget install JRSoftware.InnoSetup.7`). The script publishes a self-contained build into `installer\publish` and writes `installer\output\AeroLite-Setup-<version>.exe`. Build output is not committed.

**Checks.** There are no unit tests. CI compiles the code and builds the setup program. What has to be checked on the laptop is listed in [AGENTS.md](AGENTS.md#before-a-change-is-done).

**Commit messages.** [commit-instructions.md](.github/commit-instructions.md) defines the convention. `.vscode/settings.json` gives the same file to Copilot when it writes a commit message.

Release Please ignores a first line that it cannot read. There is no error, and the change is missing from the changelog. [tools/check-commit-subject.mjs](tools/check-commit-subject.mjs) therefore checks the first line in three places:

- The `commit-msg` hook checks a commit before Git records it. `git commit --no-verify` skips only this check.
- [pr-title.yml](.github/workflows/pr-title.yml) checks the title of a pull request, because squash merging makes the title the commit message on `main`.
- [ci.yml](.github/workflows/ci.yml) checks every commit that is pushed to `main`.

The check also rejects the first line that `git revert` writes. Rewrite it as `revert: ...`.

## Architecture

- [Architecture](docs/architecture.md): the projects, the safety rules in code, runtime behaviour.
- [Hardware](docs/hardware.md): the firmware interface, every read and write with its sequence, Fn key codes.
- [Keyboard](docs/keyboard.md): the lighting protocol, the image slots and the colour conversion.

## Command line

`aerolite.exe` with no arguments prints its help. The commands that write refuse to while Control Center runs. They are `charge-limit`, `fan-profile`, `dynamic-boost`, and `keyboard` with an effect or an image.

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

## Checking the UI

Synthetic mouse clicks are unreliable on a laptop with several monitors at different scaling. UI checks therefore use UI Automation to switch tabs and press buttons, and `PrintWindow` to capture the windows. The checks have to run elevated, like the app.

## Icon

The icon is drawn once, as `AppIconImage` in `src\AeroLite.App\Assets\AppIcon.xaml`. The title bars use that drawing directly. After changing it, run `tools\make-icon.ps1`. The script renders the drawing into `aerolite.ico` and `docs\images\icon.png`. The `.ico` has 15 sizes and is used for the executable, the windows, the tray and the setup program.

## Dependencies

Dependabot opens a pull request each week when a package or a GitHub action has a new version. The build in that pull request shows only that the code compiles.

- A new version of WPF-UI is also checked by eye, because the app relies on details of its templates.
- `System.Management` stays on the major version of .NET that the app targets. [dependabot.yml](.github/dependabot.yml) ignores newer major versions.
- When a library or a font is added, put its licence text in `installer\licenses`. The setup program installs that folder next to the app.

## Releasing

Release Please reads the commits on `main` and keeps one pull request named `chore: release X.Y.Z`. The pull request raises `<Version>` in `Directory.Build.props` and adds the changes to `CHANGELOG.md`. The [types](.github/commit-instructions.md#types) of the commits decide the version and what is listed.

1. Merge that pull request when it is time for a release. [release.yml](.github/workflows/release.yml) then tags the commit, builds the setup program and attaches it to a draft release.
2. Download the setup program from the draft and install it over the previous version on the laptop. Check that the settings are kept and the startup task is still there. GitHub cannot test anything that needs the hardware.
3. Publish the draft. Pull `main`, because the merge added a commit to it.

When the setup program is broken, do not replace it in the release. Push the fix and release the next version.

Windows shows the version under Installed apps, and the app shows it at the bottom of the Settings tab.
