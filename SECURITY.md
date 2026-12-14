# Security

## Reporting a vulnerability

Report a suspected vulnerability privately before opening a public issue. Use "Report a vulnerability" on the [Security tab](https://github.com/mkreckovic/aerolite/security) of this repository.

Include the version of AeroLite, what an attacker would need to control, and the steps that reproduce the problem.

## Supported versions

Only the latest release receives fixes.

## Scope

- **Administrator rights.** The app runs as administrator, because the firmware accepts commands only from elevated programs. A way for another program to make AeroLite do something with those rights is a vulnerability.
- **Start with Windows.** The startup task runs the app as administrator without a prompt. The task is offered only for a copy in Program Files, where programs without administrator rights cannot replace the file.
- **Firmware and keyboard.** The app sends only the commands that are listed in [docs/hardware.md](docs/hardware.md) and [docs/keyboard.md](docs/keyboard.md). It refuses to run on any other laptop model. A way to make the app send anything else is a vulnerability.
- **Network.** The app makes no network requests and has no telemetry. It does not update itself.
- **Files.** Settings, keyboard themes and a copy of the colour profile are in `%AppData%\AeroLite`. Crash reports are in `%LocalAppData%\AeroLite` and are not sent anywhere.
- **Setup program.** The setup program is not signed. Download it only from the releases of this repository.
