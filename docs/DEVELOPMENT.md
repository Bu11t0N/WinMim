# Build and test WinMim

[Русский](DEVELOPMENT.ru.md) · [Home](../README.md)

On Windows, install the .NET 10 SDK, Python 3.10 or later, and 7-Zip. From the repository root in PowerShell:

```powershell
python -m pip install -r requirements-dev.txt
.\tools\build.ps1 -PrepareNative
python -m unittest discover -s tests -p 'test_*.py'
python tools/verify_native.py
```

The first build prepares the pinned Windhawk and RetroBar components. For later builds, omit `-PrepareNative` if the prepared native files are unchanged.

The desktop app is built to `build/app/WinMim.exe`, and the CLI to `build/cli/AeroForge.Cli.exe`. The [Validate workflow](../.github/workflows/validate.yml) shows how to build the x64 MSI with WiX.

| Directory | Contents |
| --- | --- |
| `src/AeroForge.App` and `src/AeroForge.Cli` | Desktop UI and CLI |
| `src/AeroForge.Core` | Profiles, state journal and recovery |
| `src/WinMim.Native` and `vendor/windhawk-mods` | Native shell modules and upstream sources |
| `tools` and `tests` | Build, packaging and verification |

Build checks do not prove that a theme works. Test apply and restore in a Windows VM with a snapshot; for a shell change, also test recovery after an interrupted apply and after reboot. Record the Windows build, profile and dependency versions.
