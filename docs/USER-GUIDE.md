# WinMim User Guide

[Русский](USER-GUIDE.ru.md) · [Home](../README.md) · [Windows XP Guide](XP-IMPLEMENTATION.md) · [Recovery & Troubleshooting](RECOVERY-AND-TROUBLESHOOTING.md)

This guide explains how to install WinMim 0.1.7 Preview, prepare dependencies, apply a theme profile, use built-in utilities, and cleanly restore or uninstall WinMim.

---

## 1. Before You Start

- **Supported Windows:** 64-bit **Windows 10**, builds **19041–19045** (2004, 20H2, 21H1, 21H2, LTSC 2021, 22H2).
- **Backup first:** WinMim modifies Explorer hooks, registry appearance settings, and visual styles. Take a VM snapshot or create a Windows System Restore Point before applying a profile.
- **Stop conflicting tools:** Before applying a profile, exit any separate installation of **Windhawk** or **RetroBar** so WinMim’s isolated runtime does not conflict with them.

---

## 2. Installation

1. Download and install the **[.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)**.
   - The MSI installer checks for the x64 Desktop Runtime and refuses to proceed if it is missing.
2. Download `WinMim-Preview-0.1.7-x64.msi` from the [GitHub Releases](https://github.com/Bu11t0N/WinMim/releases) page and run it.
   - Because preview installers are currently unsigned, Windows SmartScreen may show a warning; verify the published SHA-256 checksum from the release page before proceeding.
3. Installation places WinMim in `C:\Program Files\WinMim\` and adds three shortcuts under **Start → WinMim Preview**:
   - **WinMim Preview** — main configuration window.
   - **WinMim Files** — standalone classic-style Win32 file browser (`--retro-files`).
   - **WinMim Restore Desktop** — emergency recovery shortcut (`--restore-theme`).

Installing WinMim makes **no changes** to your theme, taskbar, or Explorer.

---

## 3. Navigating the Interface

Open **WinMim Preview** from Start as a **standard user** (do **not** right-click → *Run as administrator*).

WinMim intentionally uses standard Windows Forms controls without custom skinning, so the application automatically adapts to whatever Windows visual style is currently active.

### Appearances Tab (Main Screen)

- **Profile list:** Select any Windows target to inspect its status and missing requirements.
- **Prepare Theme:** Downloads (with SHA-256 verification) and installs required external components:
  - *Classic profiles (Windows 95–2000):* **Open-Shell 4.4.198** (RetroBar v1.22.122 is bundled with WinMim for NT4/98/Me/2000).
  - *Windows XP:* **Open-Shell 4.4.198** + **SecureUxTheme 4.0.0** (requires a Windows reboot after SecureUxTheme is installed).
  - *Windows 7:* **Open-Shell 4.4.198** + **SecureUxTheme 4.0.0** (OpenGlass and visual theme assets are supplied separately).
  - *Prepare Theme never applies a visual style on its own.*
- **Apply:** Stages the verified shell runtime, commits registry/desktop/theme settings to the write-ahead journal, and restarts Explorer briefly. Some steps trigger a UAC prompt.
- **Restore previous appearance:** Rolls back the active profile and restores your original Windows 10 settings.
- **Check requirements:** Re-evaluates dependencies, reboot completion, and external packs.
- **Settings:** Switch interface language between **English** and **Russian** (restart WinMim after changing).
- **Advanced:** Reveals extra tabs for power users and testers:
  - **Modules** — inspect individual Windhawk modules, search, edit module settings, export/import profiles.
  - **Change Plan** — preview exact file and registry operations before staging.
  - **Recovery** — inspect journal receipts, roll back specific transactions, or trigger XP/Classic/Seven/System recovery.
  - **Components** — download and verify external installers manually.
  - **Tools** — launch built-in WinMim utilities.

---

## 4. Choosing & Applying a Profile

### Windows XP (Luna)
Requires `Open-Shell 4.4.198`, `SecureUxTheme 4.0.0` (+ reboot), and a personal Luna resource pack (`.zip` or `manifest.json`). Follow the full step-by-step [Windows XP Guide](XP-IMPLEMENTATION.md).

### Windows 95, NT 4.0, 98, 98 SE, Me, 2000
1. Select the classic profile and click **Prepare Theme** to install `Open-Shell 4.4.198`.
2. Click **Apply**. WinMim prompts for UAC approval to restrict read access to the current logon session’s `ThemeSection` (enabling native classic rendering without injecting into `winlogon.exe`), applies classic colors/metrics/fonts, configures Open-Shell, and launches RetroBar (for all profiles except Windows 95, which uses the native taskbar with classic mods).
3. On subsequent sign-ins, WinMim’s autostart entry (`--resume-shell`) restores classic rendering and starts the shell host and RetroBar.

### Windows 7 (Aero)
Requires `Open-Shell 4.4.198`, `SecureUxTheme 4.0.0`, running `OpenGlassHost`, and externally supplied Windows 7 `.msstyles`, wallpaper, and Start button assets.

---

## 5. Built-in Utilities

WinMim includes several standalone tools you can run even without applying a desktop theme:
- **WinMim Files** (`WinMim.exe --retro-files [folder]`): lightweight classic Win32 file manager with toolbar, address bar, search, clipboard operations, and Explorer handoff.
- **Taskbar Properties** (`WinMim.exe --taskbar-properties`): classic taskbar settings dialog (lock, auto-hide, small icons, grouping, Aero Peek).
- **Window Switcher** (`WinMim.exe --switcher`): classic-inspired Alt+Tab preview utility.

---

## 6. Clean Uninstallation

> [!WARNING]
> **Always restore your desktop BEFORE uninstalling WinMim.**

1. Click **Restore previous appearance** in WinMim (or run **WinMim Restore Desktop** from Start).
2. Confirm that Windows 10’s default theme, taskbar, and Explorer have returned.
3. Uninstall **WinMim Preview** via **Control Panel → Programs and Features** (or **Settings → Apps**).
4. *(Optional)* Restoring a theme does **not** uninstall third-party dependencies (`Open-Shell`, `SecureUxTheme`, `OpenGlass`). If you no longer need them, uninstall them separately via Windows **Programs and Features** and reboot if you remove `SecureUxTheme`.
