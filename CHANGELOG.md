# Changelog

[Русский](CHANGELOG.ru.md)

## 0.2.6 Preview

- Replaced tray icons with **100% genuine 3D Windows XP SP3 icons** extracted directly from Windows XP SP3 (`WinXP_Ru.esd`: `stobject.dll`, `netshell.dll`, `xpsp2res.dll`, `mmsys.cpl`) into `WinMim-XP-Pack-0.2.6.zip`: `pnidui.dll` (43 network / Wi-Fi / signal / globe states), `SndVolSSO.dll` (13 metallic XP speaker, muted, and mic icons), and `stobject.dll` (29 battery, Safely Remove Hardware green arrow, and indicator icons).
- Fixed Windows 10 white tray icon fallback in `icon-resource-redirect`: `ProfilePlanner` now enables `allResourceRedirect=1` for `windowsxp`, and `PrivateIconPack` also maps `%SystemRoot%\SystemResources\<target>.mun` alongside `System32`/`SysWOW64` so `LoadIconWithScaleDown` and `.mun` resource lookups resolve XP icons cleanly.
- Fixed Windows XP Control Panel (`XpControlPanelForm`) falling back to Windows 10 icons: it now resolves `XpThemePack.TryReadDefault(...)?.IconPackDirectory` first so Category View and Classic View display genuine Windows XP icons immediately.
- Added automatic XP pack upgrade detection (`XpThemePack.NeedsOfficialPackUpdate`): when `pack-source.json` ships a new pack hash, `ThemePreparation` automatically downloads and imports `WinMim-XP-Pack-0.2.6.zip` cleanly.

## 0.2.5 Preview

- Added authentic **Windows XP Control Panel** (`XpControlPanelForm`, launched via `--control-panel`):
  - Exact XP Category View (`Pick a category` across all 10 XP categories with verified XP resource icons, `Switch to Classic View` / `See Also` collapsible Luna task pane, category sub-pages with `Pick a task...` and `or pick a Control Panel icon`, live search filter, Back/Forward/Up navigation, and subtle bottom-right checkmark watermark) plus full `Classic View` (`Large Icons`, `Small Icons`, `List`, `Details`, dynamic `*.cpl` discovery, and `Details` sidebar card).
  - Live adaptation to all three Luna color schemes (**Blue**, **Olive Green**, **Silver**) using active visual style detection and `UserPreferenceChanged`.
  - Wired Start Menu **Control Panel** (`Classic95Profile.cs`) and upgraded `winmim-shell-behavior` (`0.5.0`) with `useXpControlPanel=1` for `windowsxp` to route `control` / `control.exe` and root Control Panel `shell:::{...}` openings to XP Control Panel without affecting sub-applets (`*.cpl`, `/name ...`) or Personalization/Display routes.

## 0.2.4 Preview

- Fixed HTTP `404 (Not Found)` error when clicking **Check for updates**: GitHub's `/releases/latest` endpoint returns 404 when all published releases are marked as `prerelease` (Preview). `AppUpdater` now queries `/repos/Bu11t0N/WinMim/releases?per_page=10`, skips drafts, and selects the highest published version (prerelease or stable) with a verified `WinMim-Preview-*-x64-Setup.exe` asset.
- Added a clickable GitHub repository link (`https://github.com/Bu11t0N/WinMim`) on the **About** tab in WinMim so the repository page can be opened directly in one click.

## 0.2.3 Preview

- Fixed recurring `Access to the path ... windhawk.dll / libc++.whl / libunwind.whl is denied` errors during **Restore**: `WindowsBackend` now retries transient deletes and seamlessly retires any still-mapped engine or resource PE image (`windhawk.dll`, `libc++.whl`, `libunwind.whl`, `*.dll`, `*.msstyles`, `*.mui`, `windhawk*.exe`) via rename into `Data/Engine/Retired/` on both rollback and overwrite, while `ShellHost.StopAsync()` waits for `windhawk-x64-helper.exe` and gives injected processes a settle window to unload cleanly. Retired files are automatically swept on Restore and startup.
- Added automatic **Restore default Windows appearance on Uninstall**: the WiX installer now invokes silent `WinMim.exe --uninstall-restore` before removing files (`REMOVE="ALL"`), cleanly restoring XP / Classic / Seven appearance, `HKLM` policies, and `%SystemRoot%\Resources\Themes\WinMimXP` without extra UAC prompts or popups before uninstalling WinMim.

## 0.2.2 Preview

