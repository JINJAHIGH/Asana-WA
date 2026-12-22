import struct
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


class IconTests(unittest.TestCase):
    def test_multiresolution_ico_contains_complete_png_frames(self):
        data = (ROOT / 'assets/asana.ico').read_bytes()
        self.assertEqual(struct.unpack_from('<HHH', data), (0, 1, 7))
        dimensions = []
        for i in range(7):
            w, h, colors, reserved, planes, bits, length, offset = struct.unpack_from('<BBBBHHII', data, 6 + i * 16)
            w, h = w or 256, h or 256
            dimensions.append(w)
            self.assertEqual((h, planes, bits), (w, 1, 32))
            frame = data[offset:offset + length]
            self.assertEqual(len(frame), length)
            self.assertTrue(frame.startswith(b'\x89PNG\r\n\x1a\n'))
            self.assertEqual(struct.unpack_from('>II', frame, 16), (w, h))
            self.assertEqual(frame[25], 6)  # RGBA: preserve transparency.
        self.assertEqual(dimensions, [16, 24, 32, 48, 64, 128, 256])
