# WinMim

[Русский](README.ru.md)

WinMim brings back the authentic look and desktop behavior of classic Windows versions — led by a full **Windows XP Luna** mode — on modern Windows 10 x64, with transactional rollback and clean one-click recovery.

## Preview 0.2.5

[Download Preview 0.2.5 (`Setup.exe`)](https://github.com/Bu11t0N/WinMim/releases/tag/v0.2.5) · [Changelog](CHANGELOG.md) · [XP Implementation Details](docs/XP-IMPLEMENTATION.md)

The x64 **`.exe` installer** (`WinMim-Preview-0.2.5-x64-Setup.exe`) automatically downloads and installs **.NET 10 Desktop Runtime (x64)** if it is missing, cleanly upgrades and replaces any previous WinMim version in-place, **automatically restores default Windows appearance when uninstalling WinMim**, and includes a built-in **Check for updates** updater directly inside the app (supports both prerelease and stable GitHub releases, restores default Windows appearance before updating to prevent conflicts, and sweeps old cached installers/packs from disk). Installing WinMim does not modify your desktop until you click **Apply**.

> **Safety note:** Windows XP mode works on Windows 10 x64 (19041–19045) without lab-VM locks, and every change is tracked in a WAL transaction journal. Because this is still a preview, testing in a VM or creating a restore point first is strongly recommended. Windows 11 is not yet a supported host.

## Screenshots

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

## Supported Profiles

| Profile | Status in 0.2.5 Preview |
| --- | --- |
| **Windows XP** | Full Luna mode (Blue, Olive Green, Silver) on Windows 10 x64 (19041–19045). Includes authentic Windows XP **Control Panel** (`Category View` with "Pick a category" + `Classic View` toggle, collapsible Luna task pane, XP resource icons, search filter, and live adaptation to Blue/Olive Green/Silver — routed automatically from Start Menu, `control` / `control.exe`, and Explorer), automatic verified XP resource pack download (`335` `imageres` + `329` `shell32` + `43` `pnidui` network tray + `13` `SndVolSSO` volume tray XP icons, `winver` XP Professional banner & physical memory readout), uniform XP Luna window frames and caption buttons across all Win32/WPF/RetroBar dialogs, upgraded Luna bottom-bar Start Menu skin, Open-Shell ClassicExplorer XP toolbar, live RetroBar + Open-Shell synchronization on Control Panel theme switch, authentic XP Shutdown/Log Off and 5-tab Display Properties dialogs, built-in in-app updater, and verified conflict-free Restore (also runs automatically on uninstall). |
| **Windows 95 / Classic** | Experimental classic profiles with Open-Shell and RetroBar. |
| **Windows 7** | Experimental. Requires additional external visual resources not bundled with WinMim. |

## Quick Start

1. Run **`WinMim-Preview-0.2.5-x64-Setup.exe`** (it automatically installs `.NET 10 Desktop Runtime (x64)` if needed).
2. Open **WinMim Preview** from Start, select **Windows XP**, and click **Prepare Theme** — WinMim automatically installs Open-Shell, SecureUxTheme, and downloads the verified XP resource pack (no manual ZIP hunting).
3. Click **Apply** and approve the UAC prompt. Explorer restarts cleanly into Windows XP Luna.
4. Switch between **Windows XP (Blue)**, **Windows XP (Olive Green)**, and **Windows XP (Silver)** directly in classic Personalization or **Display Properties** — window frames, RetroBar taskbar, and Open-Shell Start Menu stay in sync automatically.
5. Click **Check for updates** inside WinMim at any time to download and install newer versions automatically (WinMim restores default Windows appearance before upgrading and replaces the old version cleanly).
6. To revert cleanly at any time, click **Restore** in WinMim, uninstall WinMim (the uninstaller automatically restores default Windows appearance before removing files), use **WinMim Restore Desktop** from Start, or run:
   ```powershell
   "C:\Program Files\WinMim\WinMim.exe" --restore-theme
   ```

The app supports **English** and **Russian** under **Settings** (restart WinMim after switching language).

## Development

[Build and test](docs/DEVELOPMENT.md) · [Contributing](CONTRIBUTING.md) · [XP Implementation](docs/XP-IMPLEMENTATION.md) · [Screenshots from earlier builds](assets/screenshots/README.md)

Original WinMim code is licensed under [GPL-3.0](LICENSE). Upstream components retain their own [licenses and attribution](THIRD-PARTY-NOTICES.md). WinMim is not affiliated with Microsoft.
