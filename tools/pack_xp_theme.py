"""Build a validated personal Windows XP theme pack (folder + optional ZIP) for WinMim.

Accepts ANY compatible Windows 10 Luna .msstyles (e.g. Luna10) plus optional
icons, cursors, sounds, Bliss wallpaper, and Open-Shell .skin file, or extracts
original XP icons/cursors/sounds from user-supplied Windows XP media/files.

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

from import_classic95_icons import extract, read_resources
from import_xp_assets import extract_cursors

ICON_ROLES = {
    'computer': 16,
    'documents': 235,
    'network': 18,
    'recycle-empty': 32,
    'recycle-full': 33,
    'programs': 20,
    'settings': 22,
    'search': 23,
    'help': 24,
    'run': 25,
    'shutdown': 26,
    'start': 40,
    'printers': 17,
    'folder-closed': 4,
    'folder-open': 5,
    'drive-removable': 8,
    'drive-fixed': 9,
    'drive-network': 10,
    'drive-disconnected': 11,
    'drive-cd': 12,
    'drive-floppy': 7,
}

SOUND_MAP = {
    'Windows XP Ding.wav': '.Default/.Default',
    'Windows XP Error.wav': '.Default/SystemAsterisk',
    'Windows XP Exclamation.wav': '.Default/SystemExclamation',
    'Windows XP Critical Stop.wav': '.Default/SystemHand',
    'Windows XP Balloon.wav': '.Default/SystemNotification',
    'Windows XP Hardware Insert.wav': '.Default/DeviceConnect',
    'Windows XP Hardware Remove.wav': '.Default/DeviceDisconnect',
    'Windows XP Hardware Fail.wav': '.Default/DeviceFail',
    'Windows XP Battery Low.wav': '.Default/LowBatteryAlarm',
    'Windows XP Battery Critical.wav': '.Default/CriticalBatteryAlarm',
    'Windows XP Notify.wav': '.Default/MailBeep',
    'Windows XP Logon Sound.wav': '.Default/WindowsLogon',
    'Windows XP Logoff Sound.wav': '.Default/WindowsLogoff',
    'Windows XP Shutdown.wav': '.Default/SystemExit',
    'Windows XP Menu Command.wav': '.Default/MenuCommand',
    'Windows XP Minimize.wav': '.Default/Minimize',
    'Windows XP Restore.wav': '.Default/RestoreUp',
    'Windows XP Print complete.wav': '.Default/PrintComplete',
    'Windows XP Recycle.wav': 'Explorer/EmptyRecycleBin',
    'Windows XP Start.wav': 'Explorer/Navigating',
    'Windows XP Pop-up Blocked.wav': 'Explorer/BlockedPopup',
    'Windows XP Information Bar.wav': 'Explorer/SecurityBand',
    'Windows XP Feed Discovered.wav': 'Explorer/FeedDiscovered',
}

CURSOR_NAMES = {
    'arrow': 'Arrow',
    'help': 'Help',
    'hand': 'Hand',
    'appstarting': 'AppStarting',
    'wait': 'Wait',
    'nwpen': 'NWPen',
    'no': 'No',
    'sizens': 'SizeNS',
    'sizewe': 'SizeWE',
    'crosshair': 'Crosshair',
    'ibeam': 'IBeam',
    'sizenwse': 'SizeNWSE',
    'sizenesw': 'SizeNESW',
    'sizeall': 'SizeAll',
    'uparrow': 'UpArrow',
}

CURSOR_USER32_IDS = {
    'Arrow': 100,
    'IBeam': 101,
    'Wait': 102,
    'Crosshair': 103,
    'UpArrow': 104,
    'SizeNWSE': 106,
    'SizeNESW': 107,
    'SizeWE': 108,
    'SizeNS': 109,
    'SizeAll': 110,
    'No': 111,
    'AppStarting': 112,
    'Help': 113,
    'Hand': 114,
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


def verify_ico(data: bytes, name: str) -> None:
    if len(data) < 22 or struct.unpack_from('<HH', data, 0) != (0, 1):
        raise ValueError(f'Invalid ICO file: {name}')


def verify_cur(data: bytes, name: str) -> None:
    if len(data) < 22 or struct.unpack_from('<HH', data, 0) != (0, 2):
        raise ValueError(f'Invalid CUR file: {name}')


def verify_wav(data: bytes, name: str) -> None:
    if len(data) < 12 or data[:4] != b'RIFF' or data[8:12] != b'WAVE':
        raise ValueError(f'Invalid WAV file: {name}')


def build_pack(
    luna: Path,
    output: Path,
    *,
    color: str = 'NormalColor',
    size: str = 'NormalSize',
    wallpaper: Path | None = None,
    menu_skin: Path | None = None,
    icons_dir: Path | None = None,
    cursors_dir: Path | None = None,
    sounds_dir: Path | None = None,
    shell32: Path | None = None,
    user32: Path | None = None,
    notepad: Path | None = None,
    zip_output: Path | None = None,
) -> dict:
    payload: dict[str, bytes] = {}
    manifest: dict = {
        'schemaVersion': 1,
        'build': 0,
        'source': 'Personal Windows XP pack assembled with tools/pack_xp_theme.py',
        'license': 'User-supplied personal Windows XP resources; not redistributed by WinMim.',
        'style': '',
        'color': color,
        'size': size,
        'wallpaper': None,
        'menuSkin': None,
        'icons': {},
        'sounds': {},
        'cursors': {},
        'files': [],
    }

    # 1. Visual style (.msstyles + optional .mui/shellstyle.dll)
    if luna.is_file():
        data = luna.read_bytes()
        verify_resource_pe(data, luna.name)
        rel = f'Luna/{luna.name}'
        payload[rel] = data
        manifest['style'] = rel
    elif luna.is_dir():
        msstyles = sorted(luna.rglob('*.msstyles'))
        if not msstyles:
            raise ValueError(f'No .msstyles found under {luna}')
        chosen = next((p for p in msstyles if 'luna' in p.name.lower()), msstyles[0])
        for p in sorted(luna.rglob('*')):
            if not p.is_file() or p.is_symlink():
                continue
            ext = p.suffix.lower()
            if ext not in ('.msstyles', '.mui', '.dll', '.jpg', '.jpeg', '.png', '.bmp', '.skin'):
                continue
            data = p.read_bytes()
            if ext in ('.msstyles', '.mui', '.dll', '.skin'):
                verify_resource_pe(data, p.name)
            rel = 'Luna/' + p.relative_to(luna).as_posix()
            payload[rel] = data
            if p == chosen:
                manifest['style'] = rel
            elif ext == '.skin' and manifest['menuSkin'] is None:
                manifest['menuSkin'] = rel
            elif ext in ('.jpg', '.jpeg', '.png', '.bmp') and wallpaper is None:
                if 'bliss' in p.stem.lower() or manifest['wallpaper'] is None:
                    manifest['wallpaper'] = rel
    else:
        raise ValueError(f'--luna path not found: {luna}')

    # 2. Wallpaper
    if wallpaper is not None:
        rel = f'Luna/{wallpaper.name}'
        payload[rel] = wallpaper.read_bytes()
        manifest['wallpaper'] = rel

    # 3. Open-Shell Menu Skin
    if menu_skin is not None:
        data = menu_skin.read_bytes()
        verify_resource_pe(data, menu_skin.name)
        rel = f'Menu/{menu_skin.name}'
        payload[rel] = data
        manifest['menuSkin'] = rel

    # 4. Icons (from shell32.dll / notepad.exe and/or directory of .ico)
    if shell32 is not None:
        extracted = extract(shell32.read_bytes())
        for role, res_id in ICON_ROLES.items():
            if res_id in extracted:
                data = extracted[res_id]
                verify_ico(data, f'{role}.ico')
                rel = f'Icons/{role}.ico'
                payload[rel] = data
                manifest['icons'][role] = rel
    if notepad is not None:
        extracted_np = extract(notepad.read_bytes())
        if extracted_np:
            data = next(iter(extracted_np.values()))
            verify_ico(data, 'notepad.ico')
            payload['Icons/notepad.ico'] = data
            manifest['icons']['notepad'] = 'Icons/notepad.ico'
    if icons_dir is not None:
        for p in sorted(icons_dir.glob('*.ico')):
            role = p.stem.lower()
            data = p.read_bytes()
            verify_ico(data, p.name)
            rel = f'Icons/{role}.ico'
            payload[rel] = data
            manifest['icons'][role] = rel

    # 5. Cursors (from user32.dll and/or directory of .cur)
    if user32 is not None:
        extracted_cur = extract_cursors(user32.read_bytes())
        for name, res_id in CURSOR_USER32_IDS.items():
            if res_id in extracted_cur:
                data = extracted_cur[res_id]
                verify_cur(data, f'{name}.cur')
                rel = f'Cursors/{name}.cur'
                payload[rel] = data
                manifest['cursors'][name] = rel
    if cursors_dir is not None:
        for p in sorted(cursors_dir.glob('*.cur')):
            mapped = CURSOR_NAMES.get(p.stem.lower())
            if mapped:
                data = p.read_bytes()
                verify_cur(data, p.name)
                rel = f'Cursors/{mapped}.cur'
                payload[rel] = data
                manifest['cursors'][mapped] = rel

    # 6. Sounds (from Windows XP Media directory)
    if sounds_dir is not None:
        by_lower = {k.lower(): v for k, v in SOUND_MAP.items()}
        for p in sorted(sounds_dir.glob('*.wav')):
            event = by_lower.get(p.name.lower())
            if event:
                data = p.read_bytes()
                verify_wav(data, p.name)
                rel = f'Sounds/{p.name}'
                payload[rel] = data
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
        with zipfile.ZipFile(zip_output, 'w', compression=zipfile.ZIP_DEFLATED) as zf:
            zf.writestr('manifest.json', manifest_text.encode('utf-8'))
            for name, data in sorted(payload.items()):
                zf.writestr(name, data)

    return manifest


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--luna', type=Path, required=True, help='Luna .msstyles file or extracted Luna theme folder')
    parser.add_argument('--output', type=Path, required=True, help='Output directory for the ready XP pack')
    parser.add_argument('--zip', type=Path, dest='zip_output', help='Optional output .zip archive ready to import in WinMim GUI')
    parser.add_argument('--color', default='NormalColor', choices=['NormalColor', 'Homestead', 'Metallic'], help='Luna color scheme')
    parser.add_argument('--size', default='NormalSize', help='Visual style size (default: NormalSize)')
    parser.add_argument('--wallpaper', type=Path, help='Optional Bliss wallpaper (.jpg/.png/.bmp)')
    parser.add_argument('--menu-skin', type=Path, help='Optional Open-Shell .skin file')
    parser.add_argument('--icons', type=Path, help='Optional folder containing named .ico files (computer.ico, documents.ico, ...)')
    parser.add_argument('--cursors', type=Path, help='Optional folder containing named .cur files (Arrow.cur, Wait.cur, ...)')
    parser.add_argument('--sounds', type=Path, help='Optional folder containing Windows XP .wav files (e.g. C:\\Windows\\Media from XP)')
    parser.add_argument('--shell32', type=Path, help='Optional XP shell32.dll to extract standard XP icons (parsed as data only)')
    parser.add_argument('--user32', type=Path, help='Optional XP user32.dll to extract standard XP cursors (parsed as data only)')
    parser.add_argument('--notepad', type=Path, help='Optional XP notepad.exe to extract Notepad icon (parsed as data only)')
    args = parser.parse_args()
    manifest = build_pack(
        args.luna,
        args.output,
        color=args.color,
        size=args.size,
        wallpaper=args.wallpaper,
        menu_skin=args.menu_skin,
        icons_dir=args.icons,
        cursors_dir=args.cursors,
        sounds_dir=args.sounds,
        shell32=args.shell32,
        user32=args.user32,
        notepad=args.notepad,
        zip_output=args.zip_output,
    )
    print(
        f"Built XP pack in {args.output}: {len(manifest['files'])} files "
        f"(style={manifest['style']}, color={manifest['color']}, "
        f"icons={len(manifest['icons'])}, cursors={len(manifest['cursors'])}, sounds={len(manifest['sounds'])})"
    )
    if args.zip_output:
        print(f"ZIP archive ready for WinMim GUI import: {args.zip_output}")


if __name__ == '__main__':
    main()
