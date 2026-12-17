# Windows 7 Aero Mode

[Русский](SEVEN-IMPLEMENTATION.ru.md) · [Windows XP Mode](XP-IMPLEMENTATION.md) · [WinMim on GitHub](https://github.com/Bu11t0N/WinMim)

The Windows 7 mode in **WinMim 0.3.3 Preview** transforms Windows 10 x64 (19041–19045) into an authentic **Windows 7 Aero** desktop out of the box without manual file hunting or lab-only blockers. Following WinMim's **native-first** architecture, it combines Windhawk shell hooks (including WinMim's original `winmim-seven-taskbar` `0.2.0` UXTheme taskbar/thumbnail renderer), signed **OpenGlass** DWM Aero glass blur, **SecureUxTheme**, **Open-Shell** (`Win7` style with custom glossy Orb and translucent taskbar), and the curated **Windows 7 Aero Resource Pack (`WinMim-Seven-Pack-0.3.1.zip`)**, with full WAL transaction logging and one-click recovery.

## Quick Start (Zero Manual Setup)

1. Install WinMim using **`WinMim-Preview-0.3.3-x64-Setup.exe`** (automatically installs **Microsoft .NET 10 Desktop Runtime (x64)** if missing and upgrades cleanly in-place).
2. Launch WinMim **as a standard user (not elevated)**.
3. Select **Windows 7** and click **Prepare Theme**:
   - Downloads and installs **Open-Shell 4.4.198** (`StartMenu` + `ClassicExplorer`, SHA-256 verified)
   - Automatically downloads and imports the verified **Windows 7 Aero resource pack** (`WinMim-Seven-Pack-0.3.1.zip`, SHA-256 verified via `content/seven/pack-source.json`) into DWM-readable `%ProgramData%\WinMim\Packs\Windows7`
   - Downloads and installs **SecureUxTheme 4.0.0** (reboot Windows once if prompted)
   - Silently installs and starts **OpenGlass 3.0.2.3749** (`OpenGlassHost` service) for genuine translucent Aero Glass titlebars and window borders
4. Click **Apply** and approve UAC when prompted for `HKLM` system policies (`EnableMtcUvc=0`, `DisableNotificationCenter=1`, `HubMode=1`, and WAL-journaled `HKLM\SOFTWARE\Microsoft\Windows\DWM` OpenGlass Aero settings). WinMim stops Explorer cleanly, clears locked icon caches, starts Windhawk hooks (`winmim-seven-taskbar`), restarts Explorer, and launches `Open-Shell` (`StartMenu.exe`).
5. To revert everything cleanly back to Windows 10 at any time, click **Restore previous appearance** in WinMim, uninstall WinMim, run **WinMim Restore Desktop** from Start, or execute `"C:\Program Files\WinMim\WinMim.exe" --restore-theme`.

## What It Transforms (Native-First Aero Fidelity, WAL-Journaled)

- **Aero Glass DWM & Visual Style**: `OpenGlass 3.0.2.3749` + `W7Aero-Redstone` (`style.msstyles`, `shellstyle.dll`, `.mui`) via `SecureUxTheme 4.0.0`, machine- & user-scope DWM blur/colorization preferences (`GlassType=1`, `RoundRectRadius=12`, `GlassOpacity=49`, `TextGlowMode=1`, `BlurDeviation=30`, `ColorizationGlassReflectionIntensity=100`, Sky Aero `0xC474B8FC`), and `Harmony.jpg` wallpaper.
- **File Explorer & Legacy Dialogs**: `aerexplorer` (Windows 7 command bar, breadcrumb bar, Explorer frame, classic search, hidden Quick Access / extra This PC folders, Libraries & Favorites restored cleanly), `old-this-pc-commands`, `legacy-file-copy` (classic Windows 7 file progress dialog), `win7-open-with-dialog`, `msg-box-font-fix`, and `eradicate-immersive-menus`.
- **Taskbar & Notification Area**: `Open-Shell` translucent glass taskbar (`TaskbarLook=Glass`, `TaskbarBordersV=2,0`, `AutoStart=1`, `StartupDelayInMSec=0`) launched immediately during Apply & logon resume (`--resume-shell`), **Windows 7 Start Orb** (`6805.png`), WinMim's original native GPL-3.0 **`winmim-seven-taskbar`** (`0.2.0`) module rendering glossy `TaskBand2Composited` Aero taskbar buttons & stacked multi-window cards directly from `W7Aero-Redstone` while eliminating the `TaskbandExtendedUI` part-12 close-button glitch and adding Aero Glass borders to `TaskListThumbnailWnd` & `NotifyIconOverflowWindow`, localized `aero-tray` (`composition=aero`), `aero-flyout-fix`, `win32-tray-clock-experience`, `windows-7-clock-spacing`, `classic-taskbar-properties`, `taskbar-show-desktop-button-aero-peek` (`Aero Peek`), `win7-network-flyout-recreation`, `win7-action-center-recreation`, classic Win32 volume (`EnableMtcUvc=0`), and hidden Search box / Task View / People band / Meet Now (`HideSCAMeetNow=1`).
- **Start Menu**: `Open-Shell 4.4.198` (`Win7` / `Windows Aero` skin) localized to RU & EN (`Computer` / `Компьютер`, `Documents`, `Pictures`, `Music`, `Games`, `Control Panel`, `Devices and Printers`, `Default Programs`, `Help and Support`, pinned classic tools).
- **Icons, Cursors & Sounds (`WinMim-Seven-Pack-0.3.1.zip`, 99 verified files)**:
  - **56 resource-only Windows 7 PE icon DLLs** (`imageres.dll`, `shell32.dll`, `pnidui.dll`, `SndVolSSO.dll`, `batmeter.dll`, `stobject.dll`, `basebrd.dll`, `explorerframe.dll`, etc.) redirected cleanly in memory via `icon-resource-redirect` (`allResourceRedirect=1`, covering both `System32`/`SysWOW64` and `.mun` system resources).
  - **13 Windows Aero cursors** (`.cur` & animated `.ani` pointers) applied to `HKCU\Control Panel\Cursors` under scheme name `Windows Aero`.
  - **24 Windows 7 WAV sounds** mapped to all **25** Windows system sound events (`HKCU\AppEvents\Schemes\Apps\...`).
- **Control Panel & Settings Routing**: `winmim-shell-behavior`, `settings-to-control-panel`, and `win7-legacy-applet-restorer` (automatically excludes Windows 11-only `control-panel-revival` on Windows 10 and skips `win7-display-control-panel-restorer` when no separate `display.dll` symbol file is supplied).

## Optional: Building or Importing a Custom Windows 7 Pack

Advanced users can customize their Windows 7 pack via **Advanced → Components → Select Windows 7 pack (ZIP / manifest.json)…** or CLI:

```powershell
python tools\pack_seven_theme.py --style D:\Aero\W7Aero-Redstone --wallpaper D:\Aero\Harmony.jpg --start-button D:\Aero\6805.png --icons D:\Aero\W7Icons --cursors D:\Aero\Cursors --sounds D:\Aero\Media --output D:\Out\Win7Pack --zip D:\Out\WinMim-Seven-Pack.zip
.\build\cli\AeroForge.Cli.exe seven-import --zip "D:\Out\WinMim-Seven-Pack.zip"
.\build\cli\AeroForge.Cli.exe seven-pack-info
```
