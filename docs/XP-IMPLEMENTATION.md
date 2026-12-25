# Windows XP Mode

[Русский](XP-IMPLEMENTATION.ru.md) · [WinMim on GitHub](https://github.com/Bu11t0N/WinMim)

The Windows XP mode in **WinMim 4.0 Preview (Build 400 — `4.0.400`)** transforms Windows 10 x64 (19041–19045) into an authentic Windows XP environment out of the box, following WinMim's **native-first** architecture: transforming native Windows components (`control.exe`, Explorer, Desktop, Open-Shell, RetroBar, SecureUxTheme) with full transactional WAL journaling and one-click recovery.

## Quick Start (Zero Manual Setup)

1. Install WinMim using **`WinMim-Preview-4.0.400-x64-Setup.exe`** (automatically downloads and installs **Microsoft .NET 10 Desktop Runtime (x64)** if missing, upgrades any older `0.3.x` WinMim version cleanly in-place, and restores default Windows appearance before uninstalling).
2. Launch WinMim **as a standard user (not elevated)**.
3. Select **Windows XP** and click **Prepare Theme**:
   - Downloads and installs **Open-Shell 4.4.198** (`StartMenu` + `ClassicExplorer`, SHA-256 verified)
   - Automatically downloads and imports the verified **Windows XP SP3 resource pack** (`WinMim-XP-Pack-0.2.9.zip`, SHA-256 verified via `content/xp/pack-source.json`) into DWM-readable `%ProgramData%\WinMim\Packs\WindowsXP` (mirrored to `%SystemRoot%\Resources\Themes\WinMimXP` on Apply)
   - Downloads and installs **SecureUxTheme 4.0.0** (reboot Windows once when prompted)
4. After reboot, open WinMim and click **Apply** (approve UAC when prompted for `HKLM` and `%SystemRoot%\Resources\Themes\WinMimXP`).
5. To switch between **Windows XP (Blue)**, **Windows XP (Olive Green)**, and **Windows XP (Silver)** — just like on real Windows XP — open **Control Panel → Personalization** (`shell:::{ED834ED6-4B5A-4bfe-8F11-A626DCB6A921}`) or **Display Properties**: window frames, RetroBar taskbar color, and Open-Shell Start Menu skin all switch together automatically.
6. To revert everything cleanly back to Windows 10 at any time, click **Restore previous appearance** in WinMim, uninstall WinMim, run **WinMim Restore Desktop** from Start, or run:
   ```powershell
   "C:\Program Files\WinMim\WinMim.exe" --restore-theme
   ```

## What It Transforms

- **Window frames & visual styles**: `winmim-classic-frames` v0.5.0 (`basicThemed=1`) + `fix-basic-caption-text` + `Luna.msstyles` (Blue), `Homestead.msstyles` (Olive Green), and `Metallic.msstyles` (Silver) via `SecureUxTheme 4.0.0`, all registered in Windows Control Panel Personalization (`WinMim-XP-*.theme`).
- **Native Control Panel (`control.exe`)**: primary Control Panel directly powered by OS DirectUI `UIFILE 17/18/23/24` resources (`Resources/shell32.dll` + `Luna/Shell/NormalColor/shellstyle.dll`, RU `1049` & EN `1033`), displaying **10 authentic XP categories** with `48×48` XP SP3 icons (`3901`–`3910`), view-specific left task panes, and a true **75×75 white icon grid** in Classic View (`UIFILE 24`).
- **File Explorer**: `aerexplorer` (no Ribbon, classic title bar, Up button, classic drive grouping, old search, hidden Quick Access / extra This PC folders), `classic-explorer-treeview`, `syslistview32-enabler`, `old-this-pc-commands`, `legacy-file-copy`, `classic-file-picker-dialog` (XP Open/Save dialogs), hidden-by-default modern Navigation Pane (`PageSpaceControlSizer`, toggled natively by **Folders**), user-controlled status bar (`View → Status Bar`), classic menu bar (`AlwaysShowMenus=1`), XP `Other Places` task pane (`UIFILE 3`/`6`/`19`/`20`), and Open-Shell **Standard Buttons** toolbar with authentic XP SP3 `shell32.dll` icons.
- **Desktop & system icons**: `classic-desktop-icons` (XP selection rectangle & `32×32` grid), `icon-resource-redirect` (`allResourceRedirect=1` with `.mun` redirection for `imageres.dll`, `shell32.dll`, `pnidui.dll`, `SndVolSSO.dll`, `stobject.dll`, `basebrd.dll`), My Computer / My Documents / My Network Places / Recycle Bin icons, Bliss wallpaper, XP cursors, and XP sound scheme.
- **Taskbar & system tray**: `RetroBar` (`Windows XP Blue` / `Olive Green` / `Silver`), `win32-tray-clock-experience`, genuine XP SP3 tray icons, classic Win32 volume slider (`EnableMtcUvc=0`), Win10 Action Center disabled (`DisableNotificationCenter=1`), hidden Search box, Task View button, and People band.
- **Start Menu**: `Open-Shell 4.4.198` two-column XP menu (`Classic2`, `WinMim XP.skin`, RU/EN localization) extended by `winmim-shell-behavior` `0.13.0` to render the `42px` glossy Luna footer bar with `24×24` **Log Off** (`--xp-logoff`) and **Turn Off Computer** (`--xp-shutdown`) buttons, `Set Program Access and Defaults`, genuine XP SP3 icons, and auto-pinned real default browser & e-mail client.
- **Dialogs & system routing**: native Windows XP `Alt+Tab` (`AltTabSettings=1`), `msg-box-font-fix` (`style=xp`), `eradicate-immersive-menus`, `win7-open-with-dialog`, `winmim-classic-winver`, `settings-to-control-panel`, `win7-legacy-applet-restorer`, authentic 5-tab **Display Properties** (`--display-properties`), and `winmim-shell-behavior` `0.13.0` (`ms-settings:` routing to native `control.exe` applets).

## Transactional Rollback & Recovery (`4.0.400`)

WinMim records before/after snapshots for every file, registry value, visual style, wallpaper, font metric, and elevated `HKLM` / `%SystemRoot%\Resources\Themes\WinMimXP` mirror change in WAL journals under `%LOCALAPPDATA%\AeroForge` and `%ProgramData%\WinMim`:

- **Runtime-mutated OS keys accepted cleanly on Restore**: normal Explorer, Control Panel, and Open-Shell activity (`ShowedToolbar`, `ShowedStyle2`, `PageSpaceControlSizer`, `AllItemsIconView`, `StartupPage`, `IconSize`, `ShowStatusBar`, XP theme switching between Blue/Olive Green/Silver) is recognized automatically by `XpThemesCatalog` instead of triggering false `Conflict` errors.
- **Locked PE binary & `.skin` retirement**: if a mapped file (`windhawk*.dll`, `*.whl`, `*.msstyles`, `*.mui`, `.skin`, `RetroBar.exe`, or `WinMimXP` mirror DLLs) is briefly held by a process during restore, `WindowsBackend` retires it to a quarantine folder and cleans it up after unload/startup.
- **Missing pre-WinMim wallpaper/style fallback**: if the user's pre-WinMim temporary/deleted wallpaper or visual style no longer exists on disk during restore, `DesktopBackend` falls back safely to Windows stock `img0.jpg`/solid color and `aero.msstyles`.
- **Automatic cleanup**: uninstalling WinMim or updating via **Check for updates** restores default Windows appearance automatically before removing/replacing files.

## Optional: Using a Custom XP Resource Pack

Standard users never need this — **Prepare Theme** downloads the complete `WinMim-XP-Pack-0.2.9.zip` pack automatically. Advanced users who want to substitute their own custom pack can do so in **Advanced → Components → Select XP pack (ZIP / manifest.json)…** or via CLI:

```powershell
.\build\cli\AeroForge.Cli.exe xp-import --zip "D:\MyAssets\WinMim-XP-Pack.zip"
.\build\cli\AeroForge.Cli.exe xp-pack-info
```

To build a custom pack from scratch (source binaries are parsed purely as data, never executed):

```powershell
python tools/pack_xp_theme.py --luna "D:\MyAssets\Luna10" --wallpaper "D:\MyAssets\Bliss.jpg" --shell32 "D:\MyAssets\XP\shell32.dll" --user32 "D:\MyAssets\XP\user32.dll" --sounds "D:\MyAssets\XP\Media" --output "$env:LOCALAPPDATA\WinMim\Packs\WindowsXP" --zip "D:\MyAssets\WinMim-XP-Pack.zip"
```
