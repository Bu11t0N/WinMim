# Contributing to WinMim

[Русский](CONTRIBUTING.ru.md) · [Development Guide](docs/DEVELOPMENT.md) · [Architecture Priorities](AGENTS.md)

Start with the [README](README.md), [AGENTS.md](AGENTS.md), and [build & test guide](docs/DEVELOPMENT.md).

## Architectural Priorities (Native-First)

Every contribution affecting desktop UX must follow the strict priority hierarchy in [AGENTS.md](AGENTS.md):
1. Restore preserved original Windows code and functionality.
2. Modify native Windows components via resources, hooks, and OS mechanisms.
3. Extend native Windows components to restore lost functionality.
4. Create standalone custom replacements only when options 1–3 are technically impossible — never merely because a custom UI is easier to write.

## Development Workflow

1. Install prerequisites and run `.\tools\build.ps1 -PrepareNative`.
2. Work on one adapter, bug fix, or behavior at a time.
3. Run `.\tools\build.ps1` (C# tests), `python tools/verify_native.py`, and `python -m unittest discover -s tests -p 'test_*.py' -v`.
4. Test desktop, updater, and installer changes in a disposable Windows 10 x64 VM (builds 19041–19045) with a snapshot. Record the exact Windows build/UBR, dependency versions, and WinMim commit/version.
5. Describe the changed behavior, automated tests, VM apply/restore results, and remaining limitations in your handoff or pull request.

Do not start the shell engine or inject modules into the development host as part of a build or automated test. Do not disable antivirus or add exclusions.

## Changes and Recovery

- Record the before/after state in the WAL journal for every managed mutation.
- Handle legitimate OS runtime mutations safely during rollback (via explicit accept predicates or fallback resolution) without silently overwriting unrelated third-party user edits.
- Keep external installers separate from journaled profile operations.
- Test interrupted apply, retry recovery, reboot recovery, pre-update restore, and `--uninstall-restore` cleanly.
- Do not claim visual or runtime verification for a build that was only compiled without VM testing.

## Upstream Code and Artwork

Preserve author headers, licenses, and source provenance. Pin upstream versions/commits and review hash changes alongside source changes. Do not add proprietary binaries, extracted Windows resource packs, credentials, Microsoft symbol caches, installer binaries (`.exe`), or private VM files to Git.

## Bug Reports

Include the WinMim version (e.g., `0.3.0 Preview`), profile, exact Windows build/UBR, dependency versions, reproduction steps, expected vs. actual results, and relevant logs (such as `%LOCALAPPDATA%\AeroForge\uninstall-restore-error.txt` or journal IDs). Scrub personal data and credentials from logs and screenshots.

## Licensing Contributions

Contributions to original WinMim code are provided under the repository's GPL-3.0 license ([LICENSE](LICENSE)). Separately licensed upstream components keep their original terms ([THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)).
