import json
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'tools'))

import pack_seven_theme


def resource_only_pe() -> bytes:
    buf = bytearray(128)
    buf[0:2] = b'MZ'
    buf[60:64] = (64).to_bytes(4, 'little')
    buf[64:68] = b'PE\x00\x00'
    return bytes(buf)


def minimal_cur() -> bytes:
    return bytes.fromhex(
        '00000200010001010000000000003000000016000000'
        '28000000010000000200000001002000000000000400000000000000000000000000000000000000FF00FFFF00000000'
    )


def minimal_wav() -> bytes:
    # Minimal valid RIFF/WAVE header (44 bytes total, RIFF size == 36)
    return b'RIFF' + (36).to_bytes(4, 'little') + b'WAVEfmt ' + (16).to_bytes(4, 'little') + (
        b'\x01\x00\x01\x00\x22\x56\x00\x00\x44\xac\x00\x00\x02\x00\x10\x00'
    ) + b'data' + (0).to_bytes(4, 'little')


class PackSevenThemeTests(unittest.TestCase):
    def test_builds_manifest_and_zip_with_icons_cursors_and_sounds(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            style_dir = root / 'style_src'
            style_dir.mkdir()
            (style_dir / 'style.msstyles').write_bytes(resource_only_pe())
            wall = root / 'Harmony.jpg'
            wall.write_bytes(b'\xff\xd8\xff\xd9')
            orb = root / '6805.png'
            orb.write_bytes(b'\x89PNG\r\n\x1a\n\x00\x00\x00\rIHDR')
            icons_dir = root / 'icons_src'
            icons_dir.mkdir()
            (icons_dir / 'imageres.dll').write_bytes(resource_only_pe())
            (icons_dir / 'pnidui.dll').write_bytes(resource_only_pe())
            cursors_dir = root / 'cursors_src'
            cursors_dir.mkdir()
            (cursors_dir / 'aero_arrow.cur').write_bytes(minimal_cur())
            (cursors_dir / 'aero_busy.ani').write_bytes(b'RIFF\x04\x00\x00\x00ACON')
            sounds_dir = root / 'sounds_src'
            sounds_dir.mkdir()
            (sounds_dir / 'Windows Logon Sound.wav').write_bytes(minimal_wav())
            out_dir = root / 'out_pack'
            out_zip = root / 'seven-pack.zip'

            manifest = pack_seven_theme.build_pack(
                style_dir,
                out_dir,
                wallpaper=wall,
                start_button=orb,
                icons_dir=icons_dir,
                cursors_dir=cursors_dir,
                sounds_dir=sounds_dir,
                zip_output=out_zip,
            )

            self.assertEqual(manifest['style'], 'Aero/style.msstyles')
            self.assertEqual(manifest['wallpaper'], 'Wallpaper/Harmony.jpg')
            self.assertEqual(manifest['startButton'], 'StartButton/6805.png')
            self.assertEqual(manifest['cursors']['Arrow'], 'Cursors/aero_arrow.cur')
            self.assertEqual(manifest['cursors']['Wait'], 'Cursors/aero_busy.ani')
            self.assertEqual(manifest['sounds']['.Default/WindowsLogon'], 'Media/Windows Logon Sound.wav')
            self.assertTrue((out_dir / 'Resources' / 'manifest.json').is_file())
            self.assertTrue(out_zip.is_file())
            with zipfile.ZipFile(out_zip, 'r') as zf:
                names = set(zf.namelist())
                self.assertIn('manifest.json', names)
                self.assertIn('Resources/manifest.json', names)
                self.assertIn('Resources/imageres.dll', names)
                self.assertIn('Cursors/aero_busy.ani', names)
                parsed = json.loads(zf.read('manifest.json').decode('utf-8'))
                self.assertEqual(parsed['style'], 'Aero/style.msstyles')

    def test_rejects_executable_pe_entry_point(self):
        bad = bytearray(resource_only_pe())
        bad[104] = 1
        with self.assertRaises(ValueError):
            pack_seven_theme.verify_resource_pe(bytes(bad), 'bad.msstyles')


if __name__ == '__main__':
    unittest.main()
