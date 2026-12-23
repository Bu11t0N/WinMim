# Changelog

[Русский](CHANGELOG.ru.md)

## 0.3.6 Preview

- **P0 Restore `"Access Denied"` Fix, Visual Style Verification Retry, XP-Only `ThemeWatcher` & Exclusive Log Appends (`DesktopController.cs`, `DesktopBackend.cs`, `WinMimLog.cs`, `winmim-shell-behavior.wh.cpp` `0.11.0`):**
  - **Fixed P0 `"Access Denied."` (`Win32Exception`, `NativeErrorCode=5`) blocking BOTH Windows 7 and Windows XP Restore (`DesktopController.cs`):** Confirmed via live `0.3.5` VM logs (`winmim-2026-12-23.log`) that sending `WM_USER + 436` (`0x05B4`) to `Shell_TrayWnd` left `explorer.exe` in asynchronous kernel teardown (where `OpenProcess` returns `ERROR_ACCESS_DENIED (5)`) and suppressed Windows `AutoRestartShell`, while `catch (Win32Exception) when (process.HasExited)` threw `Win32Exception(5)` out of the `catch` filter itself and aborted `WithDesktopStoppedAsync` before rollback ran. Removed `WM_USER + 436`, introduced `TryGetHasExited()`, checked `SessionId` and `NtQuerySystemInformation` image path before opening handles, removed all `when (process.HasExited)` filters, and handled `ERROR_ACCESS_DENIED` safely on exiting/inaccessible Explorer processes.
  - **Fixed `"Windows did not preserve the selected style"` Race During XP Restore (`DesktopBackend.cs`):** `Write(ChangeKind.VisualStyle, ...)` now polls `Read(change)` for up to 2 s (10 × 200 ms) and retries `SetSystemVisualStyle` once if UxTheme has not finished committing the restored `aero.msstyles` after `S_OK`.
  - **Fixed Spurious `WinMim.exe --sync-xp-theme` Spawns in Windows 7 Mode (`winmim-shell-behavior.wh.cpp` `0.11.0`):** Gated `ThemeWatcherMain` on `enableXpStartFooter` so XP theme sync runs exclusively in Windows XP mode.
  - **Prevented Torn Cross-Process Log Lines (`WinMimLog.cs`):** Opened log files with `FileShare.Read` (exclusive writer lock across processes, readers still allowed) with 10 × 25 ms retries on `IOException`. Reuses **`WinMim-Seven-Pack-0.3.1.zip`** and **`WinMim-XP-Pack-0.2.9.zip`** unchanged.

## 0.3.5 Preview

