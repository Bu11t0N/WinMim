# Windows XP (Luna) Profile

[Русский](XP-IMPLEMENTATION.ru.md) · [WinMim on GitHub](https://github.com/Bu11t0N/WinMim)

The Windows XP profile in WinMim 0.1.7 Preview targets Windows 10 x64 (19041–19045). A full apply and restore cycle in a virtual machine remains unverified for this build.

## What It Transforms

- **Window frames & controls**: `winmim-classic-frames` (`basicThemed=1`) + `fix-basic-caption-text` + your Windows 10-compatible `Luna.msstyles` via `SecureUxTheme 4.0.0` (supports `NormalColor` / Blue, `Homestead` / Olive Green, and `Metallic` / Silver).
- **File Explorer**: `aerexplorer` (no Ribbon, classic title bar, Up button, classic drive grouping, old search, no Quick Access / extra This PC folders), `classic-explorer-treeview` (XP folder pane with gradient header and hot-tracking), `classic-explorer-statusbar`, `syslistview32-enabler`, `old-this-pc-commands`, `legacy-file-copy`, and classic menu bar (`AlwaysShowMenus=1`).
- **Taskbar & system tray**: `RetroBar` (`Windows XP Blue` / `Olive Green` / `Silver` with Quick Launch), `win32-tray-clock-experience`, classic Win32 volume slider (`EnableMtcUvc=0`), Win10 Action Center disabled (`DisableNotificationCenter=1`), hidden Search box, Task View button, and People band.
- **Start Menu**: `Open-Shell 4.4.198` two-column XP menu (`Classic2`, `Windows XP Luna` skin or custom `.skin` from your pack) localized to RU/EN.
- **Desktop, dialogs & shell routing**: native Windows XP `Alt+Tab` (`AltTabSettings=1`), classic desktop icons (My Computer, My Documents, My Network Places), light theme without transparency, `msg-box-font-fix` (`style=xp`), `eradicate-immersive-menus`, `win7-open-with-dialog`, `settings-to-control-panel`, `win7-legacy-applet-restorer`, plus Bliss wallpaper, XP icons, cursors, and sounds from your pack.

## Supplying a Windows XP Resource Pack

WinMim does not bundle proprietary Microsoft or third-party `.msstyles` assets. You can connect your own pack in three ways:

1. **GUI ZIP import**: Select **Windows XP** → click **Select XP pack (ZIP / manifest.json)…** and choose any `.zip` containing a Windows 10-compatible `Luna.msstyles` (plus optional wallpaper, `.ico`, `.cur`, `.wav`, `.skin`). WinMim verifies resource-only PE headers and generates `manifest.json` automatically.
2. **Pack builder script**: Assemble a full pack (folder + `.zip`) from Luna and optional Windows XP files (parsed purely as data, never executed):
   ```powershell
   python tools/pack_xp_theme.py --luna "D:\MyAssets\Luna10" --wallpaper "D:\MyAssets\Bliss.jpg" --shell32 "D:\MyAssets\XP\shell32.dll" --user32 "D:\MyAssets\XP\user32.dll" --sounds "D:\MyAssets\XP\Media" --color NormalColor --output "$env:LOCALAPPDATA\WinMim\Packs\WindowsXP" --zip "D:\MyAssets\WinMim-XP-Pack.zip"
   ```
3. **CLI import**:
   ```powershell
   .\build\cli\AeroForge.Cli.exe xp-import --zip "D:\MyAssets\WinMim-XP-Pack.zip" --color NormalColor
   .\build\cli\AeroForge.Cli.exe xp-pack-info
   ```
