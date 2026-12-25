# Build and test WinMim

[Русский](DEVELOPMENT.ru.md) · [Home](../README.md) · [Architecture Priorities](../AGENTS.md)

On Windows, install the **.NET 10 SDK**, **Python 3.10+**, and **7-Zip** (plus **WiX Toolset 6.x** when building the `.exe` installer). From the repository root in PowerShell:

```powershell
python -m pip install -r requirements-dev.txt
.\tools\build.ps1 -PrepareNative
python tools/verify_native.py
python -m unittest discover -s tests -p 'test_*.py' -v
```

`.\tools\build.ps1` compiles all .NET 10 projects and executes the full C# test suite (`tests/AeroForge.Tests`). The first build prepares the pinned Windhawk and RetroBar components (`-PrepareNative`); omit `-PrepareNative` on subsequent builds if native artifacts have not changed.

## Build Outputs & Installer (`.exe` Bundle Only)

- **Desktop app:** `build/app/WinMim.exe` (icon: `assets/branding/WinMim.ico`)
- **CLI:** `build/cli/AeroForge.Cli.exe`
- **Unified `.exe` Installer (Burn bundle + .NET 10 bootstrapper):**
  ```powershell
  .\tools\build-installer.ps1 -Wix path\to\wix.exe -Output build\installer\WinMim-Preview-4.0.400-x64-Setup.exe
  ```
  WinMim distributes releases exclusively as a signed/verified `.exe` Burn setup bundle (`WinMim-Preview-<Version>-x64-Setup.exe`), which embeds the internal installer, uses a custom localized RU/EN Burn theme (`installer/WinMimBundleTheme.xml`, `WinMimBundleTheme*.wxl`), prepends a bilingual Preview disclaimer + Restore Point guide to `LICENSE.rtf`, sets `ARPPRODUCTICON` to `assets/branding/WinMim.ico`, offers **Create a Desktop shortcut** and **Start WinMim when Windows starts** checkboxes, auto-installs .NET 10 Desktop Runtime (x64) if missing, handles `MajorUpgrade` cleanly, and invokes `WinMim.exe --uninstall-restore --ui-level [WINMIM_BUNDLE_UI]` before uninstalling (which restores Windows appearance and optionally schedules post-MSI removal of third-party components and files). No standalone `.msi` is distributed. Note: resource packs (`content/xp/pack-source.json` and `content/seven/pack-source.json`) can be assembled with `tools/pack_xp_theme.py` and `tools/pack_seven_theme.py`.

## Repository Layout

| Directory / File | Contents |
| --- | --- |
| `src/AeroForge.App` | WinForms/WPF desktop UI, in-app updater integration, dialogs (`--xp-shutdown`, `--display-properties`, `--retro-files`), CLI entrypoints (`--restore-theme`, `--uninstall-restore`) |
| `src/AeroForge.Cli` | Scriptable CLI (`AeroForge.Cli.exe`), diagnostics, elevated `machine-seven-*` & XP mirror adapter |
| `src/AeroForge.Core` | Appearance profiles, WAL transaction engine (`Transactions.cs`), rollback fallbacks, `AppUpdater`, `WinMimHttp`, `WinMimLog`, `ThemePreparation`, localization (`Localization/en.json`, `ru.json`) |
| `src/WinMim.Native` and `vendor/windhawk-mods` | Native C++ Windhawk shell modules and upstream sources |
| `assets/branding` | Application icon (`WinMim.ico` multi-resolution 16–256 px, `WinMim.png`, `WinMim-256.png`) |
| `installer` | WiX v4/v6 package (`WinMim.wxs`) and Burn bundle (`WinMimBundle.wxs`) |
| `tools` and `tests` | Build, installer bundling, XP pack tooling, native verification, and C#/Python test suites |

## Architecture & Testing Rules

Follow the 4-tier **native-first** development priority order defined in [AGENTS.md](../AGENTS.md):
1. Restore preserved original Windows code and functionality.
2. Modify native components (resources, hooks, OS mechanisms).
3. Extend native components to restore lost functionality.
4. Create standalone replacements only when options 1–3 are technically impossible.

Automated build checks do not prove visual or shell fidelity. Test Apply, live theme switching, Restore, pre-update Restore, Upgrade, and Uninstall-Restore inside a disposable Windows 10 x64 VM (builds 19041–19045) with a snapshot, including recovery after an interrupted Apply and across reboots. Never start the shell engine or apply desktop profiles onto the development host during automated tests.

## Logs & Diagnostics

- **User app & runtime logs:** `%LOCALAPPDATA%\AeroForge\Logs\winmim-yyyy-MM-dd.log` (5 MiB rotation, 14-day / 20-file retention)
- **Elevated CLI & uninstall-restore logs:** `%ProgramData%\WinMim\Logs\cli-yyyy-MM-dd.log` (and dual-write during `--uninstall-restore`)
- **Installer logs:** `%TEMP%\WinMim-Setup*.log` (mirrored into `%LOCALAPPDATA%\AeroForge\Logs\Installer` on launch) and `%LOCALAPPDATA%\AeroForge\Logs\installer-*.log` for in-app updates
- Open the folder directly from **About → Open logs folder** or **Advanced → Recovery → Open logs folder**, or export a JSON snapshot (including `recentLogTail`) via **Save diagnostics**.
