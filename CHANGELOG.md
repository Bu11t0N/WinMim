# Changelog

[Русский](CHANGELOG.ru.md)

## 0.1.8 Preview (unreleased)

- Registers compatible XP styles for switching in Windows Personalization and journals the generated theme files.
- Adds classic file dialogs and desktop icon behavior, and expands routing to legacy Control Panel applets.
- Adds a setup bundle that can install the .NET 10 Desktop Runtime before WinMim. The full setup and XP lifecycle in a Windows 10 VM are pending.

## 0.1.7 Preview

- **Removed VM-only restrictions:** lifted the hardcoded `AEROFORGE-LAB` hostname lock and `19044.7807 IoTEnterpriseS` restriction across managed code and `winmim-classic-frames` (`0.4.0`). WinMim now targets any 64-bit Windows 10 system on builds **19041–19045** (2004–22H2 and LTSC 2021).
- **Fixed SecureUxTheme restart detection:** replaced the static boot-environment GUID check with the actual NT boot timestamp (`SystemTimeOfDayInformation`) while keeping backward compatibility with 0.1.6 restart markers.
- **Expanded Windows XP Luna profile:**
  - Added `classic-explorer-treeview` (XP gradient header & hot-tracking), `classic-explorer-statusbar`, `settings-to-control-panel`, `win7-legacy-applet-restorer`, `win7-open-with-dialog`, `win32-tray-clock-experience`, and `disable-office-hotkeys`, and switched `msg-box-font-fix` to `style=xp`.
  - Enabled native Windows XP `Alt+Tab` (`AltTabSettings=1`), classic desktop icons (My Computer, My Documents, My Network Places), XP icon label shadows, light theme without transparency, hidden Quick Access / Search box / People band, localized RU/EN Start Menu labels, and real `explorer.exe` in Quick Launch.
  - Added Luna color scheme support (`NormalColor` / Blue, `Homestead` / Olive Green, `Metallic` / Silver) across `XpAppearance`, `RetroBar`, and `Open-Shell`.
  - Updated `winmim-classic-frames` (`0.4.0`) to keep XP windows on the native themed non-client path only when `IsThemeActive()` and `STAP_ALLOW_NONCLIENT` are active.
- **Flexible XP pack import & pack builder:**
  - Added direct `.zip` XP pack import in the GUI (**Select XP pack (ZIP / manifest.json)…**) and CLI (`xp-import`, `xp-pack-info`) with automatic `manifest.json` generation, resource-only PE validation, and optional icons/cursors/sounds/wallpaper/skin.
  - Each imported ZIP is stored in a unique immutable `Imported\pack-*` folder so re-importing never deletes an active `.msstyles` or breaks rollback; `selected-pack.json` updates only after full verification.
  - Added [`tools/pack_xp_theme.py`](tools/pack_xp_theme.py) to assemble validated XP packs (folder + ZIP) from any Luna `.msstyles` and optional Windows XP files.
- **Scoped machine-level recovery (`machine-xp` vs `machine-seven`):**
  - Connected classic Win32 volume (`EnableMtcUvc=0`), Action Center disable (`DisableNotificationCenter=1`), and `HubMode=1` to Windows XP under its own `machine-xp` owner profile, ensuring XP restore never rolls back pre-existing Windows 7 or CLI `machine-seven` entries while preserving legacy journal compatibility.
- **Testing & probes:** added regression tests for repeat/failed ZIP imports, `machine-xp` vs `machine-seven` ownership, and `tools/pack_xp_theme.py`, plus an XP SP3 reference mode in `tests/native/xp-controls-probe.cpp`.

## 0.1.6 Preview

- Added English and Russian to the app’s settings. The change takes effect after restart.
- Added dependency preparation and ZIP import for supported XP resource packages. Luna Blue resources are not included.
- Theme application was still limited to a prepared Windows 10 LTSC 2021 VM, with the SecureUxTheme restart check unresolved.

## 0.1.5 Preview

- Put Classic, XP and Windows 7 on the same Appearances screen, with requirements, apply and restore controls.
- Added the standalone desktop restore shortcut and a check for the x64 .NET 10 Desktop Runtime in setup.

## 0.1.4 Preview

- Kept the native address bar, search and navigation controls in Explorer when using the XP profile.
- Waited for Explorer to stop before continuing with shell changes.

## 0.1.3 Preview

- Added an x64 MSI, Start menu shortcuts and WinMim Files.
- Added recovery for an interrupted XP or Classic theme transition.
