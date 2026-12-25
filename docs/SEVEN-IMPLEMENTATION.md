# Windows 7 Aero Mode

[Русский](SEVEN-IMPLEMENTATION.ru.md) · [Windows XP Mode](XP-IMPLEMENTATION.md) · [WinMim on GitHub](https://github.com/Bu11t0N/WinMim)

The Windows 7 mode in **WinMim 4.0 Preview (Build 400 — `4.0.400`)** transforms Windows 10 x64 (19041–19045) into an authentic **Windows 7 Aero** desktop out of the box in a single **Select Theme → Apply** workflow. Following WinMim's **native-first** architecture, it combines Windhawk shell hooks (including WinMim's original **`winmim-seven-taskbar` `0.7.0`** and **`winmim-shell-behavior` `0.13.0`**, plus `uifile-override`), signed **OpenGlass** DWM Aero glass blur, **SecureUxTheme**, **Open-Shell** (`Win7` style with custom glossy Orb and translucent taskbar), and the curated **Windows 7 Aero Resource Pack (`WinMim-Seven-Pack-0.3.1.zip`)**, with full WAL transaction logging, end-to-end diagnostic logs, and one-click recovery.

## Quick Start (One-Click Flow)

1. Install WinMim using **`WinMim-Preview-4.0.400-x64-Setup.exe`** (automatically installs **Microsoft .NET 10 Desktop Runtime (x64)** if missing and upgrades cleanly from `0.3.x`).
2. Launch WinMim **as a standard user (not elevated)**.
3. Select **Windows 7** and click **Apply** — WinMim automatically:
   - Restores any previously active conflicting WinMim theme (if switching from XP/Classic)
   - Downloads and installs **Open-Shell 4.4.198** (`StartMenu` + `ClassicExplorer`, SHA-256 verified)
   - Downloads and imports the verified **Windows 7 Aero resource pack** (`WinMim-Seven-Pack-0.3.1.zip`, SHA-256 verified via `content/seven/pack-source.json`) into DWM-readable `%ProgramData%\WinMim\Packs\Windows7`
   - Downloads and installs **SecureUxTheme 4.0.0** (reboot Windows once if prompted)
   - Silently installs and starts **OpenGlass 3.0.2.3749** (`OpenGlassHost` service) for genuine translucent Aero Glass titlebars and window borders
   - Prompts once for UAC to apply `HKLM` system policies (`EnableMtcUvc=0`, `DisableNotificationCenter=1`, `HubMode=1`, `HideSCAMeetNow=1`, and WAL-journaled `HKLM\SOFTWARE\Microsoft\Windows\DWM` OpenGlass Aero settings), then restarts Explorer and launches `Open-Shell` (`StartMenu.exe`).
4. To revert everything cleanly back to Windows 10 at any time, click **Restore previous appearance** in WinMim, uninstall WinMim, run **WinMim Restore Desktop** from Start, or execute `"C:\Program Files\WinMim\WinMim.exe" --restore-theme`.

## What It Transforms (Native-First Aero Fidelity, WAL-Journaled)

