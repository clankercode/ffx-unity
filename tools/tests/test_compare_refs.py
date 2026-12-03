"""Exercise the CLI with synthetic RGB images, never with game assets."""
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from PIL import Image

SCRIPT = Path(__file__).resolve().parents[1] / "compare-refs.py"


class CompareRefsTest(unittest.TestCase):
    def test_missing_input_reports_path_without_traceback_or_diff(self):
        for missing_actual in (True, False):
            with self.subTest(missing_actual=missing_actual), tempfile.TemporaryDirectory() as directory:
                actual, ref, diff = (Path(directory) / f"{name}.png" for name in ("actual", "ref", "diff"))
                missing, existing = (actual, ref) if missing_actual else (ref, actual)
                Image.new("RGB", (1, 1)).save(existing)
                result = subprocess.run([sys.executable, "-I", str(SCRIPT), str(actual), str(ref),
                                         "--diff", str(diff)], capture_output=True, text=True)
                self.assertEqual(result.returncode, 2, result.stderr)
                self.assertIn(str(missing), result.stderr)
                self.assertNotIn("Traceback", result.stderr)
                self.assertFalse(diff.exists())

    def test_resizes_and_reports_channel_deltas_on_tolerance_failure(self):
        with tempfile.TemporaryDirectory() as directory:
            actual, ref, diff = (Path(directory) / f"{name}.png" for name in ("actual", "ref", "diff"))
            Image.new("RGB", (2, 2), (13, 5, 1)).save(actual)
            Image.new("RGB", (4, 3), (10, 20, 4)).save(ref)
            result = subprocess.run([sys.executable, "-I", str(SCRIPT), str(actual), str(ref),
                                     "--diff", str(diff), "--tolerance", "6"], capture_output=True, text=True)
            self.assertEqual(result.returncode, 1, result.stderr)
            self.assertIn("mean RGB: 7.000", result.stdout)
            self.assertIn("R=3.000 G=15.000 B=3.000", result.stdout)
            with Image.open(diff) as image:
                self.assertEqual(image.size, (4, 3))
                self.assertEqual(image.getpixel((0, 0)), (3, 15, 3))
