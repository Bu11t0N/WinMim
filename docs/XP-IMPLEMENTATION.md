# Windows XP Mode

[Русский](XP-IMPLEMENTATION.ru.md) · [WinMim on GitHub](https://github.com/Bu11t0N/WinMim)

The Windows XP mode in WinMim 0.1.8 Preview transforms Windows 10 x64 (19041–19045) into an authentic Windows XP environment out of the box, without manually searching for theme files or picking Luna color variants inside WinMim.

> A full apply → Control Panel theme switch → restore cycle in a clean Windows 10 VM should be verified before tagging `v0.1.8`.

## Quick Start (Zero Manual Setup)

1. Install WinMim using **`WinMim-Preview-0.1.8-x64-Setup.exe`** (automatically installs the required Microsoft **.NET 10 Desktop Runtime (x64)** if missing).
2. Launch WinMim **as a standard user (not elevated)**.
3. Select **Windows XP** and click **Prepare Theme**:
   - Downloads and installs **Open-Shell 4.4.198** (official GitHub release, SHA-256 verified)
   - Automatically downloads and imports the verified **Windows XP resource pack** (`WinMim-XP-Pack-0.1.8.zip`, SHA-256 verified via `content/xp/pack-source.json`)
   - Downloads and installs **SecureUxTheme 4.0.0** (reboot Windows once when prompted)
4. After reboot, open WinMim and click **Apply**.
5. To switch between **Windows XP (Blue)**, **Windows XP (Olive Green)**, and **Windows XP (Silver)** — just like on real Windows XP — open **Windows Control Panel → Personalization** (WinMim registers all XP styles as standard `.theme` files in `%LOCALAPPDATA%\Microsoft\Windows\Themes\`).
6. To revert everything cleanly back to Windows 10, click **Restore previous appearance** or run `WinMim.exe --restore-theme`.

## What It Transforms

- **Window frames & visual styles**: `winmim-classic-frames` v0.4.0 (`basicThemed=1`) + `fix-basic-caption-text` + `Luna.msstyles` (Blue), `Homestead.msstyles` (Olive Green), and `Metallic.msstyles` (Silver) via `SecureUxTheme 4.0.0`, all registered in Windows Control Panel Personalization (`WinMim-XP-*.theme`).
- **File Explorer**: `aerexplorer` (no Ribbon, classic title bar, Up button, classic drive grouping, old search, no Quick Access / extra This PC folders), `classic-explorer-treeview` (XP folder pane with gradient header and hot-tracking), `classic-explorer-statusbar`, `syslistview32-enabler`, `old-this-pc-commands`, `legacy-file-copy`, `classic-file-picker-dialog` (XP Open/Save dialogs), and classic menu bar (`AlwaysShowMenus=1`).
- **Desktop**: `classic-desktop-icons` (XP selection rectangle & icon spacing), classic desktop icons (My Computer, My Documents, My Network Places, Recycle Bin), Bliss wallpaper, XP cursors, and XP sound scheme.
- **Taskbar & system tray**: `RetroBar` (`Windows XP Blue` / `Olive Green` / `Silver` with Quick Launch), `win32-tray-clock-experience`, classic Win32 volume slider (`EnableMtcUvc=0`), Win10 Action Center disabled (`DisableNotificationCenter=1`), hidden Search box, Task View button, and People band.
- **Start Menu**: `Open-Shell 4.4.198` two-column XP menu (`Classic2`, `WinMim XP.skin`) localized to RU/EN.
- **Dialogs & Control Panel routing**: native Windows XP `Alt+Tab` (`AltTabSettings=1`), `msg-box-font-fix` (`style=xp`), `eradicate-immersive-menus`, `win7-open-with-dialog`, `settings-to-control-panel`, `win7-legacy-applet-restorer`, and `winmim-shell-behavior` v0.2.0 (routes Settings URIs including Personalization, Themes, Display, Mouse, Power, Region, Accounts, System/About to classic Control Panel applets).

## Optional: Using a Custom XP Resource Pack

Standard users never need this — **Prepare Theme** downloads the complete pack automatically. Advanced users who want to substitute their own custom pack can do so in **Advanced → Components → Replace XP pack (ZIP / manifest.json)…** or via CLI:

```powershell
.\build\cli\AeroForge.Cli.exe xp-import --zip "D:\MyAssets\WinMim-XP-Pack.zip"
.\build\cli\AeroForge.Cli.exe xp-pack-info
```

To build a custom pack from scratch (source binaries are parsed purely as data, never executed):

```powershell
python tools/pack_xp_theme.py --luna "D:\MyAssets\Luna10" --wallpaper "D:\MyAssets\Bliss.jpg" --shell32 "D:\MyAssets\XP\shell32.dll" --user32 "D:\MyAssets\XP\user32.dll" --sounds "D:\MyAssets\XP\Media" --output "$env:LOCALAPPDATA\WinMim\Packs\WindowsXP" --zip "D:\MyAssets\WinMim-XP-Pack.zip"
```
