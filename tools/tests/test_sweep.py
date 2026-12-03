"""Report parsing without game data or a graphics server."""
import importlib.util
import json
from pathlib import Path
from tempfile import TemporaryDirectory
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

    def test_player_deadline_runs_inside_xvfb_and_scope_has_its_own_deadline(self):
        cmd = sweep.player_command(Path('/player'), [], 90, 1280, 720)
        self.assertEqual(cmd[:4], ['tools/capped.sh', '--runtime-max=105', 'nice', '-n'])
        self.assertEqual(cmd[cmd.index('xvfb-run') + 4:],
                         ['timeout', '--foreground', '-k', '10', '90', '/player'])

    def test_report_marks_measured_launch_variance(self):
        # Missing inputs avoid a player launch but still produce real rows.
        with TemporaryDirectory() as temp:
            out = Path(temp)
            rows = [sweep.run_save(n, out / 'missing.png', {}, Path('/player'), out, 90)
                    for n in (7, 51, 53, 67, 96)]
            sweep.report(out, rows)
            exported = json.loads((out / 'report.json').read_text())['saves']
            self.assertEqual([r['save'] for r in exported if r['noisy']], [51, 53, 67, 96])
            self.assertIn('| Noisy |', (out / 'report.md').read_text())

    def test_summary_excludes_missing_differences(self):
        self.assertEqual(sweep.summary([
            {"self_check": "PASS", "mean_difference": 8},
            {"self_check": "FAIL", "mean_difference": None},
            {"self_check": "PASS", "mean_difference": 12},
        ]), {"total": 3, "passed": 2, "compared": 2, "within_tolerance": 2, "tolerance": 12,
             "median_mean_difference": 10, "worst_mean_difference": 12})
