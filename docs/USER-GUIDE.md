# WinMim User Guide

[Русский](USER-GUIDE.ru.md) · [Home](../README.md) · [Windows 7 Guide](SEVEN-IMPLEMENTATION.md) · [Windows XP Guide](XP-IMPLEMENTATION.md) · [Recovery & Troubleshooting](RECOVERY-AND-TROUBLESHOOTING.md)

This guide explains how to install **WinMim 4.0 Preview (Build 400 — `4.0.400`)**, apply **Windows 7 Aero** or **Windows XP Luna** in one click, update cleanly, use built-in utilities, and restore or uninstall WinMim.

---

## 1. Before You Start

- **Supported Windows:** 64-bit **Windows 10**, builds **19041–19045** (2004, 20H2, 21H1, 21H2, LTSC 2021, 22H2). Windows 11 is not yet supported, and Windows 8 is not a ready mode.
- **Backup first:** WinMim modifies Explorer hooks, registry appearance settings, and visual styles. Take a VM snapshot or create a Windows Restore Point before applying a profile (WinMim also shows a disclaimer and 4-step Restore Point guide in the installer and on first launch).
- **Stop conflicting tools:** Before applying a profile, exit any separate installation of **Windhawk** or **RetroBar** so WinMim’s isolated runtime does not conflict with them.

---

## 2. Installation (`.exe` Setup Bundle)

1. Download **`WinMim-Preview-4.0.400-x64-Setup.exe`** from the [v4.0.400 Preview release page](https://github.com/Bu11t0N/WinMim/releases/tag/v4.0.400) and run it.
   - The installer **automatically downloads and installs `.NET 10 Desktop Runtime (x64)`** if missing — no manual runtime hunt required.
   - Existing `0.3.x` installations are upgraded cleanly in-place (WiX `UpgradeCode` preserved).
   - Options let you toggle **Create a Desktop shortcut** (checked by default) and **Start WinMim when Windows starts** (unchecked by default).
   - Because preview installers are currently unsigned, Windows SmartScreen may show a warning; verify the published SHA-256 checksum on the release page before proceeding.
2. Installation places WinMim in `C:\Program Files\WinMim\` and adds shortcuts under **Start → WinMim Preview**:
   - **WinMim Preview** — main window.
   - **WinMim Files** — standalone classic-style Win32 file browser (`--retro-files`).
   - **WinMim Restore Desktop** — emergency recovery shortcut (`--restore-theme`).

Installing WinMim makes **no changes** to your theme, taskbar, or Explorer until you click **Apply**.

---

## 3. One-Click Apply Flow

Open **WinMim Preview** from Start as a **standard user** (do **not** right-click → *Run as administrator* — WinMim requests UAC itself only when needed).

1. Select **Windows 7** or **Windows XP** in the list.
2. Click **Apply**. WinMim automatically:
   - restores any previously active conflicting WinMim theme when switching modes,
   - installs pinned dependencies (**Open-Shell 4.4.198**, **SecureUxTheme 4.0.0**, and **OpenGlass 3.0.2.3749** for Windows 7),
   - downloads and verifies the official resource pack (**`WinMim-Seven-Pack-0.3.1.zip`** or **`WinMim-XP-Pack-0.2.9.zip`**),
   - commits every change to the WAL transaction journal and applies the desktop appearance.
3. If `SecureUxTheme` was just installed for the first time, perform a full **Restart** when prompted, then click **Apply** again.

For **Windows XP**, switch between **Blue**, **Olive Green**, and **Silver** directly in **Control Panel → Personalization** or **Display Properties**.

---

## 4. Interface & Advanced Mode

The default screen keeps controls minimal. Click **Advanced** to reveal:
- **Modules** — inspect individual Windhawk modules, search, edit module settings, export/import profiles.
- **Change Plan** — preview exact file and registry operations before staging.
- **Recovery** — inspect journal receipts, roll back specific transactions, create a Restore Point, open logs, or remove downloaded components/cache.
- **Components** — download and verify external installers or import custom Windows 7 / XP resource packs.
- **Tools** — launch built-in WinMim utilities (`WinMim Files`, `Taskbar Properties`, `Window Switcher`).
- **About** — version & build (`Version 4.0 (Build 400)`), repository & GitHub Issues links, checksum verification, diagnostics export, logs folder, and disclaimer.
- **Settings** — switch interface language (**English** / **Russian**), toggle autostart, or open component cleanup.

---

## 5. Updating In-App

Click **Check for updates** inside WinMim to check GitHub Releases (verifies SHA-256 `asset.digest` before launching). Before running the downloaded `Setup.exe`, WinMim restores the default Windows appearance automatically and cleans up superseded installer files so old versions never pile up on disk.

---

## 6. Clean Uninstallation

Uninstall **WinMim Preview** via **Settings → Apps** or **Control Panel → Programs and Features**. The uninstaller automatically restores the default Windows appearance first and offers optional checkboxes to remove **Open-Shell**, **SecureUxTheme**, **OpenGlass**, downloaded theme packs/cache, and logs/settings.

You can also restore manually at any time via **WinMim Restore Desktop** or:
```powershell
"C:\Program Files\WinMim\WinMim.exe" --restore-theme
```
