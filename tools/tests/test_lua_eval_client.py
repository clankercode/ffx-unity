"""The lua-eval client's file channel and session handling: no player, no ssh
(the remote script runs under the local sh instead)."""
import importlib.util
import json
import os
from pathlib import Path
import shlex
import signal
import stat
import subprocess
from tempfile import TemporaryDirectory
import threading
import time
import unittest

spec = importlib.util.spec_from_file_location("lua_eval", Path(__file__).parents[1] / "lua_eval.py")
client = importlib.util.module_from_spec(spec)
spec.loader.exec_module(client)


def proc_state(pid):
    with open("/proc/%d/stat" % pid, encoding="utf-8", errors="replace") as f:
        return f.read().rpartition(")")[2].split()[0]


class ClientCase(unittest.TestCase):
    def setUp(self):
        self._tmp = TemporaryDirectory(prefix="lua-eval-client-test.")
        base = Path(self._tmp.name)
        self.run = base / "run" / "data"
        self.run.mkdir(parents=True)
        self.procs = []
        self.names = ("SESSION_FILE", "_launcher", "UNTAKEN_WAIT_S", "QUIT_WAIT_S", "LAUNCHER_WAIT_S", "testbox")
        self._saved = {name: getattr(client, name, None) for name in self.names}
        self._saved["subprocess.run"] = subprocess.run
        client.SESSION_FILE = str(base / "client-session.json")
        client._launcher = None
        client.UNTAKEN_WAIT_S = 0.3  # the waits in seconds: short here, long against a real player
        client.QUIT_WAIT_S = 0.3
        client.LAUNCHER_WAIT_S = 1.0

    def tearDown(self):
        for p in self.procs:
            try:
                os.killpg(p.pid, signal.SIGKILL)
            except OSError:
                pass
            p.wait()
        for name in self.names:
            setattr(client, name, self._saved[name])
        subprocess.run = self._saved["subprocess.run"]
        self._tmp.cleanup()

    def channel(self, host="local-box"):
        return client.Channel(host, str(self.run))

    def file(self, name):
        return self.run / "lua-eval" / name

    def plant(self, name, text='{"id":"old"}'):
        self.file(name).parent.mkdir(parents=True, exist_ok=True)
        self.file(name).write_text(text, encoding="utf-8")

    def launcher(self, *args):
        p = subprocess.Popen(list(args), start_new_session=True,
                             stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        self.procs.append(p)
        return p

    def ssh_is_local_sh(self):
        """ssh HOST 'sh -c SCRIPT' runs under the local sh: the remote script is what is tested."""
        def run(argv, **kw):
            if argv[:4] == ["ssh", "-o", "BatchMode=yes", "test-box"]:
                words = shlex.split(argv[4])  # what the remote login shell parses
                self.assertEqual(words[:2], ["sh", "-c"], argv[4])
                self.assertEqual(len(words), 3, argv[4])
                return self._saved["subprocess.run"](["sh", "-c", words[2]], **kw)
            return self._saved["subprocess.run"](argv, **kw)
        subprocess.run = run


class RequestFileTests(ClientCase):
    def test_a_request_is_a_new_file_0600_whole_with_no_temporary_left(self):
        body = {"id": "abc", "code": "return 'x y'", "session": "", "budget": 0, "timeout": 0}
        self.channel().write_req(body)
        got = json.loads(self.file("req.json").read_text(encoding="utf-8"))
        self.assertEqual(got, body)
        self.assertEqual(stat.S_IMODE(self.file("req.json").stat().st_mode), 0o600)
        self.assertFalse(os.path.lexists(self.file("req.json.tmp")))

    def test_an_eval_never_overwrites_a_request_the_player_has_not_taken(self):
        self.plant("req.json")
        with self.assertRaisesRegex(RuntimeError, "has not taken the previous request"):
            self.channel().write_req({"id": "new"})
        self.assertEqual(self.file("req.json").read_text(encoding="utf-8"), '{"id":"old"}')
        self.assertFalse(os.path.lexists(self.file("req.json.tmp")), "nothing was written")

    def test_an_untaken_request_is_waited_for_and_then_the_write_goes_through(self):
        self.plant("req.json")

        def take():
            time.sleep(0.2)
            os.unlink(self.file("req.json"))
        threading.Thread(target=take).start()
        started = time.time()
        self.channel().write_req({"id": "new"}, wait=5)
        self.assertLess(time.time() - started, 3)
        self.assertEqual(json.loads(self.file("req.json").read_text(encoding="utf-8")), {"id": "new"})

    def test_the_quit_request_replaces_an_untaken_request(self):
        self.plant("req.json")
        self.channel().write_req({"id": "quit", "cmd": "quit"}, replace_untaken=True)
        self.assertEqual(json.loads(self.file("req.json").read_text(encoding="utf-8"))["cmd"], "quit")

    def test_a_planted_link_under_the_temporary_name_goes_and_is_never_written_through(self):
        self.plant("req.json.tmp")
        victim = Path(self._tmp.name) / "victim"
        victim.write_text("keep", encoding="utf-8")
        os.unlink(self.file("req.json.tmp"))
        os.symlink(victim, self.file("req.json.tmp"))
        self.channel().write_req({"id": "abc"})
        self.assertEqual(victim.read_text(encoding="utf-8"), "keep")
        self.assertEqual(json.loads(self.file("req.json").read_text(encoding="utf-8")), {"id": "abc"})

    def test_a_planted_link_at_the_requests_name_is_replaced_never_followed(self):
        victim = Path(self._tmp.name) / "victim"
        victim.write_text("keep", encoding="utf-8")
        self.file("req.json").parent.mkdir(parents=True, exist_ok=True)
        os.symlink(victim, self.file("req.json"))
        self.channel().write_req({"id": "abc"}, replace_untaken=True)
        self.assertEqual(victim.read_text(encoding="utf-8"), "keep")
        self.assertFalse(os.path.islink(self.file("req.json")))
        self.assertEqual(json.loads(self.file("req.json").read_text(encoding="utf-8")), {"id": "abc"})

    def test_the_reply_is_taken_once(self):
        self.plant("resp-abc123.json", '{"ok":true}')
        channel = self.channel()
        self.assertEqual(channel.read_resp("abc123"), '{"ok":true}')
        self.assertIsNone(channel.read_resp("abc123"))
        self.assertFalse(os.path.lexists(self.file("resp-abc123.json")))

    def test_a_channel_folder_the_client_makes_is_this_users_alone(self):
        self.assertFalse(os.path.lexists(self.run / "lua-eval"))
        self.channel().write_req({"id": "abc"})
        self.assertEqual(stat.S_IMODE((self.run / "lua-eval").stat().st_mode), 0o700, "0700 like the player makes it")

    def test_an_eval_over_an_untaken_request_is_refused_and_fails_at_once(self):
        self.plant("req.json")
        started = time.time()
        with self.assertRaisesRegex(RuntimeError, "has not taken the previous request"):
            client.eval_once("local-box", str(self.run), "return 1", 0, 0, "")
        self.assertLess(time.time() - started, 5)
        self.assertEqual(self.file("req.json").read_text(encoding="utf-8"), '{"id":"old"}')


class RemoteScriptTests(ClientCase):
    """test-box: the same rules through the script ssh runs (here under the local sh)."""

    def setUp(self):
        super().setUp()
        self.ssh_is_local_sh()
        client.UNTAKEN_WAIT_S = 1

    def test_a_request_is_a_new_file_0600_whole(self):
        self.channel("test-box").write_req({"id": "abc", "code": "return 'x y'"})
        self.assertEqual(json.loads(self.file("req.json").read_text(encoding="utf-8"))["id"], "abc")
        self.assertEqual(stat.S_IMODE(self.file("req.json").stat().st_mode), 0o600)
        self.assertFalse(os.path.lexists(self.file("req.json.tmp")))

    def test_an_eval_never_overwrites_a_request_the_player_has_not_taken(self):
        self.plant("req.json")
        with self.assertRaisesRegex(RuntimeError, "has not taken the previous request"):
            self.channel("test-box").write_req({"id": "new"})
        self.assertEqual(self.file("req.json").read_text(encoding="utf-8"), '{"id":"old"}')

    def test_the_quit_request_replaces_an_untaken_request(self):
        self.plant("req.json")
        self.channel("test-box").write_req({"id": "quit", "cmd": "quit"}, replace_untaken=True)
        self.assertEqual(json.loads(self.file("req.json").read_text(encoding="utf-8"))["cmd"], "quit")

    def test_a_planted_link_under_the_temporary_name_is_never_written_through(self):
        victim = Path(self._tmp.name) / "victim"
        victim.write_text("keep", encoding="utf-8")
        self.plant("req.json.tmp")
        os.unlink(self.file("req.json.tmp"))
        os.symlink(victim, self.file("req.json.tmp"))
        self.channel("test-box").write_req({"id": "abc"})
        self.assertEqual(victim.read_text(encoding="utf-8"), "keep")
        self.assertEqual(json.loads(self.file("req.json").read_text(encoding="utf-8")), {"id": "abc"})

    def test_a_planted_link_at_the_requests_name_is_replaced_never_followed(self):
        victim = Path(self._tmp.name) / "victim"
        victim.write_text("keep", encoding="utf-8")
        self.file("req.json").parent.mkdir(parents=True, exist_ok=True)
        os.symlink(victim, self.file("req.json"))
        self.channel("test-box").write_req({"id": "abc"}, replace_untaken=True)
        self.assertEqual(victim.read_text(encoding="utf-8"), "keep")
        self.assertFalse(os.path.islink(self.file("req.json")))
        self.assertEqual(json.loads(self.file("req.json").read_text(encoding="utf-8")), {"id": "abc"})

    def test_the_reply_is_taken_once_and_nothing_is_left_behind(self):
        self.plant("resp-abc123.json", '{"ok":true}')
        channel = self.channel("test-box")
        self.assertEqual(channel.read_resp("abc123"), '{"ok":true}')
        self.assertIsNone(channel.read_resp("abc123"), "taken: it cannot be read a second time")
        self.assertFalse(os.path.lexists(self.file("resp-abc123.json")))

    def test_no_reply_yet_is_no_answer_and_no_error(self):
        self.file("resp-abc123.json").parent.mkdir(parents=True, exist_ok=True)
        self.assertIsNone(self.channel("test-box").read_resp("abc123"))
        self.file("resp-abc123.json").write_text("", encoding="utf-8")
        self.assertIsNone(self.channel("test-box").read_resp("abc123"))
        self.assertTrue(os.path.lexists(self.file("resp-abc123.json")), "an empty file is not taken for a reply")


class SessionTests(ClientCase):
    def session(self, pid):
        return {"host": "local-box", "run_dir": str(self.run), "stamp": "test", "launcher_pid": pid, "idle": 0}

    def test_start_is_refused_without_a_developer_save(self):
        client.testbox = lambda *args, **kw: self.fail("no player is launched")
        with self.assertRaisesRegex(RuntimeError, "developer save"):
            client.do_start("local-box", 600, 0, [])

    def test_a_launcher_that_exited_and_waits_to_be_reaped_counts_as_gone(self):
        p = subprocess.Popen(["true"])
        self.procs.append(p)
        deadline = time.time() + 5
        while proc_state(p.pid) != "Z" and time.time() < deadline:
            time.sleep(0.02)
        self.assertEqual(proc_state(p.pid), "Z", "exited, not yet reaped")
        self.assertFalse(client.pid_alive(p.pid))

    def test_a_live_launcher_counts_as_alive(self):
        p = self.launcher("sleep", "30")
        self.assertTrue(client.pid_alive(p.pid))

    def test_start_is_refused_while_the_sessions_launcher_is_live(self):
        p = self.launcher("sleep", "30")
        client.save_session(self.session(p.pid))
        with self.assertRaisesRegex(RuntimeError, "already running"):
            client.do_start("local-box", 600, 7, [])

    def test_a_dead_launchers_session_does_not_block_a_start(self):
        p = self.launcher("sleep", "30")
        client.save_session(self.session(p.pid))
        os.killpg(p.pid, signal.SIGTERM)
        p.wait()
        self.assertFalse(client.pid_alive(p.pid))
        self.assertIsNotNone(client.load_session(), "the stale session file is only replaced by the next start")

    def test_stop_ends_a_launcher_that_ignores_the_quit_request(self):
        p = self.launcher("sleep", "30")
        client.save_session(self.session(p.pid))
        started = time.time()
        client.do_stop(client.load_session())
        self.assertEqual(p.wait(timeout=5), -signal.SIGTERM)
        self.assertLess(time.time() - started, 8, "the quit wait, the launcher wait, then TERM: no fixed 20 s")
        self.assertIsNone(client.load_session())
        self.assertEqual(json.loads(self.file("req.json").read_text(encoding="utf-8"))["cmd"], "quit")

    def test_stop_waits_for_a_launcher_that_exits_on_the_quit_request_and_no_longer(self):
        p = self.launcher("sh", "-c", "sleep 0.6")
        sess = self.session(p.pid)
        started = time.time()
        client.do_stop(sess)
        took = time.time() - started
        p.wait(timeout=5)
        self.assertGreaterEqual(took, 0.5)
        self.assertLess(took, 3, "it returns when the recorded launcher is gone")

    def test_once_mode_reaps_this_processs_launcher_and_does_not_wait_the_window_out(self):
        p = self.launcher("sh", "-c", "sleep 0.6")
        client._launcher = p
        started = time.time()
        client.do_stop(self.session(p.pid))
        took = time.time() - started
        self.assertLess(took, 3, "a launcher that exited is reaped, not polled as if it were alive")
        self.assertIsNotNone(p.returncode)
        self.assertFalse(client.pid_alive(p.pid))

    def test_an_eval_against_a_dead_launcher_fails_at_once(self):
        p = subprocess.Popen(["true"])
        p.wait()
        started = time.time()
        r = client.eval_once("local-box", str(self.run), "return 1", 0, 0, "", launcher_pid=p.pid)
        self.assertFalse(r["ok"])
        self.assertIn("the session player is gone", r["error"])
        self.assertLess(time.time() - started, 2)

    def test_the_answer_line_is_json_and_the_exit_code_follows_ok(self):
        import contextlib
        import io
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            code = client.print_obj({"ok": True, "value": 1, "log": [], "frames": 1, "ms": 0.5})
            client.print_obj(client.err_obj("no"))
        lines = out.getvalue().splitlines()
        self.assertEqual(code, 0)
        self.assertEqual(json.loads(lines[0])["value"], 1)
        self.assertEqual(json.loads(lines[1])["ok"], False)


if __name__ == "__main__":
    unittest.main()
