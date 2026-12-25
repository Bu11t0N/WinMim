# Recovery & Troubleshooting

[Русский](RECOVERY-AND-TROUBLESHOOTING.ru.md) · [Home](../README.md) · [User Guide](USER-GUIDE.md)

WinMim is designed so you can recover your original Windows 10 desktop even if Explorer crashes or an apply operation is interrupted midway.

---

## 1. Normal Restore

1. Open **WinMim Preview**.
2. On the **Appearances** tab, click **Restore previous appearance**.
3. Approve any UAC prompt (needed only if Classic `ThemeSection` ACL or `machine-xp`/`machine-seven` HKLM settings were applied by WinMim).
4. Explorer restarts briefly and your original Windows 10 visual style, wallpaper, fonts, metrics, icons, cursors, sounds, and taskbar settings are restored.

---

## 2. Emergency Restore (If Explorer or the Main Window Won’t Open)

### Option A — Start Menu Shortcut
Open Start → **WinMim Preview** → **WinMim Restore Desktop**.

### Option B — Task Manager (`Ctrl+Shift+Esc`)
If the taskbar or Start Menu is unresponsive:
1. Press **`Ctrl+Shift+Esc`** to open **Task Manager**.
2. Click **File → Run new task**.
3. Make sure **“Create this task with administrative privileges” is UNCHECKED** (WinMim must run as the same standard Windows user who applied the theme!).
4. Run:
   ```text
   "C:\Program Files\WinMim\WinMim.exe" --restore-theme
   ```
5. Wait for the confirmation dialog. If `explorer.exe` does not come back automatically, run `explorer.exe` via **File → Run new task**.

### Option C — CLI Recovery
From a standard PowerShell window:
```powershell
& "C:\Program Files\WinMim\AeroForge.Cli.exe" classic-restore --accept-experimental
# Or for Windows 7 profile:
& "C:\Program Files\WinMim\AeroForge.Cli.exe" seven-restore --accept-experimental
```

---

## 3. How Journals & Conflict Protection Work

WinMim stores write-ahead journals in:
- `%LOCALAPPDATA%\AeroForge\State` — Windhawk runtime & shell module deployments
- `%LOCALAPPDATA%\AeroForge\Classic95State` — Classic & Windows XP desktop/style/registry state
- `%LOCALAPPDATA%\AeroForge\ClassicPanelState` — RetroBar settings fields
- `%LOCALAPPDATA%\AeroForge\DesktopState` — Windows 7 desktop/style/registry state
- `C:\ProgramData\WinMim\MachineState` — elevated HKLM entries (`machine-xp` and `machine-seven`)
- `C:\ProgramData\WinMim\ClassicSession` — per-logon `ThemeSection` ACL backups

**If you see `RollbackIncomplete` or a conflict message:**
- Before rolling back each entry, WinMim checks whether another program modified that file or registry key after WinMim applied it.
- To avoid destroying your later changes, WinMim marks that entry as `Conflict` instead of blindly overwriting it.
- Open **WinMim Preview → Advanced → Recovery**, click the journal entry to read the exact conflicting key/file path, decide whether to revert that manual change, and run restore again.

---

## 4. Common Errors & Solutions

### “Run WinMim in a standard session without elevation”
- **Cause:** You launched `WinMim.exe` as Administrator (or from an elevated terminal).
- **Why:** Windhawk’s portable host and Explorer hooks operate in your standard user desktop session, and HKCU/Explorer state must match that session.
- **Fix:** Close WinMim and launch it normally as a standard user. WinMim will prompt for UAC itself only when needed.

### “XP requires Windows 10 x64 (builds 19041–19045)”
- **Cause:** You are running Windows 11, 32-bit Windows, or an older Windows 10 build (< 19041).
- **Fix:** WinMim 4.0 Preview (Build 400) supports 64-bit Windows 10 builds `19041–19045` (2004, 20H2, 21H1, 21H2, LTSC 2021, 22H2).

### “Restart Windows, then check requirements” after SecureUxTheme
- **Cause:** `SecureUxTheme 4.0.0` requires a full Windows restart before `UxTheme` accepts third-party `.msstyles` files.
- **Fix:** Perform a full **Restart** (not Shut Down with Fast Startup, which hibernates the kernel). WinMim checks the actual NT boot timestamp (`SystemTimeOfDayInformation`), so a genuine Restart clears the check automatically.

### “Windows rejected the visual style (0x…)”
- **Cause:** `SecureUxTheme` is not active yet (reboot pending or Fast Startup used), or the `.msstyles` file is incompatible with Windows 10 (for example, an original Windows XP `luna.msstyles` instead of a Windows 10 port like Luna10).
- **Fix:** Reboot fully, confirm `SecureUxTheme4.dll` is active, and verify that your `.msstyles` is built for Windows 10 (version 4 `PACKTHEM_VERSION` format, not original XP format).

### “Another Windhawk / RetroBar / Open-Shell instance is running or incompatible”
- **Cause:** An external installation of Windhawk, RetroBar, or a different Open-Shell version is already present.
- **Fix:** Exit external Windhawk/RetroBar before applying. For Open-Shell, WinMim expects exact pinned version **4.4.198** (`Open-Shell-Menu`).

### “XP packs support resource-only PE files”
- **Cause:** A `.msstyles`, `.dll`, or `.skin` inside your XP pack has a non-zero PE entry point (`AddressOfEntryPoint != 0`), meaning it contains executable code.
- **Fix:** Use only clean resource-only `.msstyles` / `.skin` / icon library files.

### Removing Third-Party Dependencies
Restoring a theme leaves `Open-Shell`, `SecureUxTheme`, and `OpenGlass` installed so you don’t have to re-download them if you switch themes again. To remove them completely, uninstall them individually from **Control Panel → Programs and Features** after restoring your desktop.
