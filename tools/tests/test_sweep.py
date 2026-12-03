"""Report parsing without game data or a graphics server."""
import importlib.util
from pathlib import Path
import unittest

spec = importlib.util.spec_from_file_location("sweep", Path(__file__).parents[1] / "sweep.py")
sweep = importlib.util.module_from_spec(spec)
spec.loader.exec_module(sweep)


class SweepTests(unittest.TestCase):
    def test_successful_shot_at_wrong_update_is_not_a_matched_checkpoint(self):
        log = "ffx selftest: hold: held at update 282\nffx selftest: PASS (/map/test/ shown, 0 character model(s))"
        result = sweep.checkpoint(log, 0, True, "/map/test/", 281)
        self.assertEqual(result["self_check"], "PASS")
        self.assertFalse(result["checkpoint_matched"])
        self.assertEqual(result["held_update"], 282)

    def test_timeout_is_not_a_pass_even_when_log_contains_pass(self):
        result = sweep.checkpoint("ffx selftest: PASS (/map/test/ shown, ok)", 124, True, "/map/test/", 281)
        self.assertEqual(result["self_check"], "FAIL")

    def test_summary_excludes_missing_differences(self):
        self.assertEqual(sweep.summary([
            {"self_check": "PASS", "mean_difference": 8},
            {"self_check": "FAIL", "mean_difference": None},
            {"self_check": "PASS", "mean_difference": 12},
        ]), {"total": 3, "passed": 2, "compared": 2, "median_mean_difference": 10, "worst_mean_difference": 12})
