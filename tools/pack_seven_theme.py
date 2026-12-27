"""Build a validated personal Windows 7 Aero theme pack (folder + ZIP) for WinMim.

Accepts a Windows 7 .msstyles folder (e.g. W7Aero-Redstone), wallpaper,
3-state Start Orb PNG (e.g. 6805.png), Windows 7 resource-only icon DLLs
(matching PrivateIconPack.SupportedLibraries), Aero cursors (.cur/.ani), and
Windows 7 WAV sounds.

No DLL/EXE is ever executed; PE files are parsed purely as data and verified
to be resource-only (AddressOfEntryPoint == 0) before inclusion in the pack.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import shutil
import struct
import zipfile
from pathlib import Path

SEVEN_SOUND_MAP = {
    'Windows Balloon.wav': '.Default/.Default',  # also fallback for SystemNotification
    'Windows Battery Critical.wav': '.Default/CriticalBatteryAlarm',
    'Windows Battery Low.wav': '.Default/LowBatteryAlarm',
    'Windows Critical Stop.wav': '.Default/SystemHand',
    'Windows Default.wav': '.Default/.Default',
    'Windows Ding.wav': '.Default/SystemAsterisk',
    'Windows Exclamation.wav': '.Default/SystemExclamation',
    'Windows Feed Discovered.wav': 'Explorer/FeedDiscovered',
    'Windows Hardware Fail.wav': '.Default/DeviceFail',
    'Windows Hardware Insert.wav': '.Default/DeviceConnect',
    'Windows Hardware Remove.wav': '.Default/DeviceDisconnect',
    'Windows Information Bar.wav': 'Explorer/SecurityBand',
    'Windows Logoff Sound.wav': '.Default/WindowsLogoff',
    'Windows Logon Sound.wav': '.Default/WindowsLogon',
    'Windows Menu Command.wav': '.Default/MenuCommand',
    'Windows Minimize.wav': '.Default/Minimize',
    'Windows Navigation Start.wav': 'Explorer/Navigating',
    'Windows Notify.wav': '.Default/MailBeep',
    'Windows Pop-up Blocked.wav': 'Explorer/BlockedPopup',
    'Windows Print complete.wav': '.Default/PrintComplete',
    'Windows Recycle.wav': 'Explorer/EmptyRecycleBin',
    'Windows Restore.wav': '.Default/RestoreUp',
    'Windows Shutdown.wav': '.Default/SystemExit',
    'Windows User Account Control.wav': '.Default/WindowsUAC',
}

# Exact 25 event keys matching SevenSounds.cs
SEVEN_EVENT_TO_WAV = {
    '.Default/.Default': 'Windows Default.wav',
    '.Default/SystemAsterisk': 'Windows Ding.wav',
    '.Default/SystemExclamation': 'Windows Exclamation.wav',
    '.Default/SystemHand': 'Windows Critical Stop.wav',
    '.Default/SystemNotification': 'Windows Balloon.wav',
    '.Default/DeviceConnect': 'Windows Hardware Insert.wav',
    '.Default/DeviceDisconnect': 'Windows Hardware Remove.wav',
    '.Default/DeviceFail': 'Windows Hardware Fail.wav',
    '.Default/LowBatteryAlarm': 'Windows Battery Low.wav',
    '.Default/CriticalBatteryAlarm': 'Windows Battery Critical.wav',
    '.Default/MailBeep': 'Windows Notify.wav',
    '.Default/WindowsLogon': 'Windows Logon Sound.wav',
    '.Default/WindowsLogoff': 'Windows Logoff Sound.wav',
    '.Default/SystemExit': 'Windows Shutdown.wav',
    '.Default/MenuCommand': 'Windows Menu Command.wav',
    '.Default/Minimize': 'Windows Minimize.wav',
    '.Default/RestoreUp': 'Windows Restore.wav',
    '.Default/RestoreDown': 'Windows Restore.wav',
    '.Default/PrintComplete': 'Windows Print complete.wav',
    '.Default/WindowsUAC': 'Windows User Account Control.wav',
    'Explorer/EmptyRecycleBin': 'Windows Recycle.wav',
    'Explorer/Navigating': 'Windows Navigation Start.wav',
    'Explorer/BlockedPopup': 'Windows Pop-up Blocked.wav',
    'Explorer/SecurityBand': 'Windows Information Bar.wav',
    'Explorer/FeedDiscovered': 'Windows Feed Discovered.wav',
}

CURSOR_FILE_TO_ROLE = {
    'aero_arrow.cur': 'Arrow',
    'aero_helpsel.cur': 'Help',
    'aero_link.cur': 'Hand',
    'aero_working.ani': 'AppStarting',
    'aero_busy.ani': 'Wait',
    'aero_pen.cur': 'NWPen',
    'aero_unavail.cur': 'No',
    'aero_ns.cur': 'SizeNS',
    'aero_ew.cur': 'SizeWE',
    'aero_nwse.cur': 'SizeNWSE',
    'aero_nesw.cur': 'SizeNESW',
    'aero_move.cur': 'SizeAll',
    'aero_up.cur': 'UpArrow',
}

SUPPORTED_ICON_LIBS = {
    s.lower(): s for s in (
        'aclui.dll appwiz.cpl.dll basebrd.dll batmeter.dll changepk.exe.dll cleanmgr.exe.dll '
        'cscui.dll DDORes.dll DeviceCenter.dll DevicePairing.dll DevicePairingFolder.dll '
        'DevicePairingWizard.exe.dll devmgr.dll Display.dll dmdskres.dll dsui.dll explorer.exe.dll '
        'explorerframe.dll FileHistory.exe.dll fontext.dll hdwwiz.cpl.dll hdwwiz.exe.dll '
        'HelpPane.exe.dll hotplug.dll imageres.dll imagesp1.dll joy.cpl.dll magnify.exe.dll '
        'main.cpl.dll mmres.dll mmsys.cpl.dll modemui.dll ndadmin.exe.dll networkexplorer.dll '
        'newdev.dll newdev.exe.dll notepad.exe.dll pnidui.dll regedit.exe.dll SensorsCpl.dll sethc.exe.dll '
        'setupapi.dll shell32.dll shellbrd.dll SmartScreenSettings.exe.dll SndVolSSO.dll '
        'stobject.dll SyncCenter.dll taskmgr.exe.dll themeui.dll UserAccountControlSettings.exe.dll '
        'winver.exe.dll WorkFolders.exe.dll WorkFoldersControl.dll WorkFoldersRes.dll wuapi.dll zipfldr.dll'
    ).split()
}


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def verify_resource_pe(data: bytes, name: str) -> None:
    if len(data) < 64 or data[:2] != b'MZ':
        raise ValueError(f'Not a PE file: {name}')
    pe = struct.unpack_from('<i', data, 60)[0]
    if pe < 64 or pe > len(data) - 44 or data[pe:pe + 4] != b'PE\x00\x00':
        raise ValueError(f'Invalid PE header: {name}')
    entry_rva = struct.unpack_from('<I', data, pe + 40)[0]
    if entry_rva != 0:
        raise ValueError(f'PE has executable entry point (must be resource-only): {name}')


def verify_cursor(data: bytes, name: str) -> None:
    lower = name.lower()
    if lower.endswith('.cur'):
        if len(data) < 22 or struct.unpack_from('<HH', data, 0) != (0, 2):
            raise ValueError(f'Invalid CUR file: {name}')
    elif lower.endswith('.ani'):
        if len(data) < 12 or data[:4] != b'RIFF' or data[8:12] != b'ACON':
            raise ValueError(f'Invalid ANI cursor file: {name}')
    else:
        raise ValueError(f'Unsupported cursor format: {name}')


def verify_wav(data: bytes, name: str) -> None:
    if len(data) < 12 or data[:4] != b'RIFF' or data[8:12] != b'WAVE':
        raise ValueError(f'Invalid WAV file: {name}')
    chunk_size = struct.unpack_from('<I', data, 4)[0]
    if chunk_size != len(data) - 8:
        raise ValueError(f'Invalid WAV RIFF size: {name}')


def build_pack(
    style_dir: Path,
    output: Path,
    *,
    wallpaper: Path | None = None,
    start_button: Path | None = None,
    icons_dir: Path | None = None,
    cursors_dir: Path | None = None,
    sounds_dir: Path | None = None,
    zip_output: Path | None = None,
) -> dict:
    payload: dict[str, bytes] = {}
    manifest: dict = {
        'schemaVersion': 1,
        'source': 'Windows 7 Aero pack assembled with tools/pack_seven_theme.py',
        'license': 'Personal/redistributable Windows 7 visual & resource assets.',
        'style': '',
        'color': 'NormalColor',
        'size': 'NormalSize',
        'wallpaper': None,
        'startButton': None,
        'cursors': {},
        'sounds': {},
        'files': [],
    }

    # 1. Visual style (.msstyles + shellstyle.dll + .mui)
    if style_dir.is_file():
        data = style_dir.read_bytes()
        verify_resource_pe(data, style_dir.name)
        rel = f'Aero/{style_dir.name}'
        payload[rel] = data
        manifest['style'] = rel
    elif style_dir.is_dir():
        msstyles = sorted(style_dir.rglob('*.msstyles'))
        if not msstyles:
            raise ValueError(f'No .msstyles found under {style_dir}')
        for p in sorted(style_dir.rglob('*')):
            if not p.is_file() or p.is_symlink():
                continue
            ext = p.suffix.lower()
            if ext not in ('.msstyles', '.dll', '.mui'):
                continue
            data = p.read_bytes()
            verify_resource_pe(data, p.name)
            rel = 'Aero/' + p.relative_to(style_dir).as_posix()
            payload[rel] = data
            if p == msstyles[0]:
                manifest['style'] = rel
    else:
        raise ValueError(f'--style path not found: {style_dir}')

    # 2. Wallpaper
    if wallpaper is not None:
        ext = wallpaper.suffix.lower()
        if ext not in ('.jpg', '.jpeg', '.png', '.bmp'):
            raise ValueError(f'Unsupported wallpaper extension: {wallpaper}')
        rel = f'Wallpaper/{wallpaper.name}'
        payload[rel] = wallpaper.read_bytes()
        manifest['wallpaper'] = rel

    # 3. Start Orb (3-state PNG)
    if start_button is not None:
        sb_bytes = start_button.read_bytes()
        if sb_bytes[:8] != b'\x89PNG\r\n\x1a\n':
            raise ValueError(f'Start button must be a PNG file: {start_button}')
        rel = f'StartButton/{start_button.name}'
        payload[rel] = sb_bytes
        manifest['startButton'] = rel

    # 4. Icon libraries -> Resources/<lib> + Resources/manifest.json (PrivateIconPack)
    if icons_dir is not None:
        res_files: list[dict[str, str]] = []
        for p in sorted(icons_dir.glob('*.dll')):
            canonical = SUPPORTED_ICON_LIBS.get(p.name.lower())
            if not canonical:
                continue
            data = p.read_bytes()
            verify_resource_pe(data, canonical)
            payload[f'Resources/{canonical}'] = data
            res_files.append({'fileName': canonical, 'sha256': sha256(data)})
        if not res_files:
            raise ValueError(f'No supported PrivateIconPack DLLs found in {icons_dir}')
        res_manifest = {
            'source': 'Windows 7 Aero resource-only icon libraries',
            'files': res_files,
        }
        res_manifest_bytes = (json.dumps(res_manifest, indent=2, ensure_ascii=False) + '\n').encode('utf-8')
        payload['Resources/manifest.json'] = res_manifest_bytes

    # 5. Cursors (.cur / .ani)
    if cursors_dir is not None:
        for p in sorted(cursors_dir.iterdir()):
            if not p.is_file() or p.is_symlink():
                continue
            role = CURSOR_FILE_TO_ROLE.get(p.name.lower())
            if not role:
                continue
            data = p.read_bytes()
            verify_cursor(data, p.name)
            rel = f'Cursors/{p.name}'
            payload[rel] = data
            manifest['cursors'][role] = rel

    # 6. Sounds (.wav)
    if sounds_dir is not None:
        avail = {p.name.lower(): p for p in sounds_dir.glob('*.wav')}
        added_rel: dict[str, str] = {}
        for event, wav_name in SEVEN_EVENT_TO_WAV.items():
            p = avail.get(wav_name.lower())
            if p is None:
                continue
            rel = added_rel.get(wav_name.lower())
            if rel is None:
                data = p.read_bytes()
                verify_wav(data, p.name)
                rel = f'Media/{p.name}'
                payload[rel] = data
                added_rel[wav_name.lower()] = rel
            manifest['sounds'][event] = rel

    manifest['files'] = [
        {'name': name, 'sha256': sha256(data)}
        for name, data in sorted(payload.items(), key=lambda kv: kv[0].lower())
    ]

    if output.exists():
        shutil.rmtree(output)
    output.mkdir(parents=True, exist_ok=True)
    for name, data in payload.items():
        dest = output / Path(name)
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_bytes(data)
    manifest_text = json.dumps(manifest, indent=2, ensure_ascii=False) + '\n'
    (output / 'manifest.json').write_text(manifest_text, encoding='utf-8')

    if zip_output is not None:
        zip_output.parent.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(zip_output, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
            zf.writestr('manifest.json', manifest_text.encode('utf-8'))
            for name, data in sorted(payload.items()):
                zf.writestr(name, data)

    return manifest


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--style', type=Path, required=True, help='Windows 7 .msstyles file or extracted style directory')
    parser.add_argument('--output', type=Path, required=True, help='Output directory for the ready Windows 7 pack')
    parser.add_argument('--zip', type=Path, dest='zip_output', help='Optional output .zip archive ready for WinMim import')
    parser.add_argument('--wallpaper', type=Path, help='Windows 7 wallpaper (.jpg/.png/.bmp)')
    parser.add_argument('--start-button', type=Path, dest='start_button', help='3-state Windows 7 Start Orb PNG')
    parser.add_argument('--icons', type=Path, help='Folder containing resource-only Windows 7 icon DLLs')
    parser.add_argument('--cursors', type=Path, help='Folder containing Windows 7 Aero .cur/.ani cursors')
    parser.add_argument('--sounds', type=Path, help='Folder containing Windows 7 .wav sound files')
    args = parser.parse_args()
    manifest = build_pack(
        args.style,
        args.output,
        wallpaper=args.wallpaper,
        start_button=args.start_button,
        icons_dir=args.icons,
        cursors_dir=args.cursors,
        sounds_dir=args.sounds,
        zip_output=args.zip_output,
    )
    print(
        f"Built Seven pack in {args.output}: {len(manifest['files'])} files "
        f"(style={manifest['style']}, cursors={len(manifest['cursors'])}, sounds={len(manifest['sounds'])})"
    )
    if args.zip_output:
        print(f"ZIP archive ready for WinMim: {args.zip_output}")


if __name__ == '__main__':
    main()
