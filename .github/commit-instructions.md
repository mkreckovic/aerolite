# Commit Message Guide

Use the Conventional Commits v1.0.0 style.

## Format

```
<type>(<scope>): <description>

[optional body]
```

## Types

The type decides the next version and the section of the changelog. Use no type outside this table.

| Type       | Purpose                                     | Version | Changelog section |
| ---------- | ------------------------------------------- | ------- | ----------------- |
| `feat`     | New feature or functionality                | minor   | Added             |
| `fix`      | Bug fix                                     | patch   | Fixed             |
| `perf`     | Performance or memory improvement           | patch   | Performance       |
| `revert`   | Undoing a change that was already released  | patch   | Reverted          |
| `refactor` | Code restructuring with no behaviour change | —       | —                 |
| `test`     | Tests only                                  | —       | —                 |
| `docs`     | Documentation only                          | —       | —                 |
| `style`    | Formatting of the code only                 | —       | —                 |
| `build`    | Project files, packages and build scripts   | —       | —                 |
| `ci`       | GitHub Actions workflows                    | —       | —                 |
| `chore`    | Configuration, cleanup and maintenance      | —       | —                 |

## Scopes

The scope names the area that changed. Most features span `src/AeroLite.Core` and
`src/AeroLite.App`, so the scopes follow the features, not the folders.

| Scope       | Area                                                                                           |
| ----------- | ---------------------------------------------------------------------------------------------- |
| `firmware`  | The WMI bridge: `GigabyteWmi`, `GigabyteGetter`, `DeviceIdentity`, the allowlist and the gates |
| `fans`      | Fan profiles, full fan speed and the fan chart                                                 |
| `power`     | Charge limit, battery readings, GPU Dynamic Boost and the power plan                           |
| `keyboard`  | Keyboard lighting, the theme editor, the keyboard picture and the colour conversion            |
| `display`   | The screen's colour profile and brightness                                                     |
| `hotkeys`   | The Fn keys, the on-screen note and the touchpad state                                         |
| `gigabyte`  | The switches for Gigabyte's software and the take-over from Control Center                     |
| `ui`        | The main window, its tabs, the tray icon and menu, shared styles and the app icon              |
| `cli`       | `src/AeroLite.Cli/`, the diagnostic command line                                               |
| `installer` | `installer/`: the Inno Setup script, its build script and the licence texts                    |
| `build`     | Project files, the solution, `Directory.Build.props`, `nuget.config` and `tools/`              |
| `repo`      | Root-level and cross-cutting files: `.gitignore`, `.github/`, `.vscode/`, `LICENSE`            |
| `deps`      | New versions of packages and GitHub actions. Dependabot writes these commits                   |

> A change to the README or `docs/` only is `docs` with no scope, or with the scope of the area the
> text describes. For a change that spans several areas, use the area that holds the reason for the
> change, or omit the scope.

## Rules

- Use imperative mood: "add support", not "added" or "adds"
- Write the description in English, in lower case, with no period at the end
- Keep the first line at 72 characters or less
- The body explains **why**, not what, and wraps at 72 characters
- Details that do not fit the first line go into the body, not into a longer first line
- One logical change per commit. Do not mix refactoring with a change of behaviour
- A commit that adds or changes a firmware or keyboard write says in the body how it was tried on
  the laptop and what the readback showed
- A changed `AppIcon.xaml` goes into the same commit as the `aerolite.ico` and
  `docs/images/icon.png` that `tools/make-icon.ps1` renders from it
- The first line of a `feat`, `fix`, `perf` or `revert` becomes a line of the changelog, so it has to
  make sense to a person who uses the app
- A change that is visible in the app is `feat` or `fix`, never `style`
- Release Please raises `<Version>` in `Directory.Build.props` and commits it as `chore: release 0.2.0`
- Do not use redundant type and scope pairs such as `build(build)`
- Build output, the setup program and `backup/` are not committed

## Examples

```
feat(fans): switch full fan speed on and off with Fn+Esc
fix(ui): load the tray icon at the size the taskbar draws it
fix(power): write the charge limit again after resume
refactor(firmware): keep the setter sequences in one place
feat(keyboard): pick up a key's colour with Alt+click
build(installer): build the setup program with Inno Setup 7
docs: show the screenshots side by side in the readme
ci: check the titles of pull requests
chore(repo): let the editor write commit messages from the guide
chore: release 0.2.0
```
