"""tools/log-scan.py on synthetic player logs (lane B130), never on real ones."""
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[1] / "log-scan.py"

PORTRAIT = """ArgumentNullException: Value cannot be null.
Parameter name: material
  at UnityEngine.Rendering.CommandBuffer.DrawRenderer (UnityEngine.Renderer renderer, UnityEngine.Material material, System.Int32 submeshIndex, System.Int32 shaderPass) [0x00054] in <a556>:0
  at FFXU.Runtime.UI.Battle.BattlePortraits.DrawCell (UnityEngine.Rendering.CommandBuffer cmd) [0x0089d] in <81b9>:0
  at FFXU.Runtime.UI.Battle.BattlePortraits.Render (UnityEngine.Rendering.ScriptableRenderContext context) [0x001d8] in <81b9>:0
  at (wrapper delegate-invoke) System.Action`2[UnityEngine.Rendering.ScriptableRenderContext].invoke_void_T1_T2(UnityEngine.Rendering.ScriptableRenderContext)

"""
OTHER = """NullReferenceException: Object reference not set to an instance of an object
  at FFXU.Runtime.Setup.SetupBrowser.UsefulMounts (System.Collections.Generic.IEnumerable`1[T] mounts) [0x00010] in <81b9>:0

"""
NATIVE = "VIRTUOS ERROR: Unable to get open reader stream to file '../../../x/font_00_1.dds.phyre'!\n"


def run(text: str, *args: str) -> subprocess.CompletedProcess:
    with tempfile.TemporaryDirectory() as directory:
        log = Path(directory) / "player.log"
        log.write_text(text, encoding="utf-8")
        return subprocess.run([sys.executable, "-I", str(SCRIPT), *args, str(log)], capture_output=True, text=True)


class LogScanTest(unittest.TestCase):
    def test_a_repeated_exception_fails_and_names_message_and_our_frame(self):
        result = run("ffx: start\n" + PORTRAIT * 11)
        self.assertEqual(result.returncode, 1, result.stdout)
        self.assertIn("log-scan: FAIL", result.stdout)
        self.assertIn("11  ArgumentNullException: Value cannot be null. Parameter name: material", result.stdout)
        self.assertIn("@ FFXU.Runtime.UI.Battle.BattlePortraits.DrawCell (in UnityEngine.Rendering.CommandBuffer.DrawRenderer)",
                      result.stdout)

    def test_at_the_threshold_it_passes_but_still_lists_the_exception(self):
        result = run(PORTRAIT * 10 + OTHER)
        self.assertEqual(result.returncode, 0, result.stdout)
        self.assertIn("log-scan: ok", result.stdout)
        self.assertIn("10  ArgumentNullException", result.stdout)
        self.assertIn("1  NullReferenceException", result.stdout)
        self.assertIn("@ FFXU.Runtime.Setup.SetupBrowser.UsefulMounts", result.stdout)

    def test_kinds_are_counted_apart(self):
        result = run(PORTRAIT * 6 + OTHER * 6)
        self.assertEqual(result.returncode, 0, result.stdout)
        self.assertIn("12 exception/error line(s) in 2 kind(s)", result.stdout)

    def test_allowed_native_lines_never_fail_and_give_a_reason(self):
        result = run(NATIVE * 500 + "SteamAPI_Init() failed\n")
        self.assertEqual(result.returncode, 0, result.stdout)
        self.assertIn("501 allowed native line(s)", result.stdout)
        self.assertIn("allowed    500", result.stdout)
        self.assertIn("battle font pages", result.stdout)

    def test_unity_error_lines_count(self):
        result = run("Error: shader compile failed for pass 0\n" * 12)
        self.assertEqual(result.returncode, 1, result.stdout)
        self.assertIn("error: Error: shader compile failed for pass N", result.stdout)

    def test_max_and_warn_only(self):
        self.assertEqual(run(PORTRAIT * 3, "--max", "2").returncode, 1)
        warned = run(PORTRAIT * 30, "--warn-only")
        self.assertEqual(warned.returncode, 0)
        self.assertIn("REPEATS", warned.stdout)

    def test_quiet_prints_only_the_repeats(self):
        result = run(PORTRAIT * 11 + OTHER + NATIVE, "--quiet")
        self.assertIn("REPEATS", result.stdout)
        self.assertNotIn("NullReferenceException", result.stdout)
        self.assertNotIn("allowed ", result.stdout.split("\n", 1)[1])

    def test_a_missing_log_is_exit_2(self):
        result = subprocess.run([sys.executable, "-I", str(SCRIPT), "/nonexistent/player.log"], capture_output=True, text=True)
        self.assertEqual(result.returncode, 2)
        self.assertNotIn("Traceback", result.stderr)


if __name__ == "__main__":
    unittest.main()
