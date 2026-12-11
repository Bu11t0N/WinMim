# Windows XP (Luna) Profile

[Русский](XP-IMPLEMENTATION.ru.md) · [Home](../README.md) · [User Guide](USER-GUIDE.md) · [Recovery](RECOVERY-AND-TROUBLESHOOTING.md)

The **Windows XP** profile transforms **Windows 10 x64 (builds 19041–19045: 2004–22H2 and LTSC 2021)** into a cohesive Windows XP Luna desktop with write-ahead transactional rollback.

---

## 1. What WinMim Transforms

| Surface | Components & Settings |
| --- | --- |
| **Window frames & Win32 controls** | `winmim-classic-frames` (`0.4.0`, `basicThemed=1`, verifies `IsThemeActive()` and `STAP_ALLOW_NONCLIENT`) + `fix-basic-caption-text` + your Windows 10-compatible `Luna.msstyles` via `SecureUxTheme 4.0.0`. Sets `Trebuchet MS` (captions), `Tahoma` (UI), XP scrollbar/border/caption metrics (`PaddedBorderWidth=0`), and XP color palettes. |
| **Color schemes** | Supports **Luna Blue** (`NormalColor`), **Olive Green** (`Homestead`), and **Silver** (`Metallic`) across system colors (`XpAppearance`), `RetroBar` taskbar themes, and `Open-Shell` variations. |
| **File Explorer** | `aerexplorer` (no Ribbon, classic window title & icon, Up button, old search box, small address bar, classic drive grouping, hides Quick Access pins & extra This PC folders), `classic-explorer-treeview` (XP gradient header, hot-tracking, no dotted lines), `classic-explorer-statusbar`, `syslistview32-enabler`, `old-this-pc-commands`, `legacy-file-copy`, classic menu bar (`AlwaysShowMenus=1`), opens to My Computer (`LaunchTo=1`). |
| **Taskbar & system tray** | `RetroBar` (`Windows XP Blue` / `Olive Green` / `Silver`) with Quick Launch (`explorer.exe`, `notepad.exe`), `win32-tray-clock-experience`, classic Win32 volume slider (`EnableMtcUvc=0`), Win10 Action Center disabled (`DisableNotificationCenter=1`), Quick Access hub disabled (`HubMode=1`), hidden Search box, Task View button, and People band. |
| **Start Menu** | `Open-Shell 4.4.198` two-column XP menu (`Classic2`, built-in `Windows XP Luna` skin or custom `.skin` from your pack) localized to RU/EN (Programs, My Documents, Recent Documents, My Pictures, My Music, My Computer, My Network Places, Control Panel, Printers and Faxes, Help and Support, Search, Run, Log Off, Turn Off Computer). |
| **Desktop, Alt+Tab & dialogs** | Native Windows XP `Alt+Tab` (`AltTabSettings=1`), classic desktop icons enabled (My Computer, My Documents, My Network Places), XP desktop label shadows (`ListviewShadow=1`), light app/system theme with transparency disabled, `msg-box-font-fix` (`style=xp`), `eradicate-immersive-menus`, `win7-open-with-dialog`, `settings-to-control-panel`, `win7-legacy-applet-restorer`, `disable-office-hotkeys`, plus Bliss wallpaper, XP icons (`icon-resource-redirect`), cursors, and sounds from your pack. |

### Honest Limitations (What Remains Windows 10)
- **Boot screen, Lock/Logon screen (`LogonUI.exe`), and `Ctrl+Alt+Del`:** left untouched for OS boot safety.
- **Modern custom-chrome & UWP apps:** Chromium/Electron browsers, Store apps, and unmapped Windows 10 Settings pages render their own UI.
- **XP Common Tasks blue sidebar & XP toolbar strip:** Explorer uses the classic Folders treeview and menu bar rather than XP’s WebView Common Tasks pane.
- **Task Manager & Shutdown dialog:** Windows 10 stock dialogs remain in place unless separately configured.

---

## 2. Supplying a Personal Windows XP Resource Pack

WinMim does **not** bundle Microsoft assets or third-party `.msstyles` ports. Only a Windows 10-compatible `.msstyles` file (for example, a Luna10 port) is strictly required — wallpaper, icons, cursors, sounds, custom menu `.skin`, and `Resources/` icon libraries are all **optional** (the more you include, the closer the result is to original XP).

### Method 1 — Direct ZIP Import in the GUI (Easiest)

1. Put your Windows 10-compatible `Luna.msstyles` (and any optional `Bliss.jpg`, `.ico`, `.cur`, `.wav`, or `.skin` files) into a `.zip` archive.
2. In **WinMim Preview**, select **Windows XP** and click **Select XP pack (ZIP / manifest.json)…**.
3. Pick your `.zip` archive. WinMim automatically:
   - validates all files (resource-only PE with `AddressOfEntryPoint == 0`, valid ICO/CUR/WAV headers, path-traversal and size limits);
   - generates `manifest.json` with SHA-256 hashes (if not already present);
   - stores the pack in a new immutable folder under `%LOCALAPPDATA%\WinMim\Packs\WindowsXP\Imported\pack-<hash>-<id>` (never deleting an active previously imported `.msstyles`);
   - updates `selected-pack.json` only after full verification succeeds.

