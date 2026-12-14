# AeroLite

A tray app that replaces Gigabyte Control Center on the GIGABYTE AERO 15 XD (P75XD). C# on .NET 10,
WPF with WPF-UI. It changes firmware and keyboard settings of a real laptop, so the hardware rules
below come before every other rule. This file holds the rules for every change here, made by a
person or by an agent. In this file, the owner is the person whose laptop the work runs on.

| Page                                                             | What it holds                                                                                 |
| ---------------------------------------------------------------- | --------------------------------------------------------------------------------------------- |
| [README.md](README.md)                                           | What the app does, the supported hardware, installing and building, for a person who uses it. |
| [docs/architecture.md](docs/architecture.md)                     | How the app works as a whole: the projects, the safety rules in code, runtime, privileges.    |
| [docs/hardware.md](docs/hardware.md)                             | The firmware interface, every read and write with its sequence, Fn key codes, Control Center. |
| [docs/keyboard.md](docs/keyboard.md)                             | The keyboard lighting protocol, the image slots and the colour conversion.                    |
| [CONTRIBUTING.md](CONTRIBUTING.md)                               | Setup, the CLI, checking the UI, the icon and releases.                                       |
| [.github/commit-instructions.md](.github/commit-instructions.md) | How a commit message is written.                                                              |

## Where things are

- `src/AeroLite.Core/` is the only code that talks to the hardware. `GigabyteWmi` is the only code
  that calls `GB_WMIACPI_*`, and `KeyboardRgb` is the only code that sends keyboard reports. The
  `Windows*` classes wrap documented Windows APIs.
- `src/AeroLite.App/` is the tray app. `MainViewModel` holds the main window's state and writes the
  saved settings back when the firmware differs. `KeyboardViewModel`, `DisplayViewModel` and
  `GigabyteViewModel` hold one area each. `FnKeyHandler`, `KeyboardHotkeyListener`, `OsdWindow` and
  `TouchpadWatcher` handle the Fn keys. `Assets/AppIcon.xaml` is the icon.
- `src/AeroLite.Cli/` is `aerolite.exe`, the diagnostic command line. A new firmware or keyboard
  write is tried through it first.
- `.github/workflows/` builds every push and the releases. Release Please raises the version and
  writes `CHANGELOG.md`, so neither is edited by hand.
- `installer/` holds the Inno Setup script, its build script and the licence texts that are
  installed with the app. `tools/make-icon.ps1` renders the icon.
- `backup/` exists only on the owner's laptop and is git-ignored. It holds Gigabyte's
  `acpimof.dll`, which may not be redistributed, and files that belong to that one laptop. Nothing
  from it is committed or built into the app.

## Hardware

A mistake here can leave the fans with too little cooling, freeze the keyboard until a reboot, or
wear out the keyboard's memory. These rules have no exceptions.

- A new kind of write to the firmware or the keyboard needs the owner's approval before it is sent
  for the first time. It is tried through the CLI with a readback, and the way to undo it is known
  beforehand. The sequence and the result go into [docs/hardware.md](docs/hardware.md) or
  [docs/keyboard.md](docs/keyboard.md).
- A getter joins `GigabyteGetter` only when its meaning is known and it has no side effect. A
  method name that starts with `Get` is no proof of that.
- Never call `SetDeepFan`, `SetFanSpeed`, `TurnOffFan` or `SetNvPowerConfig`, never set a fixed
  fan speed below maximum or a custom fan curve, and never call a `GB_WMIACPI_Set` method that the
  code does not already use. Never send the keyboard `SetKeyMatrix` (0x0D), `Reset` (0x13) or a
  macro command.
- No probing of embedded-controller registers, no unverified HID reports, no kernel driver and no
  firmware update.
- Firmware writes stay behind the model gate, the BIOS gate and the check for a running Control
  Center. Every write is read back.
- Nothing polls in the background. Sensors are read only while the window is visible. Nothing asks
  the NVIDIA driver anything, because that wakes the graphics card.
