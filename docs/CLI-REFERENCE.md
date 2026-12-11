# CLI & Launch Flags Reference

[Русский](CLI-REFERENCE.ru.md) · [Home](../README.md) · [User Guide](USER-GUIDE.md)

WinMim ships two executables:
- **`WinMim.exe`** — the desktop GUI, recovery launcher, and built-in utilities.
- **`AeroForge.Cli.exe`** — command-line controller, diagnostic tool, and targeted elevation helper.

---

## 1. `WinMim.exe` Launch Flags

| Command | Description |
| --- | --- |
| `WinMim.exe` | Opens the main **Appearances** window |
| `WinMim.exe --advanced` | Opens the main window with Advanced tabs expanded |
| `WinMim.exe --restore-theme` | Restores any active XP, Classic, or Windows 7 profile and shows completion status |
| `WinMim.exe --restore-classic` | Restores active Classic or Windows XP profile only |
| `WinMim.exe --retro-files [folder]` | Launches **WinMim Files** (optional initial folder path) |
| `WinMim.exe --taskbar-properties` | Opens the classic Taskbar Properties dialog |
| `WinMim.exe --switcher` | Opens the WinMim Window Switcher utility |
| `WinMim.exe --resume-shell` | Invoked by user logon autostart (`HKCU\...\Run\AeroForge`) to verify/resume active profiles and start Windhawk/RetroBar |

---

## 2. `AeroForge.Cli.exe` Commands

Common options where applicable: `--content DIR`, `--root DIR`, `--state DIR`. Mutating commands require `--accept-experimental`.

### Diagnostics & Verification
| Command | Description |
| --- | --- |
| `diagnose` | Prints OS build, revision, architecture, admin token, and competing Windhawk/Revert8Plus detection as JSON |
| `verify` | Verifies SHA-256 checksums of all catalog modules and Windhawk runtime files (`[]` = OK) |
| `shell-status` | Reports whether the isolated Windhawk host is running and lists live `Loaded`/`Loading` Explorer module states |
| `desktop-inspect` | Reads the current Windows visual style and wallpaper without making changes |

### Theme Preparation & XP Packs
| Command | Description |
| --- | --- |
| `prepare-theme --target ID --accept-experimental` | Downloads, SHA-256 verifies, and installs required dependencies (`Open-Shell`, `SecureUxTheme`) for the target (`windows-95`, `windows-xp`, `windows-7`, …) |
| `xp-import --zip FILE [--color NormalColor\|Homestead\|Metallic]` | Safely extracts a Luna XP `.zip` into an immutable folder under `%LOCALAPPDATA%\WinMim\Packs\WindowsXP\Imported\`, validates resources, generates `manifest.json` if needed, and selects it |
| `xp-pack-info` | Prints the currently resolved XP pack directory, summary, RetroBar theme, and manifest as JSON |
| `prepare-resource --package FILE [--archive FILE]` | Stages an approved `ResourcePackage` JSON descriptor (and optional local ZIP) into the durable resource cache |
| `clear-resource-cache --package FILE` | Removes a cached ZIP archive while leaving already prepared resources intact |

### Classic & Windows XP Profiles
| Command | Description |
| --- | --- |
| `classic-inspect` | Prints the currently active Classic/XP target and all available classic themes |
| `classic-check [--target ID]` | Evaluates OS, dependency, and XP pack readiness (`exit 0` ready, `exit 2` missing requirements) |
| `classic-apply --target ID --accept-experimental` | Applies a Classic or Windows XP profile (`windows-95`, `windows-nt4`, `windows-98`, `windows-98se`, `windows-me`, `windows-2000`, `windows-xp`) |
| `classic-restore --accept-experimental` | Restores any active Classic or Windows XP profile |
| `classic-session-inspect [--session N]` | Reads the current `ThemeSection` SDDL security descriptor |
| `classic-session-apply --session N --accept-experimental` | *(Elevated)* Locks read access on `ThemeSection` for classic rendering |
| `classic-session-restore --session N --accept-experimental` | *(Elevated)* Restores original `ThemeSection` DACL from the session journal |

### Windows 7 & Machine-Level Settings
| Command | Description |
| --- | --- |
| `seven-check` | Checks Windows 7 profile requirements (dependencies, OpenGlass, style/wallpaper/button, modules) |
| `seven-apply [--no-restart-explorer] --accept-experimental` | Applies the Windows 7 profile |
| `seven-restore --accept-experimental` | Restores the Windows 7 profile |
| `machine-seven-inspect` | Reads the 3 managed HKLM values (`DisableNotificationCenter`, `EnableMtcUvc`, `HubMode`) |
| `machine-seven-apply [--profile machine-seven\|machine-xp] --accept-experimental` | *(Elevated)* Applies the 3 HKLM values under the specified owner profile |
| `machine-seven-restore [--profile machine-seven\|machine-xp] --accept-experimental` | *(Elevated)* Rolls back HKLM entries owned by the specified profile (or all active entries if `--profile` is omitted) |

### Low-Level Module Staging & Taskbar
| Command | Description |
| --- | --- |
| `plan --profile seven\|vista\|basic\|classic\|windows95\|windowsxp [--modules id,id]` | Previews the Windhawk staging plan, blockers, and warnings |
| `stage --profile ID --accept-experimental` | Stages Windhawk files/INIs while the host is stopped (does not start the host) |
| `history` | Lists Windhawk staging transaction receipts |
| `rollback --receipt ABSOLUTE_PATH` | Rolls back the latest Windhawk staging receipt |
| `taskbar-get` | Reads current taskbar preferences |
| `taskbar-set --preferences FILE --accept-experimental` | Updates taskbar preferences on an active Windows 7 profile |