- **End-to-End Logging, Update SSL/TLS Fix, SHA-256 Digest Verification & Lifecycle Hardening (`WinMimLog.cs`, `WinMimHttp.cs`, `AppUpdater.cs`, `PackageCache.cs`, `SevenSetup.cs`, `Classic95Setup.cs`, `DesktopController.cs`, `ShellHost.cs`, `MachineSeven.cs`, `ThemePreparation.cs`, `App.xaml.cs`, `NativeMainForm.cs`, `WinMim.wxs`, `WinMimBundle.wxs`, `winmim-shell-behavior.wh.cpp`, `winmim-seven-taskbar.wh.cpp`):**
  - **End-to-End Logging Subsystem (`WinMimLog.cs`, `App.xaml.cs`, `AeroForge.Cli/Program.cs`, `WinMimBundle.wxs`, `NativeMainForm.cs`):** Added thread-safe, cross-process-safe daily rolling UTF-8 logs (`5 MiB` rotation, 14-day / 20-file retention) across `%LOCALAPPDATA%\AeroForge\Logs\winmim-*.log`, `%ProgramData%\WinMim\Logs\cli-*.log`, dual-write logs during `--uninstall-restore`, WiX Burn installer logging (`<Log PathVariable="WixBundleLog" Prefix="WinMim-Setup" Extension=".log" />`), explicit `/log` on in-app updater launches, automatic `%TEMP%\WinMim-Setup*.log` mirroring into `%LOCALAPPDATA%\AeroForge\Logs\Installer`, recursive exception chain logging (`HResult`, `SocketErrorCode`, `NativeErrorCode`, `HttpRequestError`, `StatusCode`), **Open logs folder** buttons on **About** and **Recovery**, and `recentLogTail` inside `SaveDiagnostics` JSON.
  - **Fixed In-App Update SSL/TLS Failures & Added SHA-256 Digest Verification (`WinMimHttp.cs`, `AppUpdater.cs`, `PackageCache.cs`):** Added shared HTTPS helper with strict certificate validation (never bypassed), diagnostic TLS capture (`Subject`, `Issuer`, validity window, chain status flags), automatic retries with `SslProtocols.Tls12` and `HttpVersion.Version11` fallback on transient/TLS 1.3 handshake failures, actionable localized error messages (clock mismatch, missing Sectigo/root certificates, CRL/OCSP revocation, transport/DPI reset) instead of bare `"The SSL connection could not be established, see inner exception."`, and streaming SHA-256 verification of GitHub Releases `asset.digest` before launching any downloaded `Setup.exe`. `AppUpdater.CleanupOldArtifacts` now also preserves cached pack archives matching pinned hashes from `pack-source.json`.
  - **P0/P1 Apply, Restore, Explorer & Mode-Switching Hardening:**
    - Wrapped `SevenSetup.ApplyAsync` engine stop, cache clear, and `shellReceipt` rollback inside `host.WithDesktopStoppedAsync(...)` so Explorer is guaranteed to stop during DLL unload and restart afterward; added `previousShellIds` protection on repeat Apply (`SevenSetup.cs`).
    - Made `DesktopController.EnsureExplorerStartedAsync()` wait for actual `Shell_TrayWnd` readiness (not just any `explorer.exe` process) without forcing an elevated shell, tried graceful `WM_USER + 436` exit before `Kill()` in `StopOwnedExplorer()`, guarded the `ShellHost` transition monitor loop, and consolidated `ClearExplorerIconCache()` (`DesktopController.cs`, `ShellHost.cs`).
    - Included `MachineSeven.DefaultProfileId` in `SevenSetup.HasRecoveryWork`, stopped/disabled `OpenGlassHost` auto-start during full Windows 7 Restore (`MachineSeven.cs`), re-enabled `OpenGlassHost` auto-start + start in a single elevated call when preparing Windows 7 (`ThemePreparation.cs`), and wrapped manual **Restore appearance** engine stop in `WithDesktopStoppedAsync` (`NativeMainForm.cs`).
    - Fixed `Classic95Setup.Check` to keep checking external XP dependencies even while Windows 7 or 95 is active, enabled clean `Windows 95 ↔ Windows XP` switching in `NativeMainForm`, moved XP elevated `MachineSeven` restore outside `WithDesktopStoppedAsync` so UAC appears with a live Explorer, gated `StartMenu()` relaunch on restored `AutoStart != 0`, and verified `.theme` files + `MachineSeven.IsConfigured(XpProfileId)` on XP fast-path reapply (`Classic95Setup.cs`, `NativeMainForm.cs`).
    - Hardened `--resume-shell` to skip launching Windhawk for orphaned `active-profile.json` files and wait for `Shell_TrayWnd` + `WaitForExplorerAsync` before finalizing Open-Shell/theme broadcast (`App.xaml.cs`).
    - Guarded WiX `WinMimRestoreOnUninstall` with `REMOVE="ALL" AND NOT UPGRADINGPRODUCTCODE` so `MajorUpgrade` no longer triggers uninstall rollback prematurely (`WinMim.wxs`).
    - Cleared retired modules in `DesktopV2` alongside `Host` and `Classic95`, instantiated fresh `SevenSetup` on demand in `NativeMainForm`, and added `--profile` support to `AeroForge.Cli machine-seven-inspect`.
  - **Native Shell Polish (`winmim-shell-behavior.wh.cpp` `0.10.0`, `winmim-seven-taskbar.wh.cpp` `0.5.0`):** Added `TrackPopupMenu` hook alongside `TrackPopupMenuEx` and additional Russian label matches (`просмотр задач`, `людей`) to clean remaining Windows 10 taskbar menu items; improved fallback `Customize...` / `Настроить...` hover contrast (`RGB(0, 84, 180)`) and switched `InvalidateRect` erase flag to `FALSE` to prevent washed-out Aero footer repaints. Reuses **`WinMim-Seven-Pack-0.3.1.zip`** and **`WinMim-XP-Pack-0.2.9.zip`** unchanged.

## 0.3.4 Preview

