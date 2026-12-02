# Windows XP profile

[Русский](XP-IMPLEMENTATION.ru.md) · [WinMim on GitHub](https://github.com/Bu11t0N/WinMim)

Luna Blue is experimental. Version 0.1.6 does not include Windows XP visual resources, and a complete apply and restore cycle for this preview was not verified.

The profile requires a prepared Windows 10 LTSC 2021 x64 VM, Open-Shell 4.4.198, SecureUxTheme 4.0.0 and a compatible personal Luna Blue pack. Use only files you have permission to use. Do not upload personal packs to the repository.

In **Appearances**, select Windows XP and open **XP pack** to see where WinMim expects the prepared files. The [pack reference](../content/xp/pack-reference.json) lists the supported contents and checksums. WinMim does not accept an arbitrary Luna archive as a complete pack. For local preparation, see `python tools/import_xp_assets.py --help` in the source checkout. Keep input files and the output pack outside the repository.

**Prepare Theme** does not apply the profile. The preview may still report that SecureUxTheme requires a restart even after Windows has restarted. Do not bypass that check. Before trying theme application in a test VM, take a snapshot and locate the restore shortcut.
