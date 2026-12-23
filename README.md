# WinMim

[Русский](README.ru.md)

WinMim brings back the authentic look and desktop behavior of classic Windows versions — featuring full **Windows XP Luna** and **Windows 7 Aero** modes — on modern Windows 10 x64, with transactional rollback and clean one-click recovery.

## Preview 0.3.5

[Download Preview 0.3.5 (`Setup.exe`)](https://github.com/Bu11t0N/WinMim/releases/tag/v0.3.5) · [Changelog](CHANGELOG.md) · [Windows 7 Mode](docs/SEVEN-IMPLEMENTATION.md) · [Windows XP Mode](docs/XP-IMPLEMENTATION.md) · [Build & Development](docs/DEVELOPMENT.md)

The x64 **`.exe` installer** (`WinMim-Preview-0.3.5-x64-Setup.exe`) automatically downloads and installs **.NET 10 Desktop Runtime (x64)** if it is missing, cleanly upgrades and replaces any previous WinMim version in-place, **automatically restores default Windows appearance when uninstalling WinMim**, writes **full installer and runtime logs** (`%LOCALAPPDATA%\AeroForge\Logs`), displays the **4-era Windows logo application icon**, and includes a hardened **Check for updates** updater with TLS 1.2 retry fallback, actionable SSL diagnostics, and SHA-256 verification. Installing WinMim does not modify your desktop until you click **Apply**.

> **Safety note:** Both Windows 7 Aero and Windows XP Luna modes work on Windows 10 x64 (19041–19045) without lab-VM locks, and every change is tracked in a WAL transaction journal. Because this is still a preview, testing in a VM or creating a restore point first is strongly recommended. Windows 11 is not yet a supported host.

## Screenshots

### Windows 7 Aero Desktop, Start Menu & Explorer (`0.3.4`)
![Windows 7 Aero Desktop](docs/images/win7-desktop.png)

| Windows 7 Start Menu | Windows 7 File Explorer (Computer) |
| --- | --- |
| ![Windows 7 Start Menu](docs/images/win7-start-menu.png) | ![Windows 7 Explorer](docs/images/win7-explorer.png) |

### Windows XP Luna Desktop & Taskbar
![Windows XP Luna Desktop](docs/images/xp-desktop.png)

### Windows XP Start Menu & Explorer
| Start Menu | File Explorer (My Computer) |
| --- | --- |
| ![Windows XP Start Menu](docs/images/xp-start-menu.png) | ![Windows XP Explorer](docs/images/xp-explorer.png) |

### 1-Click Blue / Olive Green / Silver Switching & Authentic XP Dialogs
| Control Panel Theme Switching | Windows XP Turn Off Dialog (`0.2.0`) | Windows XP Control Panel (`0.2.5`) |
| --- | --- | --- |
| ![1-Click XP Themes](docs/images/xp-themes-switch.png) | ![XP Shutdown Dialog](docs/images/xp-shutdown-dialog.png) | ![XP Control Panel](docs/images/xp-control-panel.png) |

## Architecture & Native-First Principles

WinMim's goal is not to build standalone custom apps stylized like classic Windows, but to **transform native Windows 10/11 components into their classic counterparts** while preserving modern OS compatibility, full system functionality, and transactional reversibility.

Every change follows this strict priority order:
1. **Restore preserved original Windows code and functionality.**
2. **Modify native Windows components** via resources (`.msstyles`, `shellstyle.dll`, DirectUI `UIFILE`, resource redirection), hooks (Windhawk mods), and OS mechanisms.
3. **Extend native Windows components** to restore lost functionality.
4. **Create custom standalone replacements only when options 1–3 are technically impossible** — never simply because a custom app is easier.

## Supported Profiles

| Profile | Status in 0.3.5 Preview |
| --- | --- |
| **Windows 7** | **One-click Aero Glass mode** on Windows 10 x64 (19041–19045) with full WAL reversibility and zero system DLL replacement. **0.3.5** adds end-to-end logging (`%LOCALAPPDATA%\AeroForge\Logs` + WiX installer logs), TLS 1.2/HTTP/1.1 update retries with SHA-256 `asset.digest` verification, hardened `SevenSetup.ApplyAsync`/`RestoreAsync` Explorer lifecycle (`Shell_TrayWnd` readiness wait, graceful exit, `OpenGlassHost` auto-stop on restore, `previousShellIds` guard), `MajorUpgrade` uninstall-restore guard, **`winmim-shell-behavior` `0.10.0`** (`TrackPopupMenu` cleanup), and **`winmim-seven-taskbar` `0.5.0`** (crisper `Customize...` hover link). Uses **`WinMim-Seven-Pack-0.3.1.zip`** (`99` verified files). See [Windows 7 Mode](docs/SEVEN-IMPLEMENTATION.md). |
| **Windows XP** | Full Luna mode (Blue, Olive Green, Silver) on Windows 10 x64 (19041–19045), powered by the **Windows XP SP3 Resource Pack (`WinMim-XP-Pack-0.2.9.zip`)**. Uses the **native Windows Control Panel** (`control.exe`, `10 XP categories`, `75×75` Classic View grid in `UIFILE 24`), XP **Standard Buttons** toolbar & single-pane Explorer (`UIFILE 3`/`6`/`19`/`20`), and the glossy `42px` Start Menu footer bar (`winmim-shell-behavior` `0.10.0`). **0.3.5** moves elevated XP restore UAC outside stopped Explorer, supports clean `Windows 95 ↔ XP` mode switching, gates Open-Shell relaunch on restored `AutoStart`, and verifies `.theme`/mirror state on reapply. |
| **Windows 95 / Classic** | Experimental classic profiles with Open-Shell and RetroBar. |

## Quick Start

1. Run **`WinMim-Preview-0.3.5-x64-Setup.exe`** (it automatically installs `.NET 10 Desktop Runtime (x64)` if needed).
2. Open **WinMim Preview** from Start, select **Windows 7** or **Windows XP**, and click **Apply** — WinMim automatically installs Open-Shell, SecureUxTheme, OpenGlass (for Windows 7), downloads the verified resource pack, switches away from any previous WinMim theme, and applies the appearance in one flow (no separate setup steps or manual ZIP hunting). Approve the UAC prompt when asked.
4. Switch between **Windows XP (Blue)**, **Windows XP (Olive Green)**, and **Windows XP (Silver)** directly in classic Personalization or **Display Properties** — window frames, RetroBar taskbar, and Open-Shell Start Menu stay in sync automatically.
5. Click **Check for updates** inside WinMim at any time to download and install newer versions automatically (WinMim restores default Windows appearance before upgrading and replaces the old version cleanly).
6. To revert cleanly at any time, click **Restore** in WinMim, uninstall WinMim (the uninstaller automatically restores default Windows appearance before removing files), use **WinMim Restore Desktop** from Start, or run:
   ```powershell
   "C:\Program Files\WinMim\WinMim.exe" --restore-theme
   ```

The app supports **English** and **Russian** under **Settings** (restart WinMim after switching language).

## Development

[Build and test](docs/DEVELOPMENT.md) · [Contributing](CONTRIBUTING.md) · [Windows 7 Implementation](docs/SEVEN-IMPLEMENTATION.md) · [XP Implementation](docs/XP-IMPLEMENTATION.md) · [Screenshots from earlier builds](assets/screenshots/README.md)

Original WinMim code is licensed under [GPL-3.0](LICENSE). Upstream components retain their own [licenses and attribution](THIRD-PARTY-NOTICES.md). WinMim is not affiliated with Microsoft.