- **P0 Deadlock Fix, One-Click Apply UX & Live-Verified Windows 7 Appearance Fixes (`DesktopProfile.cs`, `DesktopController.cs`, `Transactions.cs`, `NativeMainForm.cs`, `ProfilePlanner.cs`, `tools/own_modules.py`, `winmim-shell-behavior.wh.cpp`, `winmim-seven-taskbar.wh.cpp`):**
  - **Fixed P0 `0.3.3` Catch-22 Apply Deadlock (`DesktopProfile.cs`):** Removed the non-elevated `HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer | HideSCAMeetNow` write (which throws `UnauthorizedAccessException` for standard users while elevated launches are rejected by `EnsureLab()`). `HideSCAMeetNow=1` continues to be written elevated via `MachineSeven` (`HKLM\...\Policies\Explorer`); the `HKCU` policy key remains allowlisted solely for `0.3.3` rollback compatibility.
  - **Surfaced Root-Cause Apply Errors (`Transactions.cs`, `NativeMainForm.cs`):** `ApplyException` and error dialogs now display the underlying exception message instead of only generic `RolledBack` text.
  - **One-Click "Select Theme → Apply" UX (`NativeMainForm.cs`, `ThemePreparation.cs`, `ru.json`, `en.json`):** Simplified the default screen to a clean 5-button row (hiding `Prepare theme`, `Check requirements`, and extra clutter outside Advanced mode). Clicking **Apply** automatically restores any conflicting WinMim appearance, prepares missing dependencies/packs, and applies the selected theme. Added `NativeMainForm.OneClickAlreadyActive` status text when viewing the currently active theme.
  - **Restored Taskbar Right-Click & Classic Taskbar Properties (`winmim-shell-behavior.wh.cpp` `0.9.0`):** Removed the `LoadMenuW` hook that mutated `explorer.exe` menu resource `205` prematurely and caused Windows 10 `19045` to abort displaying the taskbar context menu; moved cleanup to `TrackPopupMenuEx` (renaming item `413` by position so `eradicate-immersive-menus` does not intercept it) and added in-process `SHOpenWithDialog` fallback routing for unassociated regular files.
  - **Fixed Thumbnail Red `×` & Edge Sliver Glitch + Added Tray Overflow `Customize...` Link (`winmim-seven-taskbar.wh.cpp` `0.4.0`):** Added `OpenThemeDataEx` hook alongside `OpenThemeData`/`OpenThemeDataForDpi` so `TaskbandExtendedUI part=12` (red `×` sprite) is reliably suppressed on single and 3-window stacked thumbnails; removed `WS_THICKFRAME` from layered `TaskListThumbnailWnd` to eliminate the edge sliver artifact; kept the rounded Aero Glass frame on `NotifyIconOverflowWindow` and added a localized clickable `Customize...` / `Настроить...` footer link (launching Notification Area Icons) when `aero-tray` has not created a `SysLink` child; added `DrawThemeTextEx` `DTT_COMPOSITED` fix for non-DIB `OBJ_DC` draws.
  - **Reversibly Hid Open-Shell `ClassicExplorer` XP Toolbar in Windows 7 Mode (`DesktopProfile.cs`, `DesktopController.cs`):** Journaled `Flags=1` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Ext\Settings` for `{553891B7-A0D5-4526-BE18-D3CE461D6310}` (`Classic Explorer Bar`) and `{449D0D6E-2412-4E61-B68F-1CB625CD9E52}` (`ExplorerBHO Class`), marked runtime-mutable for clean Windows 7 Restore while keeping XP mode unaffected.
  - **Explicit Windows 7 Module Settings (`tools/own_modules.py`, `ProfilePlanner.cs`):** Switched `own_modules.py` to overwrite profile settings explicitly, set `win7-legacy-applet-restorer.inlinePersonalizationNavigation=1`, `settings-to-control-panel.RedirectDisplayPages=1` (dynamically `0` only when an external `displayProvider` is supplied), `win7-open-with-dialog.darkMode=light`, and passed `uiLanguage` to `winmim-seven-taskbar`. Reuses **`WinMim-Seven-Pack-0.3.1.zip`** and **`WinMim-XP-Pack-0.2.9.zip`** unchanged.

## 0.3.3 Preview

- **Live Windows 10 x64 VM QA Fixes for Windows 7 Mode (`winmim-seven-taskbar.wh.cpp`, `ProfilePlanner.cs`, `DesktopProfile.cs`, `MachineSeven.cs`, `App.xaml.cs`, `NativeMainForm.cs`):**
  - **Fixed P0 Blocker on Windows 10 (`tools/own_modules.py`, `content/catalog.json`, `ProfilePlanner.cs`):** Removed `control-panel-revival` (which requires Windows 11 23H2+ `build >= 22631` and fails `Wh_ModInit` on Windows 10 `19045`, causing `WaitForExplorerAsync` to fail) from `seven` and added a build-number guard in `ProfilePlanner.Build`.
  - **Fixed Stretched Red Close Bar on Taskbar Thumbnail Previews & Added Aero Popup Frames (`winmim-seven-taskbar.wh.cpp` `0.2.0`):** Suppresses `TaskbandExtendedUI` `part 12` (which maps to the red `CloseCaption` sprite in `W7Aero-Redstone\style.msstyles` instead of Windows 10's top shadow) via `DrawThemeBackground`/`DrawThemeBackgroundEx` hooks, and applies `WS_THICKFRAME` + `DWMNCRP_ENABLED` (with non-resizable `HTBORDER` hit-testing) to `TaskListThumbnailWnd` and `NotifyIconOverflowWindow`.
  - **Silenced `Mod tasks in progress - Windhawk` Dialog (`ProfilePlanner.cs`):** Writes `Data/settings.ini` with `HideTrayIcon=1`, `DisableUpdateCheck=1`, `DontAutoShowToolkit=1`, `DisableToolkitHotkey=1`, and `ModTasksDialogDelay=2147483647` so first-click `SndVol.exe` / `OpenWith.exe` launches do not pop up Windhawk's background status dialog.
  - **Faster `--resume-shell` & Instant Logon (`App.xaml.cs`, `DesktopProfile.cs`):** Enabled `Open-Shell` `AutoStart=1` (WAL-journaled) and `Explorer\Serialize\StartupDelayInMSec=0`, and wired `--resume-shell` to launch `StartMenu.exe` immediately before starting Windhawk.
  - **Clean Windows 7 File Explorer, Tray Overflow, Meet Now, Cursors & Ready UI Hint (`DesktopProfile.cs`, `MachineSeven.cs`, `XpDesktopResources.cs`, `DesktopController.cs`, `NativeMainForm.cs`):** Set `LaunchTo=1` (opens Computer instead of Quick Access), suppressed `Open-Shell ClassicExplorer` XP toolbar/duplicate white status bar (`NoInitialToolbar=1`, `ShowedToolbar=1`, `ShowStatusBar=0`, `ReplaceFileUI=0`), pinned explicit Windows 7 `aerexplorer` settings (`noribbon=1`, `tbst=seven`, `npst=seven`), forced `aero-tray` `composition=aero` with RU/EN `Customize...` text, hid Windows 10 Meet Now (`HideSCAMeetNow=1`), updated cursor scheme name to `"Windows Aero"`, and fixed WinMim's UI hint text when components are already prepared. Reuses **`WinMim-Seven-Pack-0.3.1.zip`** unchanged.

## 0.3.2 Preview

- **Real-World Windows 7 Taskbar, Aero Glass & Shell Lifecycle Fixes (`winmim-seven-taskbar.wh.cpp`, `DesktopController.cs`, `SevenSetup.cs`, `MachineSeven.cs`, `DesktopProfile.cs`, `App.xaml.cs`):**
  - **Fixed why the Windows 7 taskbar did not change (`DesktopController.cs`, `SevenSetup.cs`, `App.xaml.cs`):** `Open-Shell 4.4.198` (`StartMenu.exe`) ignores `-reloadsettings` when no live instance holds its desktop mutex. Added `DesktopController.EnsureOpenShellStarted()` / `StopOpenShell()`, wired `SevenSetup.ApplyAsync` and `--resume-shell` to launch `StartMenu.exe` after Windhawk & Explorer initialize, and wired `SevenSetup.RestoreAsync` / `DesktopController.Restore` to exit `StartMenu.exe` cleanly.
  - **Original Native GPL-3.0 Windows 7 Taskbar Renderer (`src/WinMim.Native/winmim-seven-taskbar.wh.cpp`, `tools/own_modules.py`):** Following WinMim's native-first principles (without bundling closed-source third-party StartIsBack binaries), hooked `CTaskBtnGroup::_DrawBar` (+ optional `GetGroupType` / `GetNumItems`) in `explorer.exe` to draw authentic Windows 7 glossy Aero taskbar buttons and 2/3+ window stacked cards using `uxtheme.dll` `TaskBand2Composited::TaskBand2` directly from `W7Aero-Redstone\style.msstyles`.
  - **OpenGlass 3.0.2 Machine-Scope DWM Configuration & Colorization (`MachineSeven.cs`, `DesktopProfile.cs`):** Moved `OpenGlass 3.0.2`'s `Scope::Machine` keys (`GlassType=1`, `BlurDeviation=30`, `RoundRectRadius=12`, `GlassOpacity=49`, `CaptionButtons=2`, `TextGlowMode=1`, `ColorizationGlassReflectionIntensity=100`, `ColorizationGlassReflectionParallaxIntensity=10`, `ColorizationOpaqueBlend=0`, `GlassOverrideAccent=1`, `DisableModernBorders=1`, `DisableGlassOnBattery=0`, `ColorizationColorCaption=0`) into WAL-journaled `HKLM\SOFTWARE\Microsoft\Windows\DWM` under `MachineSeven.DefaultProfileId` (keeping `XpProfileId` strictly isolated), added Sky Aero colorization (`0xC474B8FC`) in `HKCU\Software\Microsoft\Windows\DWM`, and upgraded `DesktopProfile.TaskbarTexture()` + `TaskbarBordersV=2,0`.
  - **Explorer Cache Ordering & Control Panel Revival (`SevenSetup.cs`, `tools/own_modules.py`):** Moved `ClearExplorerIconCache()` while `explorer.exe` is stopped in `SevenSetup.ApplyAsync` / `RestoreAsync` so locked `iconcache_*.db` files clear reliably, broadcast DWM/theme settings after startup, and enabled already-verified `control-panel-revival` in `seven`. Reuses **`WinMim-Seven-Pack-0.3.1.zip`** unchanged.

## 0.3.1 Preview

- **Full Out-of-the-Box Windows 7 Aero Mode (`WinMim-Seven-Pack-0.3.1.zip`, `SevenThemePack.cs`, `ThemePreparation.cs`, `SevenSetup.cs`):**
  - Created `tools/pack_seven_theme.py` + `content/seven/pack-source.json` and assembled the verified 99-file **`WinMim-Seven-Pack-0.3.1.zip`** resource pack modeled on Revert8Plus's proven Windows 7 asset stack without modifying system DLLs: `W7Aero-Redstone` (`style.msstyles`, `shellstyle.dll`, `.mui`), `Harmony.jpg`, 3-state Windows 7 Start Orb (`6805.png`), **56 resource-only PE icon DLLs** (`EP == 0`, matching `PrivateIconPack`), **13 Windows Aero cursors** (`.cur` and animated `.ani`), and **24 Windows 7 WAV sounds** covering all **25** system sound events.
  - Added `SevenThemePack` with DWM-readable `%ProgramData%\WinMim\Packs\Windows7` storage, atomic immutable ZIP import (`seven-import`), local manifest mirroring out of `%USERPROFILE%`, SHA-256 & PE/RIFF validation, automatic upgrade detection (`NeedsOfficialPackUpdate`), and cleanup of superseded Windows 7 packs in `AppUpdater.CleanupOldArtifacts`.
  - Upgraded **Prepare Theme** (`ThemePreparation.PrepareAsync("windows-7")`) to download/install **Open-Shell 4.4.198**, automatically download & verify **`WinMim-Seven-Pack-0.3.1.zip`**, install **SecureUxTheme 4.0.0**, and silently install + start signed **OpenGlass 3.0.2.3749** (`OpenGlassHost` service) for genuine translucent Aero Glass titlebars and window borders.
  - Removed the `win7-display-control-panel-restorer` blocker in `ProfilePlanner.Build("seven")` when no external `display.dll` is configured, enabled `allResourceRedirect=1` with `.mun` redirection for Windows 7 (`pnidui.dll`, `SndVolSSO.dll`, `batmeter.dll`, `stobject.dll`, `imageres.dll`, `shell32.dll`, etc.), localized `DesktopProfile.BuildSeven` Start Menu & pinned shortcuts to RU/EN, and wired Windows 7 cursors & sounds into `DesktopProfile` + `SevenSetup`.
  - Hardened **Windows 7 Restore** (`DesktopController.IsSevenRuntimeMutableChange`, Explorer icon cache reset, cursor refresh, retired binary cleanup), added UI custom Windows 7 pack import & CLI `seven-import` / `seven-pack-info`, and added bilingual [Windows 7 implementation docs](docs/SEVEN-IMPLEMENTATION.md).

## 0.3.0 Preview

- **Rollback & Recovery Reliability Fixes (`XpThemesCatalog.cs`, `Classic95Setup.cs`, `WindowsBackend.cs`, `DesktopBackend.cs`, `Transactions.cs`, `ShellHost.cs`):**
  - Eliminated false-positive `Conflict` (`RollbackIncomplete`) errors during **Restore** caused by runtime values that Windows, Explorer, and Open-Shell mutate normally during use: `ShowedToolbar`, `ShowedStyle2`, `PageSpaceControlSizer`, `AllItemsIconView`, `StartupPage`, `IconSize`, `ShowStatusBar`, `AlwaysShowMenus`, `NavPaneExpandToCurrentFolder`, `AutoCheckSelect`, `TaskbarSmallIcons`, `TaskbarGlomLevel`, `MMTaskbarGlomLevel`, `ListviewShadow`, `ShowTaskViewButton`, `TaskbarSizeMove`, `DisablePreviewDesktop`, `Personalize` (`EnableTransparency`/`AppsUseLightTheme`/`SystemUsesLightTheme`), and `SkinVariationC2`/`SkinC2`/`SkinOptionsC2`/`MenuStyle`.
  - Fixed XP `VisualStyle` conflict checks when running offline/`ForRecovery()` recovery (`xpPack == null`) or when `%SystemRoot%\Resources\Themes\WinMimXP` was already cleaned up: added `XpThemesCatalog.IsManagedXpVisualStyle` covering all WinMim XP pack/mirror locations, and allowed `themeFilesTransactions` rollback to cleanly remove `WinMim-XP-*.theme` even if modified in Control Panel.
  - Extended `WindowsBackend.IsRetirableBinary` and increased delete retry attempts (5×150 ms) so locked `XP/Menu/WinMim XP.skin`, `Runtime/RetroBar/RetroBar.exe`, `RetroBar/*.dll`, and `%SystemRoot%\Resources\Themes\WinMimXP` styles/DLLs retire cleanly instead of blocking rollback with `Access Denied`; ensured `XpSystemThemesMirror.Restore()` sweeps retired modules.
  - Added `IRollbackFallbackBackend` to `DesktopBackend` + `TransactionManager.RollbackInternal`: if a user's pre-WinMim temporary/deleted wallpaper or absent/missing visual style is no longer on disk during Restore, rollback falls back cleanly to standard Windows wallpaper (`img0.jpg` / solid color) and stock `aero.msstyles` instead of aborting.
  - Hardened `ShellHost.StopAsync()` (safely kills stalled owned `windhawk-x64-helper.exe` processes after 3 s if Windhawk has already exited) and `DesktopController.EnsureExplorerStartedAsync()` (polls Explorer readiness cleanly instead of a blind 3 s delay).
- **Updater, UI, CLI, & Localization Fixes (`AppUpdater.cs`, `NativeMainForm.cs`, `App.xaml.cs`, `AeroForge.Cli/Program.cs`, `XpThemePack.cs`, `SevenSetup.cs`):**
  - Updated `AppUpdater` to query up to 30 GitHub releases, surface localized errors for GitHub API `403` rate limits and non-2xx statuses, verify exact `Content-Length` completion, clean up `.part` files on canceled/failed downloads, match both `WinMim-Preview-*` and `WinMim-*` installer assets, and sweep superseded `Imported\pack-*` directories when no appearance is active.
  - Fixed `NativeMainForm` bugs: custom pack import no longer displays `"XP pack ready"` when canceled or failed; pre-update restore hides the cancel button so restore cannot be interrupted mid-flight; `Restore` now detects and restores orphaned `MachineSeven` / `XpSystemThemesMirror` state; `AggregateException` error dialogs are deduplicated and cleanly formatted; `Check()` no longer crashes on exited processes.
  - Fixed `App.xaml.cs --restore-theme` to support elevated runs (`allowElevated: true`) and restore orphaned machine/mirror state; fixed `AeroForge.Cli` `desktop-inspect` null handling, `windows95-restore` recovery, and stale help text; fixed `XpThemePack.ReadDefault` fallback when `selected-pack.json` points to a deleted manifest; replaced remaining `"MSI"` repair strings in EN/RU localization with `"WinMim installation"`.
- **New WinMim Application Icon (`assets/branding/WinMim.ico`, `WinMim.png`, `WinMim-256.png`, `installer/WinMim.wxs`):**
  - Replaced the application icon with the new multi-era 4-window logo (Red Classic, Green XP Luna, Blue Vista/Win7 Aero, Yellow Modern Flat) cleanly keyed to a transparent background across sizes `16×16` through `256×256` and wired `ARPPRODUCTICON` in `WinMim.wxs`.
- **Documentation & Version 0.3.0 Overhaul:**
  - Bumped product version to **`0.3.0 Preview`**, added thorough `0.3.0` updates across bilingual `README.md` / `README.ru.md`, `CHANGELOG.md` / `CHANGELOG.ru.md`, `docs/XP-IMPLEMENTATION.md` / `docs/XP-IMPLEMENTATION.ru.md`, `docs/DEVELOPMENT.md` / `docs/DEVELOPMENT.ru.md`, and `CONTRIBUTING.md` / `CONTRIBUTING.ru.md`. Note: XP appearance assets remain unchanged and cleanly reuse **`WinMim-XP-Pack-0.2.9.zip`**.

## 0.2.9 Preview

- **Native Control Panel Classic View 75×75 Grid & Category Centering (`WinMim-XP-Pack-0.2.9.zip`):**
  - Converted Classic View (`AllItemsPanel` → `AllItemsContentPanel` → `AllItemsColumn` → `CategoryOrAppletSection` in `UIFILE 24`) into a wrapping **75×75 rp vertical tile grid** (centered 32×32 icon on top, up to 2 centered lines below, black text on `#FFFFFF` background, ~7 columns at 800×600) instead of wide horizontal rows; also converted category `AppletContentPanel` to wrapping layout.
  - Updated Category View (`HomePagePanel`): tightened category `NavigateButton` vertical padding (`7rp`, `62px` row step), set 24px left offset & `540rp` 2-column grid for 800×600 fit, and wrapped `xp_cat_label` in `FlowLayout(0,2,0,2)` so 1-line and 2-line titles center vertically against the `48×48` XP SP3 icons.
- **Explorer, Recycle Bin, & Status Bar (`Classic95Profile.cs`, `DesktopProfile.cs`, `own_modules.py`, `UIFILE 3/6/19/20`):**
  - Removed forced `classic-explorer-statusbar` from the `windowsxp` module list so the bottom status bar stays hidden by default and user-toggleable via **View → Status Bar**.
  - Added allowlisted & reversible `PageSpaceControlSizer` default-hidden setting (`Classic95Profile.cs` + `DesktopRegistryPolicy`) so Recycle Bin and folders open with only the single `210px` XP task pane (eliminating the simultaneous left tree pane), toggled natively by clicking **Folders**.
  - Updated Explorer & Recycle Bin `Other Places` (`UIFILE 3`, `6`, `19`, `20`) to exact XP order (**Desktop**, **My Documents**, **My Computer**, **My Network Places** — removing `Shared Documents`) and added ellipsis padding on `File and Folder Tasks`.
  - Replaced broken icon-less Open-Shell `ToolbarItems` with XP's **Standard Buttons** (`Back`, `Forward`, `Up`, `Search`, `Folders`, `Views ▼`) backed by genuine 24×24 + 16×16 RGBA icons extracted from XP SP3 `shell32.dll` (`BITMAP #214`/`#216`).
- **Windows XP Start Menu Visual & Item Parity (`WinMim XP.skin`, `winmim-shell-behavior` `0.8.0`, `Classic95Profile.cs`):**
  - Expanded `BITMAP #2`/`#6`/`#9` to `336×109` (`Main_bitmap_slices_Y=66,1,42`, `Main_padding=4,67,2,43`) and upgraded `winmim-shell-behavior` (`0.8.0`) to render `42px` footer with `24×24` **Log Off** & **Turn Off Computer** buttons; tightened right/left item paddings (`30px`/`40px` step) and reduced avatar-to-name gap (`User_name_position=68,15,-12,55`).
  - Updated `MenuItems2` to exact XP right-column order including **Set Program Access and Defaults** (`Выбор программ по умолчанию`), embedded genuine XP SP3 icons (`recent-documents.ico`, `pictures.ico`, `music.ico`, `defaults.ico`), and auto-pinned real default browser (`Internet`/`Интернет`) & mail client (`E-mail`/`Электронная почта`) when installed.

## 0.2.8 Preview

- **Native Control Panel Category & Classic View parity fixes (`WinMim-XP-Pack-0.2.8.zip`):**
  - Restored minimal `UIFILE 18` (`FolderLayout`) and moved the XP task pane into view-specific `HomePagePanel` and `AllItemsPanel` sections inside `UIFILE 24` (`Resources/shell32.dll` + `Luna/Shell/NormalColor/shellstyle.dll`) so only the opposite view switch link appears (`Switch to Classic View` in Category View; `Switch to Category View` in Classic View).
  - Enlarged all 10 XP SP3 category icons (`3901`–`3910`) in Category View from `32×32` to authentic `48×48` (`48rp`) with wider 2-column grid spacing.
  - Made Classic View (`AllItemsPanel`) match real Windows XP: pure white background (`background="window"`), crisp black label text on `class="largename"` / `class="smallname"` (preserving white-on-blue category subpage text), and removal of the blue `HomePageHeader` banner and `HomePageTitle` heading.
- **Windows XP Start Menu visual parity (`WinMim XP.skin`, `Classic95Profile.cs`, `winmim-shell-behavior` `0.7.0`):**
  - Fixed Start Menu height & icon sizing in `Menu/WinMim XP.skin`: separated `Main_icon_size=large` and `Main2_icon_size=small` with compact `Main2_icon_padding`/`Main2_text_padding` and `#0A246A` navy text (plus Olive/Silver right-column colors), and enhanced the 2px horizontal orange gradient divider across `BITMAP #2`, `#6`, and `#9`.
  - Updated `Classic95Profile.cs` `MenuItems2`: renamed `ProgramsMenu` to `All Programs` (`Все программы`) with `ProgramsMenu.Icon=none`, renamed `DocumentsMenu` to `My Recent Documents` (`Недавние документы`), set `Settings=NOEXPAND` on right-column non-expanding items, and moved Log Off / Turn Off Computer out of `MenuItems2` into the bottom Luna bar.
  - Extended `winmim-shell-behavior.wh.cpp` (`0.7.0`) to subclass the root `OpenShell.CMenuContainer` window (`CreateWindowExW` hook) and paint + handle native XP **Log Off** (`Выход из системы`) and **Turn Off Computer** (`Выключение`) buttons in the `38px` glossy Luna footer bar (`--xp-logoff` / `--xp-shutdown`).
- **Open-Shell `ClassicExplorer` upgrade fix (`ThemePreparation.cs`):** `OpenShellReady()` now verifies `ClassicExplorer64.dll` alongside `StartMenu.exe`, and `PrepareDependencyAsync` upgrades existing StartMenu-only Open-Shell 4.4.198 installations via `REINSTALLMODE=vomus ADDLOCAL=StartMenu,ClassicExplorer`.

## 0.2.7 Preview

- **Native-first architectural pivot:** codified the 4-tier native-first priority hierarchy in `AGENTS.md`, `README.md`, and `README.ru.md` (1. restore preserved Windows code, 2. modify native components via resources/hooks, 3. extend native components, 4. standalone replacements only when 1–3 are technically impossible).
- **Native Windows Control Panel restored as primary:** removed the duplicate standalone `XpControlPanelForm`, reverted Start Menu `ControlPanelItem.Command` to `control_panel`, set `AllItemsIconView=0` & `StartupPage=0` (XP Category View default), disabled `--control-panel` hijacking in `ProfilePlanner` and `winmim-shell-behavior` (`0.6.0`) while keeping `ms-settings:` root routed cleanly to native `control.exe`, and routed legacy `--control-panel` calls to `control.exe`.
- **10 authentic Windows XP categories & bilingual localization inside native Windows 10 Control Panel (`WinMim-XP-Pack-0.2.7.zip`):**
  - Updated DirectUI `UIFILE` `17`, `18`, `23`, `24` (and Explorer task panes `3`, `4`, `5`, `6`, `19`, `20`, `21`) in both `Resources/shell32.dll` and `Luna/Shell/NormalColor/shellstyle.dll` (`lang=1049` Russian + `lang=1033` English) — eliminating hardcoded English (`Pick a category`, `See Also`, `View x86 Control Panel Icons`, `Other Control Panel Options`).
  - Embedded all 10 verified XP SP3 category icons directly into `Resources/shell32.dll` (`3901`–`3910`, including `wscui.cpl #200` XP Security Center shield) and replaced the Windows 7 `imageres.dll #161` icon with XP SP3 `shell32.dll #271`.
- **Open-Shell `ClassicExplorer` toolbar activation fix:** set `HKCU\Software\OpenShell\ClassicExplorer\ShowedToolbar=0` in `Classic95Profile.cs` so Open-Shell's `ExplorerBHO` auto-activates its classic toolbar in Explorer and Control Panel windows.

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
