"""Report parsing without game data or a graphics server."""
import importlib.util
from pathlib import Path
import unittest

spec = importlib.util.spec_from_file_location("sweep", Path(__file__).parents[1] / "sweep.py")
sweep = importlib.util.module_from_spec(spec)
spec.loader.exec_module(sweep)


class SweepTests(unittest.TestCase):
    classic = "ffxu classic checkpoint: look=classic effects=classic\n"
    pass_log = "ffx selftest: PASS (/map/test/ shown, 0 character model(s))"

    def test_successful_shot_at_wrong_update_is_not_a_matched_checkpoint(self):
        log = self.classic + "ffx selftest: hold: held at update 282\n" + self.pass_log
        result = sweep.checkpoint(log, 0, True, "/map/test/", 281)
        self.assertEqual(result["self_check"], "PASS")
        self.assertFalse(result["checkpoint_matched"])
        self.assertEqual(result["held_update"], 282)

    def test_timeout_is_not_a_pass_even_when_log_contains_pass(self):
        result = sweep.checkpoint(self.classic + self.pass_log, 124, True, "/map/test/", 281)
        self.assertEqual(result["self_check"], "FAIL")

    def test_capture_without_classic_attestation_fails(self):
        result = sweep.checkpoint(self.pass_log, 0, True, "/map/test/", 281)
        self.assertEqual(result["self_check"], "FAIL")

    def test_remastered_effects_fail_even_with_classic_look(self):
        log = "ffxu classic checkpoint: look=classic effects=remastered\n" + self.pass_log
        self.assertEqual(sweep.checkpoint(log, 0, True, "/map/test/", 281)["self_check"], "FAIL")

    def test_conflicting_render_attestations_fail(self):
        log = self.classic + "ffxu classic checkpoint: look=remastered effects=classic\n" + self.pass_log
        self.assertEqual(sweep.checkpoint(log, 0, True, "/map/test/", 281)["self_check"], "FAIL")

    def test_summary_excludes_missing_differences(self):
        self.assertEqual(sweep.summary([
            {"self_check": "PASS", "mean_difference": 8},
            {"self_check": "FAIL", "mean_difference": None},
            {"self_check": "PASS", "mean_difference": 12},
        ]), {"total": 3, "passed": 2, "compared": 2, "within_tolerance": 2, "tolerance": 12,
             "median_mean_difference": 10, "worst_mean_difference": 12})