- Fixed inconsistent wide Vista/DWM close buttons on WPF/dialog windows (such as RetroBar Properties): updated `winmim-classic-frames` (`0.5.0`) to call `SWP_FRAMECHANGED` on all transitioned windows, added a safe session-wide cross-process frame observer in Explorer for non-UWP captioned windows, and allowed `winmim-classic-frames` / `fix-basic-caption-text` to style `RetroBar.exe` dialog windows.
- Added built-in in-app updater (**Check for updates**): checks GitHub Releases, downloads `WinMim-Preview-*-x64-Setup.exe` with live progress and PE verification, automatically restores default Windows appearance before updating to prevent conflicts, launches the MajorUpgrade `.exe` installer to replace the previous version cleanly, and sweeps old cached installers and superseded XP pack ZIPs on startup so old versions never pile up on disk.

## 0.2.1 Preview

- Added authentic 3D Windows XP tray icon libraries (`pnidui.dll` with 43 network icons and `SndVolSSO.dll` with 13 speaker/mute icons) to `WinMim-XP-Pack-0.2.1.zip`.
- Added native `winmim-classic-winver` Windhawk module (`GPL-3.0`, zero external symbol dependencies) displaying classic Windows XP physical memory availability in `winver.exe` (RU & EN).
- Upgraded `WinMim XP.skin` with a full 38px glossy Luna bottom footer bar across all three color schemes (Blue, Olive Green, Silver).
- Enabled Open-Shell `ClassicExplorer` (`ADDLOCAL=StartMenu,ClassicExplorer`) and journaled classic XP Standard Buttons toolbar settings (`Up`, `Cut`, `Copy`, `Paste`, `Delete`, `Properties`, `Tiles`, `Icons`, `List`, `Details`) with full Restore rollback.

## 0.2.0 Preview

- Added authentic Windows XP **Turn off computer** (`--xp-shutdown`) and **Log Off Windows** (`--xp-logoff`) dialogs with desaturated desktop backdrop, wired to Start Menu with separate XP amber key (`logoff.ico`) and red power (`shutdown.ico`) icons.
- Added authentic 5-tab Windows XP **Display Properties** (`--display-properties`) and routed `ms-settings:display` to it so Display Settings never leak into modern Windows 10 UWP Settings.
- Upgraded `WinMim-XP-Pack-0.2.0.zip` to full resource-only XP icon libraries (`335` icons in `imageres.dll`, `329` icons in `shell32.dll`) plus a Windows XP Professional `basebrd.dll` banner for `winver.exe`, with automatic Explorer icon cache refresh on Apply and Restore.
- Set 32×32 XP desktop icon grid, Classic Control Panel icon view, and XP-default hidden Quick Launch (all journaled and cleanly reverted on Restore).

## 0.1.9 Preview

- Fixed XP Restore conflicts after switching between Blue, Olive Green, and Silver in Control Panel.
- Added WAL-journaled `%SystemRoot%\Resources\Themes\WinMimXP\` mirror for true 1-click Blue / Olive Green / Silver switching in classic Personalization, cleanly removed on Restore.
- Added live `WM_THEMECHANGED` synchronization for RetroBar taskbar and Open-Shell Start Menu variations.
- Switched to a single `.exe` installer (`Setup.exe`) with automatic `.NET 10 Desktop Runtime (x64)` installation (discontinued standalone `.msi`).
- Fixed DWM black-screen crash (`%ProgramData%\WinMim\Packs\WindowsXP` ACLs), Open-Shell first-run popup, duplicate Start Menu Run item, and duplicate Explorer status bar.

## 0.1.6 Preview

- Added English and Russian to the app’s settings. The change takes effect after restart.
- Added dependency preparation and ZIP import for supported XP resource packages. Luna Blue resources are not included.
- Theme application is still limited to a prepared Windows 10 LTSC 2021 VM. The SecureUxTheme restart check and full theme recovery still need verification on this build.

## 0.1.5 Preview

- Put Classic, XP and Windows 7 on the same Appearances screen, with requirements, apply and restore controls.
- Added the standalone desktop restore shortcut and a check for the x64 .NET 10 Desktop Runtime in setup.

## 0.1.4 Preview

- Kept the native address bar, search and navigation controls in Explorer when using the XP profile.
- Waited for Explorer to stop before continuing with shell changes.

## 0.1.3 Preview

- Added an x64 MSI, Start menu shortcuts and WinMim Files.
- Added recovery for an interrupted XP or Classic theme transition.
