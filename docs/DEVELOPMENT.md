# Build, Testing & Architecture

[Русский](DEVELOPMENT.ru.md) · [Home](../README.md) · [Contributing](../CONTRIBUTING.md)

---

## 1. Prerequisites

On 64-bit Windows:
- **.NET 10 SDK** (see `global.json` / `Directory.Build.props`)
- **Python 3.10+** (`pip install -r requirements-dev.txt`)
- **7-Zip** (required on first `-PrepareNative` run to extract the pinned Windhawk LLVM toolchain and runtime)
- *(Optional, for MSI)* **WiX Toolset 6.0.2** (`WixToolset.UI.wixext` and `WixToolset.Netfx.wixext`, see [`.github/workflows/validate.yml`](../.github/workflows/validate.yml))

---

## 2. Building & Verification Commands

From the repository root in PowerShell:

```powershell
python -m pip install -r requirements-dev.txt

# First build: downloads & verifies pinned Windhawk 1.7.3 and RetroBar v1.22.122,
# compiles all native C++ modules, builds .NET 10 Release, runs Core tests, publishes app & CLI.
.\tools\build.ps1 -PrepareNative

# Subsequent builds (when native binaries haven't changed):
.\tools\build.ps1

# Python tool & pack-builder tests:
python -m unittest discover -s tests -p 'test_*.py'

# Verify SHA-256, PE architecture, and Wh_ModInit exports across all 58 native DLLs:
python tools/verify_native.py
```

### Recompiling a Single Native C++ Module
After editing `src/WinMim.Native/winmim-classic-frames.wh.cpp` or `winmim-shell-behavior.wh.cpp` (and updating its version in `tools/own_modules.py` if bumped):

```powershell
python tools/build_modules.py --only winmim-classic-frames
python tools/verify_native.py
```

Build outputs:
- Desktop app: `build/app/WinMim.exe`
- CLI & elevation helper: `build/cli/AeroForge.Cli.exe`
- Native build logs: `build/native-logs/`
- MSI package (via `tools/build-installer.ps1`): `build/installer/*.msi`

---

## 3. Repository Layout

| Path | Purpose |
| --- | --- |
| `src/AeroForge.Core` | Core engine: profiles (`AppearanceCatalog`, `ClassicThemes`, `Classic95Profile`, `DesktopProfile`), WAL `TransactionManager`, backends (`WindowsBackend`, `DesktopBackend`, `RetroBarSettingsBackend`, `ClassicSession`, `MachineSeven`), `ShellHost` (portable Windhawk 1.7.3), `ThemePreparation`, `XpThemePack`, `XpCompatibility`, `UiText` (RU/EN) |
| `src/AeroForge.App` | WinForms + WPF desktop application (`WinMim.exe`), `NativeMainForm`, `RetroFileBrowser` (`WinMim Files`), `NativeTaskbarProperties`, `WindowSwitcher`, `ExtrasWindow` |
| `src/AeroForge.Cli` | CLI controller and targeted UAC helper (`AeroForge.Cli.exe`) |
| `src/WinMim.Native` | Original GPL-3.0 C++ Windhawk modules (`winmim-classic-frames.wh.cpp`, `winmim-shell-behavior.wh.cpp`) and build-time `.inc.cpp` additions |
| `vendor/windhawk-mods` | 38 hash-pinned upstream Windhawk `.wh.cpp` sources (commit `3f110694...`) |
| `content/` | Generated `catalog.json`, compiled `modules/{32,64}/*.dll`, pinned `runtime/` & `classic-runtime/`, reference manifests (`content/xp/`, `content/classic95/`), and open-source licenses |
| `tools/` | Build (`build.ps1`, `build-installer.ps1`, `build_modules.py`, `prepare.py`, `own_modules.py`, `verify_native.py`) and user pack tooling (`pack_xp_theme.py`, `import_xp_assets.py`, `import_classic95_icons.py`) |
| `tests/` | C# unit tests (`tests/AeroForge.Tests`), Python tests (`tests/test_*.py`), VM smoke runner (`tests/AeroForge.VmSmoke`), and native Win32 probes (`tests/native/*.cpp`) |
| `installer/` | WiX v6 MSI definition (`WinMim.wxs`) |

---

## 4. Architecture Highlights

- **Write-Ahead Journaling (`Transactions.cs`):** Every file, registry value, visual style, wallpaper, taskbar state, and ACL change snapshots `Before` to JSON before mutating, verifies read-after-write against `ExpectedAfter`, and refuses to overwrite external modifications during rollback (`Conflict`).
- **Isolated Windhawk Runtime (`ShellHost.cs` & `ProfilePlanner.cs`):** Deploys portable Windhawk 1.7.3 under `%LOCALAPPDATA%\AeroForge\Host`, verifies every runtime/DLL SHA-256 before starting, excludes critical OS processes (`dwm.exe`, `winlogon.exe`, `consent.exe`, `LogonUI.exe`, etc.) and WinMim recovery processes in generated `.ini` files, and stops `explorer.exe` cleanly during transitions (`WithDesktopStoppedAsync` / `WithXpDesktopStoppedAsync`).
- **Native Classic Frames (`winmim-classic-frames.wh.cpp` v0.4.0):** Disables DWM non-client rendering (`DWMNCRP_DISABLED`) for visible top-level captioned windows on Windows 10 x64 (`19041–19045`). In XP mode (`basicThemed=1`), checks `IsThemeActive()` and `STAP_ALLOW_NONCLIENT` first and hooks `explorer.exe` (`DwmIsCompositionEnabled`, `DwmExtendFrameIntoClientArea`, `SetWindowTheme` on the navigation ReBar) so Luna basic frames and native navigation coexist cleanly.
- **No `winlogon` Injection for Classic (`ClassicSession.cs`):** Classic 95–2000 rendering modifies only the current logon session’s `\Sessions\<id>\Windows\ThemeSection` DACL and stores the original SDDL keyed by logon SID (`S-1-5-5-...`).
- **Scoped Machine Ownership (`MachineSeven.cs`):** Manages 3 allowlisted HKLM values (`DisableNotificationCenter`, `EnableMtcUvc`, `HubMode`) in `C:\ProgramData\WinMim\MachineState`, tagged by owner (`machine-xp` vs `machine-seven`) so XP restore never rolls back Seven/CLI entries.
- **Immutable XP Pack Storage (`XpThemePack.cs`):** `ImportZip` extracts into a unique `Imported\pack-<sha12>-<guid8>` folder, validates resource-only PE (`AddressOfEntryPoint == 0`) and asset formats, and updates `selected-pack.json` only after full verification so an active `.msstyles` is never deleted underneath Windows.

---

## 5. VM Verification Protocol

Automated builds and unit tests never apply a theme or start Windhawk on the development host. For any shell or visual change, verify in a disposable Windows 10 x64 VM with a snapshot:
1. Record OS build/UBR, edition, DPI, resolution, dependency versions, and WinMim commit.
2. Run **Prepare Theme → Reboot (if SecureUxTheme installed) → Import/Select XP pack → Apply → Repeat Apply / Re-import → Reboot/Logon (`--resume-shell`) → Restore (`--restore-theme`)**.
3. Check Windows Application Event Log for `explorer.exe` crashes (`Event ID 1000`) across the entire cycle.
4. For non-client frame verification, compile and run `tests/native/xp-controls-probe.cpp` (x86 and x64, default and `--client-theme-only`) and compare against `xp-controls-probe.cpp --xp-reference` on Windows XP SP3.
