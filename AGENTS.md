# WinMim

- Follow `CONTRIBUTING.md` for build, native verification, recovery and licensing.
- Keep XP Luna work separate from changes to other profiles. Preserve the format and ownership semantics of existing recovery journals.
- Build and inspect native modules offline. Exercise theme apply, native hooks, Explorer and Restore in a dedicated Windows VM. Record the source commit, module hashes, Windows build and revision, dependencies, DPI, resolution and baseline.
- Keep private XP and Luna resources, VM assets and credentials outside Git. Record provenance and hashes as metadata when relevant.
- Use `.codex/agents/` selectively. Delegate non-overlapping tasks and give implementation to one owner per file. The primary agent integrates results and checks evidence. Assign `code_reviewer` independently from implementation when reviewing changes to native rendering or recovery.

## Architecture & Native-First Priorities

WinMim's goal is not to build custom standalone applications stylized like Windows XP, but to transform native Windows 10/11 components into their classic counterparts while preserving modern Windows functionality, compatibility, and clean reversibility.

Follow this mandatory priority order for all development and AI-agent work:
1. Restore preserved original Microsoft code and Windows functionality.
2. Modify native Windows components via resources (`.msstyles`, `shellstyle.dll`, `UIFILE`, icon/resource redirection), hooks (Windhawk mods), and available OS mechanisms.
3. Extend native Windows components to restore lost functionality.
4. Create custom standalone replacements **only** when options 1–3 are technically impossible — never choose a custom implementation merely because it is easier to develop.

All system changes must remain WAL-journaled, cleanly reversible, and must not break system stability or core OS workflows.
