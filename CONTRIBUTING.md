# Contributing to WinMim

[Русский](CONTRIBUTING.ru.md) · [Build & Architecture](docs/DEVELOPMENT.md) · [Home](README.md)

Thank you for helping improve WinMim. Please follow the guidelines below so changes stay reversible, auditable, and safe to test.

## Development Workflow

1. Install the prerequisites (`.NET 10 SDK`, `Python 3.10+`, `7-Zip`) and run `.\tools\build.ps1 -PrepareNative`.
2. Keep each pull request focused on one adapter, module, profile, or documentation area.
3. Run the full verification suite before opening a PR:
   - `.\tools\build.ps1` (builds `.NET 10` Release, runs all `AeroForge.Tests`, publishes `WinMim.exe` & `AeroForge.Cli.exe`, runs `AeroForge.Cli.exe verify`)
   - `python -m unittest discover -s tests -p 'test_*.py'`
   - `python tools/verify_native.py`
4. If you change desktop or shell behavior, test **Apply → Repeat/Re-import → Reboot/Logon → Restore** in a disposable Windows 10 x64 VM with a snapshot. Record the exact Windows build/UBR, edition, DPI, resolution, dependency versions, and WinMim commit.
5. In your PR description, list changed behavior, tests run, VM restore result, and any known limitations.

> [!CAUTION]
> Never launch the shell engine or inject Windhawk modules into your development host as part of an automated build or unit test. Do not disable antivirus or add security exclusions.

## Recovery & Journal Invariants

- **Write-ahead snapshot first:** record the original state (`Before`) to disk before mutating any file, registry key, visual style, or ACL.
- **Conflict-safe rollback:** verify current fingerprints against `ExpectedAfter` before restoring; preserve unrelated user/external modifications and surface conflicts instead of blindly overwriting them.
- **Explicit ownership:** separate external installers (`Open-Shell`, `SecureUxTheme`, `OpenGlass`) and per-profile machine state (`machine-xp` vs `machine-seven`) so restoring one profile never undoes another owner’s changes.
- **Failure & reboot recovery:** test interrupted apply/rollback paths and post-reboot `--resume-shell` / `--restore-theme` behavior separately from same-session apply/restore.
- **Honest verification:** a clean compile or unit test run does not count as visual or live-desktop verification.

## Upstream Code, Locks & Assets

- Preserve author headers, license files, and source provenance.
- Pin upstream versions, commits, and SHA-256 checksums in `third-party.lock.json` and `content/catalog.json`; review hash updates alongside the corresponding source diff.
- **Never commit** proprietary Microsoft binaries, extracted Windows resource packs (`Luna.msstyles`, XP/7 icons, cursors, sounds, wallpapers), credentials, Microsoft symbol caches, or private VM disk files to Git.
- Treat `tools/prepare.py` hash updates carefully: a freshly generated hash is not proof of trustworthiness on its own.

## Bug Reports

Please include:
- WinMim version / commit and target profile (`windows-xp`, `windows-95`, `windows-7`, etc.)
- Exact Windows 10 build, UBR, edition, display resolution, and DPI scaling
- Installed versions of `Open-Shell`, `SecureUxTheme`, and `OpenGlass` (if applicable)
- Steps to reproduce, expected behavior, actual behavior, and whether **Restore** succeeded cleanly
- Screenshots at native resolution/DPI if visual (strip any personal data or credentials from logs/screenshots)

## Licensing

Contributions to original WinMim code are licensed under **[GPL-3.0](LICENSE)**. Separately licensed upstream files keep their original licenses and attribution in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