- **Aero Glass DWM & Visual Style**: `OpenGlass 3.0.2.3749` + `W7Aero-Redstone` (`style.msstyles`, `shellstyle.dll`, `.mui`) via `SecureUxTheme 4.0.0`, shared machine- & user-scope DWM blur/colorization defaults (`OpenGlassDwmDefaults`: `GlassType=1`, `RoundRectRadius=12`, `GlassOpacity=49`, `TextGlowMode=1`, `BlurDeviation=30`, `ColorizationGlassReflectionIntensity=15`, Sky Aero `0xC474B8FC`), `SystemUsesLightTheme=0` so taskbar blur & white tray icons remain crisp (while `winmim-seven-taskbar` `0.7.0` styles flyouts light locally), WAL-journaled `Assets/WinMim-Windows7.theme` + `CurrentTheme`, and `Harmony.jpg` wallpaper (preserving its original filename). Hardware 3D acceleration is required in VMs for live DWM blur (`SevenSetup.Check` warns non-blockingly if software rendering is detected).
- **File Explorer & Legacy Dialogs**: `aerexplorer` (Windows 7 command bar, breadcrumb bar, Explorer frame, classic search, hidden Quick Access / extra This PC folders, Libraries & Favorites restored cleanly), reversible `HKCU\Software\Microsoft\Windows\CurrentVersion\Ext\Settings` `Flags=1` isolation disabling Open-Shell's `Classic Explorer Bar` (`{553891B7-A0D5-4526-BE18-D3CE461D6310}`) and `ExplorerBHO Class` (`{449D0D6E-2412-4E61-B68F-1CB625CD9E52}`) in Windows 7 mode without affecting XP mode, `old-this-pc-commands`, `legacy-file-copy` (classic Windows 7 file progress dialog), `win7-open-with-dialog` (`darkMode=light`), `msg-box-font-fix`, and `eradicate-immersive-menus`.
- **Taskbar & Notification Area**: `Open-Shell` translucent glass taskbar (`TaskbarLook=Glass`, `TaskbarBordersV=2,0`, `AutoStart=1`, `StartupDelayInMSec=0`) launched immediately during Apply & logon resume (`--resume-shell`), **Windows 7 Start Orb** (`6805.png`), WinMim's original native GPL-3.0 **`winmim-seven-taskbar`** (`0.7.0`) module rendering glossy `TaskBand2Composited` Aero taskbar buttons & stacked multi-window cards directly from `W7Aero-Redstone`, suppressing `TaskbandExtendedUI` part-12 close-button glitches via `OpenThemeData`/`OpenThemeDataEx`/`OpenThemeDataForDpi`, keeping layered `TaskListThumbnailWnd` free of `WS_THICKFRAME` edge slivers, applying the rounded Aero Glass frame to `NotifyIconOverflowWindow`, and drawing a clickable localized `Customize...` / `Настроить...` footer link fallback (`RGB(0, 84, 180)` hover without erasing Aero background) when `aero-tray` has not created a `SysLink` child; localized `aero-tray` (`composition=aero`), `aero-flyout-fix`, `win32-tray-clock-experience`, `windows-7-clock-spacing`, `classic-taskbar-properties`, `taskbar-show-desktop-button-aero-peek` (`Aero Peek`), `win7-network-flyout-recreation`, `win7-action-center-recreation`, classic Win32 volume (`EnableMtcUvc=0`), and hidden Search box / Task View / People band / Meet Now (`HKLM\...\Policies\Explorer | HideSCAMeetNow=1`).
- **Start Menu**: `Open-Shell 4.4.198` (`Win7` / `Windows Aero` skin) localized to RU & EN (`Computer` / `Компьютер`, `Documents`, `Pictures`, `Music`, `Games`, `Control Panel`, `Devices and Printers`, `Default Programs`, `Help and Support`, pinned classic tools).
- **Icons, Cursors & Sounds (`WinMim-Seven-Pack-0.3.1.zip`, 99 verified files)**:
  - **56 resource-only Windows 7 PE icon DLLs** (`imageres.dll`, `shell32.dll`, `pnidui.dll`, `SndVolSSO.dll`, `batmeter.dll`, `stobject.dll`, `basebrd.dll`, `explorerframe.dll`, etc.) redirected cleanly in memory via `icon-resource-redirect` (`allResourceRedirect=1`, covering both `System32`/`SysWOW64` and `.mun` system resources).
  - **13 Windows Aero cursors** (`.cur` & animated `.ani` pointers) applied to `HKCU\Control Panel\Cursors` under scheme name `Windows Aero`.
  - **24 Windows 7 WAV sounds** mapped to all **25** Windows system sound events (`HKCU\AppEvents\Schemes\Apps\...`).
- **Control Panel & Settings Routing**: `winmim-shell-behavior` (`0.13.0`, cleaning taskbar menus in both `TrackPopupMenu` and `TrackPopupMenuEx` hooks, gating XP `ThemeWatcherMain` to XP mode only, plus in-process `SHOpenWithDialog` helper), `settings-to-control-panel` (`RedirectDisplayPages=1` when no external `display.dll` is configured), and `win7-legacy-applet-restorer` (`inlinePersonalizationNavigation=1`; excludes Windows 11-only `control-panel-revival` on Windows 10 and skips `win7-display-control-panel-restorer` when no separate `display.dll` is supplied).

## Known Minor Items (`4.0.400 Preview` — Planned Next)

- Hover taskbar thumbnails (`19`) and Jump Lists (`20`) render with clean top/left edges (no close-bar or ~15px left sliver artifacts), but remain dark translucent charcoal while `SystemUsesLightTheme=0` keeps the taskbar glass and white tray icons crisp.
- Personalization (`23`) still displays the unsaved theme label (`Несохраненная тема`) and white left task pane because `themecpl.dll` only matches named themes located under `%LOCALAPPDATA%\Microsoft\Windows\Themes` and `W7Aero-Redstone`'s `shellstyle.dll` lacks the Win7 Personalization blue-pane `UIFILE`.
- Windows 7 Alt+Tab (`09`), full Explorer wording/command-bar tweaks (`04`, `05`, `16`), and Control Panel category task links (`07`) remain candidates for `0.4.0`.
- Out-of-process Windows 10 `OpenWith.exe` invoked via COM/AppInfo can still show the modern UWP picker for unassociated extensions.
- Explorer windows launched as separate processes (`explorer.exe <path>` via CLI while `SeparateProcess=0`) can occasionally bypass `aerexplorer` until opened through the main desktop shell (Start Menu / taskbar).

## Optional: Building or Importing a Custom Windows 7 Pack

Advanced users can customize their Windows 7 pack via **Advanced → Components → Select Windows 7 pack (ZIP / manifest.json)…** or CLI:

```powershell
python tools\pack_seven_theme.py --style D:\Aero\W7Aero-Redstone --wallpaper D:\Aero\Harmony.jpg --start-button D:\Aero\6805.png --icons D:\Aero\W7Icons --cursors D:\Aero\Cursors --sounds D:\Aero\Media --output D:\Out\Win7Pack --zip D:\Out\WinMim-Seven-Pack.zip
.\build\cli\AeroForge.Cli.exe seven-import --zip "D:\Out\WinMim-Seven-Pack.zip"
.\build\cli\AeroForge.Cli.exe seven-pack-info
```
