<p align="center">
  <img src="assets/branding/WinMim-256.png" width="128" height="128" alt="WinMim 4.0 Preview logo" />
</p>

# WinMim

[Русский](README.ru.md) · [Official Website](https://bu11t0n.github.io/WinMim-Website/) · [Discord](https://discord.gg/9Mk74fDccz) · [Telegram](https://t.me/WinMimProject)

WinMim brings back the authentic look and desktop behavior of classic Windows versions — featuring full **Windows XP Luna** and **Windows 7 Aero** modes — on modern Windows 10 x64, with transactional rollback and clean one-click recovery.

## WinMim 4.0 Preview (Build 400 — `4.0.400`)

[Download WinMim 4.0 Preview (`Setup.exe`)](https://github.com/Bu11t0N/WinMim/releases/tag/v4.0.400) · [Changelog](CHANGELOG.md) · [User Guide](docs/USER-GUIDE.md) · [Windows 7 Mode](docs/SEVEN-IMPLEMENTATION.md) · [Windows XP Mode](docs/XP-IMPLEMENTATION.md) · [Recovery](docs/RECOVERY-AND-TROUBLESHOOTING.md) · [Build & Development](docs/DEVELOPMENT.md)

> WinMim 4.0 marks a change in our versioning scheme, not four skipped major releases. It continues the fourth development cycle (previously planned as 0.4.x) using Major.Minor.Build with a continuously increasing build number. Preview status remains unchanged. This release introduces the refreshed visual identity and updated documentation.

The x64 **`.exe` installer** (`WinMim-Preview-4.0.400-x64-Setup.exe`) features a **Russian/English setup UI**, **Preview disclaimer & Windows Restore Point instructions** (both in the installer and on first launch), checkboxes for **Create a Desktop shortcut** and **Start WinMim when Windows starts**, automatic **.NET 10 Desktop Runtime (x64)** installation, clean in-place upgrades from `0.3.x` (preserved WiX `UpgradeCode`), and an **interactive uninstaller** that restores default Windows appearance and lets you optionally remove **Open-Shell**, **SecureUxTheme**, **OpenGlass**, downloaded packs/cache, and logs/settings. Installing WinMim does not modify your desktop until you click **Apply**.

> **Safety & OS support note:** Both Windows 7 Aero and Windows XP Luna modes work on **Windows 10 x64 (19041–19045)** without lab-VM locks, and every change is tracked in a WAL transaction journal. Because this is still a preview, testing in a VM or creating a restore point first is strongly recommended. **Windows 8** appears in the logo strictly as a historical era (not a ready mode yet), and **Windows 11** is not yet a supported host.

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

WinMim's goal is not to build standalone custom apps stylized like classic Windows, but to **transform native Windows 10 components into their classic counterparts** while preserving modern OS compatibility, full system functionality, and transactional reversibility.

Every change follows this strict priority order:
1. **Restore preserved original Windows code and functionality.**
2. **Modify native Windows components** via resources (`.msstyles`, `shellstyle.dll`, DirectUI `UIFILE`, resource redirection), hooks (Windhawk mods), and OS mechanisms.
3. **Extend native Windows components** to restore lost functionality.
4. **Create custom standalone replacements only when options 1–3 are technically impossible** — never simply because a custom app is easier.

### Classic Frame Research Summary

Local comparison checks against historical references guide WinMim's native-first work (raw research files and extracted OS artwork are never published in this repository):
- **Windows 95 RTM (`4.0.950`) vs Windows 10 (`19044.7807`):** 28 `DrawFrameControl`/`DrawEdge` primitives showed `7965/9648` raw RGB differences, dropping to **`0/9648`** after applying the measured `GetSysColor` palette mapping.
- **Windows 10 vs Microsoft WinPE (`26100.1`, Windows 11 24H2 generation):** `0/9648` differences without recoloring *(note: WinPE is not a full desktop Windows 11 test and does not establish Windows 11 support)*.
- **Windows 8 RTM (`9200`):** archival right-header check matched `3596/3596` pixels after adjusting close button dimensions (`45×20` at right offset `7`).
- **Windows 98 / Me:** archival reference screenshots only (`GUIdebook`).

## Supported Profiles

| Profile | Status in WinMim 4.0 Preview (Build 400) |
| --- | --- |
| **Windows 7** | **One-click Aero Glass mode** on Windows 10 x64 (19041–19045) with full WAL reversibility and zero system DLL replacement. Preserves all `0.3.9` Aero Glass improvements: translucent taskbar & Start Menu with crisp white tray icons (`SystemUsesLightTheme=0`, Sky Aero `GlassColor=0x93652F` / `GlassOpacity=20` / `TaskbarOpacity=22`), 3D/DWM capability hint in `Check()`, fixed taskbar auto-hide persistence (`StuckRects3` + `ABM_SETSTATE`), local light hover previews/Jump Lists (**`winmim-seven-taskbar` `0.7.0`**), cleaned folder context menus preserving Microsoft Defender (**`winmim-shell-behavior` `0.13.0`**), named `WinMim-Windows7.theme`, and `uifile-override`. Uses **`WinMim-Seven-Pack-0.3.1.zip`** (`99` verified files). See [Windows 7 Mode](docs/SEVEN-IMPLEMENTATION.md). |
| **Windows XP** | Full Luna mode (Blue, Olive Green, Silver) on Windows 10 x64 (19041–19045), powered by the **Windows XP SP3 Resource Pack (`WinMim-XP-Pack-0.2.9.zip`)**. Uses the **native Windows Control Panel** (`control.exe`, `10 XP categories`, `75×75` Classic View grid in `UIFILE 24`), XP **Standard Buttons** toolbar & single-pane Explorer (`UIFILE 3`/`6`/`19`/`20`), and the glossy `42px` Start Menu footer bar (**`winmim-shell-behavior` `0.13.0`**). See [Windows XP Mode](docs/XP-IMPLEMENTATION.md). |
| **Windows 95 / Classic** | Experimental classic profiles with Open-Shell and RetroBar. |
| **Windows 8 / 8.1** | Not implemented yet (represented in the 4-era logo as a historical reference only). |
| **Windows 11** | Not supported yet. |

## Quick Start

1. Run **`WinMim-Preview-4.0.400-x64-Setup.exe`** (it automatically installs `.NET 10 Desktop Runtime (x64)` if needed and upgrades cleanly from `0.3.x`).
2. Open **WinMim Preview** from Start, select **Windows 7** or **Windows XP**, and click **Apply** — WinMim automatically installs Open-Shell, SecureUxTheme, OpenGlass (for Windows 7), downloads the verified resource pack, switches away from any previous WinMim theme, and applies the appearance in one flow. Approve the UAC prompt when asked.
3. Switch between **Windows XP (Blue)**, **Windows XP (Olive Green)**, and **Windows XP (Silver)** directly in classic Personalization or **Display Properties** — window frames, RetroBar taskbar, and Open-Shell Start Menu stay in sync automatically.
4. Click **Check for updates** inside WinMim at any time to download and install newer versions automatically (WinMim restores default Windows appearance before upgrading and replaces the old version cleanly).
5. To revert cleanly at any time, click **Restore** in WinMim, uninstall WinMim (the uninstaller automatically restores default Windows appearance before removing files), use **WinMim Restore Desktop** from Start, or run:
   ```powershell
   "C:\Program Files\WinMim\WinMim.exe" --restore-theme
   ```

The app supports **English** and **Russian** under **Settings** (restart WinMim after switching language).

## Visual Identity Note

The `04B` WinMim logo (`assets/branding/WinMim.png`, `WinMim-256.png`, `WinMim.ico`) combines four AI-generated interior color textures with clean-room procedural window frames rendered in code from measured proportions (exact `1 px` transparent cross gap at `256×256` / `4 px` at `1024×1024`). No extracted Microsoft OS bitmaps or artwork are distributed in the logo assets.

## Community & Links

- **Official Website:** [bu11t0n.github.io/WinMim-Website](https://bu11t0n.github.io/WinMim-Website/) ([Русская версия](https://bu11t0n.github.io/WinMim-Website/ru/))
- **GitHub:** [Bu11t0N/WinMim](https://github.com/Bu11t0N/WinMim) · [Report a bug](https://github.com/Bu11t0N/WinMim/issues)
- **Discord:** [discord.gg/9Mk74fDccz](https://discord.gg/9Mk74fDccz)
- **Telegram:** [t.me/WinMimProject](https://t.me/WinMimProject)

## Development

[Build and test](docs/DEVELOPMENT.md) · [Contributing](CONTRIBUTING.md) · [CLI Reference](docs/CLI-REFERENCE.md) · [Windows 7 Implementation](docs/SEVEN-IMPLEMENTATION.md) · [XP Implementation](docs/XP-IMPLEMENTATION.md) · [Screenshots from earlier builds](assets/screenshots/README.md)

Original WinMim code is licensed under [GPL-3.0](LICENSE). Upstream components retain their own [licenses and attribution](THIRD-PARTY-NOTICES.md). WinMim is not affiliated with Microsoft.
