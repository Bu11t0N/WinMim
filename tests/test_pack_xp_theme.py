import json
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'tools'))

import pack_xp_theme


def resource_only_pe() -> bytes:
    buf = bytearray(128)
    buf[0:2] = b'MZ'
    buf[60:64] = (64).to_bytes(4, 'little')
    buf[64:68] = b'PE\x00\x00'
    return bytes(buf)


def minimal_ico() -> bytes:
    return bytes.fromhex(
        '00000100010001010000010020003000000016000000'
        '28000000010000000200000001002000000000000400000000000000000000000000000000000000FF00FFFF00000000'
    )


class PackXpThemeTests(unittest.TestCase):
    def test_builds_manifest_and_zip_from_luna_and_optional_assets(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            luna_dir = root / 'luna_src'
            luna_dir.mkdir()
            (luna_dir / 'Luna.msstyles').write_bytes(resource_only_pe())
            (luna_dir / 'Bliss.jpg').write_bytes(b'\xff\xd8\xff\xd9')
            icons_dir = root / 'icons_src'
            icons_dir.mkdir()
            (icons_dir / 'computer.ico').write_bytes(minimal_ico())
            out_dir = root / 'out_pack'
            out_zip = root / 'xp-pack.zip'

            manifest = pack_xp_theme.build_pack(
                luna_dir,
                out_dir,
                color='Metallic',
                icons_dir=icons_dir,
                zip_output=out_zip,
            )

            self.assertEqual(manifest['style'], 'Luna/Luna.msstyles')
            self.assertEqual(manifest['wallpaper'], 'Luna/Bliss.jpg')
            self.assertEqual(manifest['color'], 'Metallic')
            self.assertEqual(manifest['icons']['computer'], 'Icons/computer.ico')
            self.assertTrue((out_dir / 'manifest.json').is_file())
            self.assertTrue(out_zip.is_file())
            with zipfile.ZipFile(out_zip, 'r') as zf:
                names = set(zf.namelist())
                self.assertIn('manifest.json', names)
                self.assertIn('Luna/Luna.msstyles', names)
                self.assertIn('Icons/computer.ico', names)
                parsed = json.loads(zf.read('manifest.json').decode('utf-8'))
                self.assertEqual(parsed['style'], 'Luna/Luna.msstyles')

    def test_rejects_executable_pe_entry_point(self):
        bad = bytearray(resource_only_pe())
        bad[104] = 1  # AddressOfEntryPoint != 0
        with self.assertRaises(ValueError):
            pack_xp_theme.verify_resource_pe(bytes(bad), 'bad.msstyles')


if __name__ == '__main__':
    unittest.main()