### Method 2 — Building a Full XP Pack with `tools/pack_xp_theme.py`

If you have a Windows 10 Luna `.msstyles` plus original Windows XP files (`shell32.dll`, `user32.dll`, `notepad.exe`, `C:\Windows\Media\*.wav`, `Bliss.jpg`), run `tools/pack_xp_theme.py` from the repository root. All Windows XP binaries are parsed purely as data and are **never executed**.

```powershell
python tools/pack_xp_theme.py `
  --luna "D:\MyAssets\Luna10" `
  --wallpaper "D:\MyAssets\Bliss.jpg" `
  --shell32 "D:\MyAssets\XP\shell32.dll" `
  --user32 "D:\MyAssets\XP\user32.dll" `
  --notepad "D:\MyAssets\XP\notepad.exe" `
  --sounds "D:\MyAssets\XP\Media" `
  --color NormalColor `
  --output "$env:LOCALAPPDATA\WinMim\Packs\WindowsXP" `
  --zip "D:\MyAssets\WinMim-XP-Pack.zip"
```

| Flag | Required | Description |
| --- | --- | --- |
| `--luna PATH` | Yes | Path to a `.msstyles` file or extracted Luna folder |
| `--output DIR` | Yes | Output folder for the assembled pack + `manifest.json` |
| `--zip FILE` | No | Also writes a `.zip` archive ready for GUI/CLI import |
| `--color NAME` | No | `NormalColor` (Blue, default), `Homestead` (Olive Green), or `Metallic` (Silver) |
| `--size NAME` | No | Visual style size (default: `NormalSize`) |
| `--wallpaper FILE` | No | Desktop wallpaper (`.jpg`, `.png`, `.bmp`) |
| `--menu-skin FILE` | No | Custom Open-Shell `.skin` file (resource-only PE) |
| `--icons DIR` | No | Folder of named `.ico` files (`computer.ico`, `documents.ico`, `network.ico`, `recycle-empty.ico`, `recycle-full.ico`, `programs.ico`, `settings.ico`, `search.ico`, `help.ico`, `run.ico`, `shutdown.ico`, `start.ico`, `printers.ico`, `folder-closed.ico`, `notepad.ico`, etc.) |
| `--cursors DIR` | No | Folder of named `.cur` files (`Arrow.cur`, `Wait.cur`, `Hand.cur`, `IBeam.cur`, …) |
| `--sounds DIR` | No | Folder containing `Windows XP *.wav` files |
| `--shell32 FILE` | No | Extract standard XP icons from a user-supplied XP `shell32.dll` |
| `--user32 FILE` | No | Extract standard XP cursors from a user-supplied XP `user32.dll` |
| `--notepad FILE` | No | Extract the XP Notepad icon from a user-supplied XP `notepad.exe` |

### Method 3 — CLI Import

```powershell
.\build\cli\AeroForge.Cli.exe xp-import --zip "D:\MyAssets\WinMim-XP-Pack.zip" --color NormalColor
.\build\cli\AeroForge.Cli.exe xp-pack-info
```

---

## 3. Pack Lookup Order & `manifest.json` Format

When Windows XP is selected, WinMim resolves the pack in this order:
1. Path saved in `%LOCALAPPDATA%\WinMim\Packs\WindowsXP\selected-pack.json` (set by GUI/CLI import or selection).
2. `%LOCALAPPDATA%\WinMim\Packs\WindowsXP\manifest.json`.
3. `%LOCALAPPDATA%\WinMim\Packs\WindowsXP` matched against the built-in reference manifest (`content/xp/pack-reference.json`).
4. `C:\AeroForgeLab\PrivateAssets\WindowsXP` (legacy lab fallback, if present).

Minimal valid `manifest.json` example:
```json
{
  "schemaVersion": 1,
  "build": 0,
  "source": "Personal Luna pack",
  "license": "Personal use only",
  "style": "Luna/Luna.msstyles",
  "color": "NormalColor",
  "size": "NormalSize",
  "wallpaper": "Luna/Bliss.jpg",
  "icons": {},
  "sounds": {},
  "cursors": {},
  "files": [
    { "name": "Luna/Luna.msstyles", "sha256": "<64-hex-sha256>" },
    { "name": "Luna/Bliss.jpg", "sha256": "<64-hex-sha256>" }
  ]
}
```

---

## 4. Applying & Restoring XP

1. Launch **WinMim Preview** as a standard user.
2. Select **Windows XP** → click **Prepare Theme** to install `Open-Shell 4.4.198` and `SecureUxTheme 4.0.0`.
3. **Restart Windows** when prompted after `SecureUxTheme` installs.
4. Select or import your XP pack, click **Check requirements**, then click **Apply**.
   - WinMim also applies scoped system settings (`machine-xp`: classic volume, disabled Win10 Action Center, hidden Quick Access hub) if not already configured by Windows 7 / CLI.
5. To revert completely, click **Restore previous appearance** or run `WinMim.exe --restore-theme`. XP restore rolls back only `machine-xp` records and preserves any pre-existing `machine-seven` settings.