- Firmware and keyboard calls never run on the UI thread and never overlap.
- The keyboard's image memory is written only when the user chooses or saves a theme.
- Stopping Gigabyte services, changing drivers, uninstalling software, and changing Windows
  settings outside the app, such as colour profiles, the registry or scheduled tasks, need the
  owner's approval first.
- The factory colour profile `GGG_<panel>.icc` belongs to one laptop. It is never copied to
  another laptop or into the repository.

## Working

- Only a preference of one person stays in an agent's memory. Every rule goes into this file or
  the docs, because other people and agents read only the repository.
- A fact about the hardware is measured on the laptop before it goes into the code or the docs.
  AeroCtl, gigabyte-laptop-wmi and the other projects in the README are a starting point, not
  proof.
- A change in behaviour that the README or a page of the docs describes updates that text in the
  same change.
- Commit messages follow [.github/commit-instructions.md](.github/commit-instructions.md). A commit
  and a push happen only when the owner asks for them.
- A contribution comes as a pull request. The title of the pull request becomes the commit message,
  so the title follows the same guide.
- The better design wins over the smaller change. When a workaround is chosen to limit churn, name
  the better design and its cost in the same reply or commit message.
- Of two designs that are both correct, the simpler one is the better one. A guard, a helper or a
  parameter is built only when what it prevents costs more than it adds.
- The app and the CLI need administrator rights, so starting them shows a UAC prompt on the
  owner's screen. Say so before each step that needs one.
- No synthetic mouse clicks or keystrokes on the owner's laptop. Its monitors run at different
  scales, so screen coordinates are unreliable. The UI is driven with UI Automation and captured
  with `PrintWindow` from an elevated script.
- An agent stops only the processes it started.

## Before a change is done

- `dotnet build AeroLite.slnx -c Release` passes. Warnings are errors.
- There are no unit tests. A firmware or keyboard change is checked through the CLI with a
  readback. A UI change is checked with UI Automation and `PrintWindow`. The reply says what was
  checked on the laptop and what was not.
- A change to `Assets/AppIcon.xaml` is followed by `tools/make-icon.ps1`.
- A change to installing, updating or removing the app is checked with the setup program from
  `installer/build.ps1`, installed over the previous version.

## Code

- Hardware access is added to `AeroLite.Core` as a typed operation with a validated range. The app
  never builds a WMI method name or a HID report.
- A setting the app keeps goes into `AppSettings`, and a saved setting that the firmware forgets is
  written back by the reconcile in `MainViewModel`.
- The UI uses the WPF-UI controls and the styles in `App.xaml`. Text in the app is English.
- Keep a change to its task. Code that is not part of the task is not refactored without a
  concrete reason, and an existing pattern wins over a new abstraction.

## Writing

These rules hold for comments, for the docs and for every text that people or models read.

- Plain sentences in normal order. One fact per sentence. Claim first, reason after. "Because" over
  a causal "since". No `;`, no metaphors, no noun chains.
- Never two relative clauses stacked. When a noun needs two clauses, make two sentences.
- "It", "they" and "them" only when one noun can be meant. Otherwise repeat the noun.
- Ids, values, paths, file names, commands and method names go in backticks in the docs.

## Comments

- Most code needs no comment. A comment is added only where the code cannot show what the next
  reader needs to know. No comment says what the code does.
- A comment on a declaration (a class, a method, a field, a constant) says what the thing is for and
  what a caller can expect.
- A comment inside a method says only why: a constraint, an invariant, a workaround or a tradeoff
  the code cannot show. What the hardware does against expectation, and was measured, is such a
  reason.
- Code that was kept on purpose and would look like a defect to the next reader gets one short line
  beside it that says why.
- No narration of the work and no notes to the reader of a conversation.

## Reviews

A review covers one scope: a file, a folder or a flow. One review applies every rule in this file to
its scope.

- A review reads and reports. It leaves the working tree as it found it. Fixes start only after the
  person who asked picked from the report, and each fix is its own change.
- The report is short, sorted by severity, and says what the review did not cover.
