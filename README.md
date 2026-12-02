# WinMim

[Русский](README.ru.md)

WinMim is an experimental tool for bringing back the look and desktop behavior of older Windows versions on modern Windows.

## Preview 0.1.6

[Download the preview](https://github.com/Bu11t0N/WinMim/releases/tag/v0.1.6) · [Changelog](CHANGELOG.md)

The unsigned x64 installer requires the **.NET 10 Desktop Runtime (x64)**. It installs WinMim, WinMim Files and a separate **WinMim Restore Desktop** shortcut. Installing the app does not apply a theme.

Theme application is currently restricted to a prepared Windows 10 LTSC 2021 test VM. Windows 11 is a target, not a supported host in this preview. Use a disposable VM and take a snapshot before trying theme changes.

| Profile | Status in this preview |
| --- | --- |
| Windows 95 and other classic profiles | Experimental. The Windows 95 setup can prepare Open-Shell; a complete apply and restore cycle was not verified for 0.1.6. |
| Windows XP | Experimental Luna Blue profile. Requires a [separately prepared pack](docs/XP-IMPLEMENTATION.md). SecureUxTheme preparation still has an unresolved restart check, and a complete apply and restore cycle was not verified for 0.1.6. |
| Windows 7 | Experimental. Needs additional visual resources and components not bundled with WinMim. |

## Using the preview

1. Open **WinMim Preview** from Start. On **Appearances**, select a profile to see its requirements. **Prepare Theme** checks dependencies; it does not apply the theme.
2. On the prepared test system, use **Apply** to change the desktop. Some steps need administrator approval and restart Explorer.
3. Before uninstalling, use the restore action on **Appearances**. If the main window is unavailable, run **WinMim Restore Desktop** from Start, or run `"C:\Program Files\WinMim\WinMim.exe" --restore-theme` from Task Manager as the same Windows user. Theme restore does not uninstall external dependencies.

The app offers English and Russian under **Settings** on the Appearances screen. Restart WinMim after changing the language.

## Development

[Build and test](docs/DEVELOPMENT.md) · [Contributing](CONTRIBUTING.md) · [Screenshots from earlier builds](assets/screenshots/README.md)

Original WinMim code is licensed under [GPL-3.0](LICENSE). Upstream components retain their own [licenses and attribution](THIRD-PARTY-NOTICES.md). WinMim does not bundle proprietary Windows theme packs and is not affiliated with Microsoft.
