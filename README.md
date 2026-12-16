# WinMim

[Русский](README.ru.md)

WinMim brings back the authentic look and desktop behavior of classic Windows versions — led by a full **Windows XP Luna** mode — on modern Windows 10 x64, with transactional rollback and clean one-click recovery.

## Preview 0.3.0

[Download Preview 0.3.0 (`Setup.exe`)](https://github.com/Bu11t0N/WinMim/releases/tag/v0.3.0) · [Changelog](CHANGELOG.md) · [XP Implementation Details](docs/XP-IMPLEMENTATION.md) · [Build & Development](docs/DEVELOPMENT.md)

The x64 **`.exe` installer** (`WinMim-Preview-0.3.0-x64-Setup.exe`) automatically downloads and installs **.NET 10 Desktop Runtime (x64)** if it is missing, cleanly upgrades and replaces any previous WinMim version in-place, **automatically restores default Windows appearance when uninstalling WinMim**, displays the new **4-era Windows logo application icon**, and includes a built-in **Check for updates** updater directly inside the app (supports prerelease and stable GitHub releases, checks up to 30 recent releases, handles GitHub API rate limits cleanly, restores default Windows appearance before updating without mid-restore cancellation races, cleans up partial `.part` downloads and old installers/packs, and launches the MajorUpgrade setup). Installing WinMim does not modify your desktop until you click **Apply**.

> **Safety note:** Windows XP mode works on Windows 10 x64 (19041–19045) without lab-VM locks, and every change is tracked in a WAL transaction journal. Version **0.3.0** significantly hardens **Restore / Rollback** reliability (preventing Explorer/Control Panel/Open-Shell runtime edits, locked `.skin`/`.exe`/mirror files, or missing original wallpapers from blocking recovery). Because this is still a preview, testing in a VM or creating a restore point first is strongly recommended. Windows 11 is not yet a supported host.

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

| Profile | Status in 0.3.0 Preview |
| --- | --- |
| **Windows XP** | Full Luna mode (Blue, Olive Green, Silver) on Windows 10 x64 (19041–19045), powered by the **Windows XP SP3 Resource Pack (`WinMim-XP-Pack-0.2.9.zip`)**. Uses the **native Windows Control Panel** (`control.exe` / `shell:::{26EE0668-A00A-44D7-9371-BEB064C98683}`) with XP SP3 layout parity (`10 XP categories`, `75×75` Classic View grid in `UIFILE 24`), XP **Standard Buttons** toolbar & single-pane Explorer (`UIFILE 3`/`6`/`19`/`20`), and the glossy `42px` Start Menu footer bar (`winmim-shell-behavior` `0.8.0`). In **0.3.0**, **Restore / Rollback** accepts legitimate OS/Explorer/Open-Shell runtime changes (`ShowedToolbar`, `PageSpaceControlSizer`, `AllItemsIconView`, `StartupPage`, `IconSize`, `VisualStyle` under `WinMimXP` even during elevation/offline recovery), retires locked `.skin`/RetroBar/themes-mirror binaries cleanly, and falls back gracefully if an original pre-WinMim wallpaper or visual style was later deleted. |
| **Windows 95 / Classic** | Experimental classic profiles with Open-Shell and RetroBar. |
| **Windows 7** | Experimental. Requires additional external visual resources not bundled with WinMim. |

## Quick Start

1. Run **`WinMim-Preview-0.3.0-x64-Setup.exe`** (it automatically installs `.NET 10 Desktop Runtime (x64)` if needed).
2. Open **WinMim Preview** from Start, select **Windows XP**, and click **Prepare Theme** — WinMim automatically installs Open-Shell, SecureUxTheme, and downloads the verified XP resource pack (`WinMim-XP-Pack-0.2.9.zip`, no manual ZIP hunting).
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
