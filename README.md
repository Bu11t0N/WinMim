<p align="center">
  <img src="assets/branding/WinMim.png" alt="WinMim" width="96" />
</p>

# WinMim

[Русский](README.ru.md) · [Releases](https://github.com/Bu11t0N/WinMim/releases) · [Changelog](CHANGELOG.md) · [User Guide](docs/USER-GUIDE.md) · [Windows XP Guide](docs/XP-IMPLEMENTATION.md)

**WinMim** is an open-source, reversible desktop transformation tool that brings back the look and behavior of classic Windows versions (**Windows 95–2000**, **Windows XP Luna**, and **Windows 7**) on **Windows 10 x64**.

Every change WinMim makes to files, registry values, visual styles, icons, cursors, sounds, and shell modules is recorded in a write-ahead recovery journal so your original Windows 10 desktop can be cleanly restored at any time.

---

## Preview 0.1.7

[Download v0.1.7 Preview](https://github.com/Bu11t0N/WinMim/releases/tag/v0.1.7) · [What’s New](CHANGELOG.md#017-preview)

### Requirements

- **OS:** 64-bit **Windows 10** (builds **19041–19045**: 2004, 20H2, 21H1, 21H2, LTSC 2021, 22H2 — any edition).
  - *Windows 11 is not yet a supported host in this preview.*
- **Runtime:** [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).
- **Session:** Run WinMim from a **standard (non-elevated) local user session**. WinMim requests UAC elevation only for specific system steps (installer setup or scoped HKLM/session tweaks).

> [!IMPORTANT]
> WinMim is experimental software. Test theme changes in a disposable VM with a snapshot or create a Windows System Restore Point before applying a profile on a daily machine.

---

## Supported Profiles

| Profile | Status in 0.1.7 | Notes |
| --- | --- | --- |
| **Windows XP (Luna)** | Experimental (main focus) | Full shell profile (Luna frames, Explorer, RetroBar taskbar, Open-Shell Start Menu, native XP `Alt+Tab`, classic dialogs, desktop icons, cursors, sounds, Blue / Olive Green / Silver schemes). Requires a user-supplied Luna resource pack — see [Windows XP Guide](docs/XP-IMPLEMENTATION.md). |
| **Windows 95, NT 4.0, 98, 98 SE, Me, 2000** | Experimental | Native classic rendering (via session `ThemeSection` ACL, without `winlogon` injection), classic palette/metrics, Open-Shell Start Menu, and RetroBar taskbar (for NT4/98/Me/2000). |
| **Windows 7 (Aero)** | Experimental | Aero-era Explorer, tray flyouts, classic Control Panel applets, and system settings. Requires OpenGlass and external Windows 7 visual assets not bundled with WinMim. |
| **Windows Vista, 8, 8.1, 10, 11** | Planned (`Unavailable`) | Listed in the catalog; executable profiles are not yet implemented. |

---

## Quick Start

1. Install the **.NET 10 Desktop Runtime (x64)** and run the **WinMim Preview MSI (x64)** installer.
   - Installing WinMim **does not** modify your desktop or apply any theme.
   - Setup creates three Start Menu shortcuts: **WinMim Preview**, **WinMim Files**, and **WinMim Restore Desktop**.
2. Open **WinMim Preview** (without “Run as administrator”) and select a profile on the **Appearances** tab to see its requirements.
3. Click **Prepare Theme** to download and install pinned external dependencies (`Open-Shell 4.4.198`, and `SecureUxTheme 4.0.0` for XP/7).
   - If `SecureUxTheme` is installed, **restart Windows** before continuing.
4. *(For Windows XP)* Click **Select XP pack (ZIP / manifest.json)…** and choose a ZIP archive containing your Windows 10-compatible `Luna.msstyles` (and optional wallpaper, icons, cursors, sounds, or `.skin`). You can also assemble a full pack with [`tools/pack_xp_theme.py`](docs/XP-IMPLEMENTATION.md#method-2--building-a-full-xp-pack-with-toolspack_xp_themepy).
5. Click **Apply**. Explorer restarts briefly while the profile is staged and verified.
6. **To revert:** click **Restore previous appearance** in WinMim, run **WinMim Restore Desktop** from Start, or execute `"C:\Program Files\WinMim\WinMim.exe" --restore-theme` from Task Manager (`Ctrl+Shift+Esc`) as the same Windows user.

> [!TIP]
> You can switch between **English** and **Russian** under **Settings** on the Appearances screen (restart WinMim to apply the language change). Always restore your desktop **before** uninstalling WinMim.

---

## Documentation

| Guide | Description |
| --- | --- |
| [User Guide](docs/USER-GUIDE.md) | Installation, GUI walkthrough, profiles, built-in tools (`WinMim Files`, Taskbar Properties), and clean uninstall |
| [Windows XP Guide](docs/XP-IMPLEMENTATION.md) | Full XP Luna setup, ZIP import, `pack_xp_theme.py`, color schemes, and honest parity checklist |
| [Recovery & Troubleshooting](docs/RECOVERY-AND-TROUBLESHOOTING.md) | Normal and emergency desktop restore, journal conflict handling, and fixes for common issues |
| [CLI Reference](docs/CLI-REFERENCE.md) | All `WinMim.exe` launch flags and `AeroForge.Cli.exe` subcommands |
| [Build & Architecture](docs/DEVELOPMENT.md) | Building `.NET 10` projects, compiling native C++ Windhawk modules, running tests, and architecture overview |
| [Contributing](CONTRIBUTING.md) | Contribution rules, recovery invariants, VM testing requirements, and bug report checklist |
| [Screenshots](assets/screenshots/README.md) | Gallery of development builds across Classic, XP, and Windows 7 profiles |

---

## Licensing & Legal Notice

- Original WinMim code is licensed under **[GPL-3.0](LICENSE)**.
- Upstream components (Windhawk 1.7.3, RetroBar v1.22.122, Open-Shell 4.4.198, SecureUxTheme 4.0.0, OpenGlass 3.0.2.3749, and pinned Windhawk mods) retain their own licenses and attribution — see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and [third-party.lock.json](third-party.lock.json).
- WinMim **does not** bundle proprietary Microsoft binaries or copyrighted Windows theme packs and is not affiliated with Microsoft.

> The full XP Apply → reimport → Restore cycle in a Windows 10 VM remains unverified for 0.1.7 Preview.
