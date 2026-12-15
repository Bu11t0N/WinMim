# WinMim

[Русский](README.ru.md)

WinMim brings back the authentic look and desktop behavior of classic Windows versions — led by a full **Windows XP Luna** mode — on modern Windows 10 x64, with transactional rollback and clean one-click recovery.

## Preview 0.2.8

[Download Preview 0.2.8 (`Setup.exe`)](https://github.com/Bu11t0N/WinMim/releases/tag/v0.2.8) · [Changelog](CHANGELOG.md) · [XP Implementation Details](docs/XP-IMPLEMENTATION.md)

The x64 **`.exe` installer** (`WinMim-Preview-0.2.8-x64-Setup.exe`) automatically downloads and installs **.NET 10 Desktop Runtime (x64)** if it is missing, cleanly upgrades and replaces any previous WinMim version in-place, **automatically restores default Windows appearance when uninstalling WinMim**, and includes a built-in **Check for updates** updater directly inside the app (supports both prerelease and stable GitHub releases, restores default Windows appearance before updating to prevent conflicts, and sweeps old cached installers/packs from disk). Installing WinMim does not modify your desktop until you click **Apply**.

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

## Architecture & Native-First Principles

WinMim's goal is not to build standalone custom apps stylized like classic Windows, but to **transform native Windows 10/11 components into their classic counterparts** while preserving modern OS compatibility, full system functionality, and transactional reversibility.

Every change follows this strict priority order:
1. **Restore preserved original Windows code and functionality.**
2. **Modify native Windows components** via resources (`.msstyles`, `shellstyle.dll`, DirectUI `UIFILE`, resource redirection), hooks (Windhawk mods), and OS mechanisms.
3. **Extend native Windows components** to restore lost functionality.
4. **Create custom standalone replacements only when options 1–3 are technically impossible** — never simply because a custom app is easier.

## Supported Profiles

| Profile | Status in 0.2.8 Preview |
| --- | --- |
| **Windows XP** | Full Luna mode (Blue, Olive Green, Silver) on Windows 10 x64 (19041–19045). Uses the **native Windows Control Panel** directly (`control.exe` / `shell:::{26EE0668-A00A-44D7-9371-BEB064C98683}`, with no duplicate custom Control Panel), transformed via bilingual (`RU` + `EN`) DirectUI `UIFILE` resources (`17`, `18`, `23`, `24` + Explorer task panes `3`–`6`, `19`–`21`): **10 authentic Windows XP categories** with genuine `48×48` XP SP3 icons (`WinMim-XP-Pack-0.2.8.zip`), view-specific left task panes (only `Switch to Classic View` in Category View, only `Switch to Category View` in Classic View), and pure white background with crisp black labels in Classic View. Includes an authentic **Windows XP Start Menu** (compact right column, vibrant orange header divider across Blue/Olive/Silver, `All Programs` without Win95 folder icon, `My Recent Documents`, `NOEXPAND` right-column items, and native `Log Off` + `Turn Off Computer` buttons drawn on the `38px` glossy Luna footer bar via `winmim-shell-behavior`), authentic 3D XP SP3 tray icons (`pnidui.dll`, `SndVolSSO.dll`, `stobject.dll` via `.mun` Resource Redirect), automatic Open-Shell `ClassicExplorer` toolbar installation & activation, `winver` XP Professional banner, uniform XP Luna window frames, live RetroBar + Open-Shell synchronization, XP Shutdown/Log Off and 5-tab Display Properties dialogs, built-in updater, and verified conflict-free Restore (also runs automatically on uninstall). |
| **Windows 95 / Classic** | Experimental classic profiles with Open-Shell and RetroBar. |
| **Windows 7** | Experimental. Requires additional external visual resources not bundled with WinMim. |

## Quick Start

1. Run **`WinMim-Preview-0.2.8-x64-Setup.exe`** (it automatically installs `.NET 10 Desktop Runtime (x64)` if needed).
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
