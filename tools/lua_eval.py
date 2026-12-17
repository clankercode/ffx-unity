#!/usr/bin/env python3 -I
# B530 lua-eval client (behind tools/lua.sh). See docs/dev-tools.md "Lua eval".
# Channel: <run>/lua-eval/req.json -> resp-<id>.json, atomic tmp+rename, mode 0600.
# Local files on x-boss (this machine), ssh files on x-left. No secrets/paths leave the run folder.
import json, os, shlex, signal, subprocess, sys, time, uuid

def root_of():
    return os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

ROOT = root_of()
SESSION_FILE = os.path.join(ROOT, ".scratch", "lua-eval", "client-session.json")

def err_obj(msg, tb=""):
    return {"ok": False, "error": msg, "traceback": tb or msg, "log": [], "frames": 0, "ms": 0}

def print_obj(o):
    print(json.dumps(o, separators=(",", ":"), ensure_ascii=False))
    return 0 if o.get("ok") else 1

def ssh(host, cmd, timeout=60):
    return subprocess.run(["ssh", "-o", "BatchMode=yes", host, cmd],
                          capture_output=True, text=True, timeout=timeout)

def remote_root(host, run_dir=None):
    # FFXU_XLEFT_DIR convention from tools/xleft.sh: $FFXU_XLEFT_DIR or /data/shared/ffxu-runs/<lane>
    base = os.environ.get("FFXU_XLEFT_DIR")
    if not base:
        base = "/data/shared/ffxu-runs/" + os.path.basename(ROOT)
    return base

class Channel:
    """File-pair transport. local=True: plain files under run_dir. Else ssh cat/write inside run folder."""
    def __init__(self, host, run_dir):
        self.host = host
        self.run = run_dir  # absolute path of the run's data folder (on host)
        self.local = (host == "x-boss" or host == os.uname().nodename)
        self.dir = os.path.join(run_dir, "lua-eval") if self.local else run_dir.rstrip("/") + "/lua-eval"

    def _q(self, p):
        return shlex.quote(p)

    def write_req(self, body):
        data = json.dumps(body, separators=(",", ":"), ensure_ascii=False)
        if self.local:
            os.makedirs(self.dir, exist_ok=True)
            tmp = os.path.join(self.dir, "req.json.tmp")
            with open(tmp, "w", encoding="utf-8") as f:
                f.write(data)
            os.chmod(tmp, 0o600)
            os.replace(tmp, os.path.join(self.dir, "req.json"))
        else:
            tmp = self.dir + "/req.json.tmp"
            ssh(self.host, "mkdir -p %s" % self._q(self.dir))
            p = subprocess.run(["ssh", "-o", "BatchMode=yes", self.host, "cat > " + self._q(tmp)],
                               input=data, capture_output=True, text=True, timeout=60)
            if p.returncode != 0:
                raise RuntimeError("ssh write failed: " + p.stderr.strip()[:300])
            ssh(self.host, "chmod 600 %s && mv %s %s" % (self._q(tmp), self._q(tmp), self._q(self.dir + "/req.json")))

    def read_resp(self, rid):
        name = "resp-%s.json" % rid
        if self.local:
            p = os.path.join(self.dir, name)
            if not os.path.exists(p):
                return None
            try:
                with open(p, encoding="utf-8") as f:
                    return f.read()
            except OSError:
                return None
        p = ssh(self.host, "cat %s 2>/dev/null" % self._q(self.dir + "/" + name), timeout=30)
        return p.stdout if p.returncode == 0 and p.stdout.strip() else None

    def ready(self):
        if self.local:
            return os.path.exists(os.path.join(self.dir, "ready.json"))
        r = ssh(self.host, "test -f %s" % self._q(self.dir + "/ready.json"), timeout=20)
        return r.returncode == 0

def save_session(d):
    os.makedirs(os.path.dirname(SESSION_FILE), exist_ok=True)
    with open(SESSION_FILE, "w", encoding="utf-8") as f:
        json.dump(d, f)
    os.chmod(SESSION_FILE, 0o600)

def load_session():
    if not os.path.exists(SESSION_FILE):
        return None
    try:
        with open(SESSION_FILE, encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        return None

def clear_session():
    try: os.unlink(SESSION_FILE)
    except OSError: pass

def xleft(*args, host=None, check=True):
    cmd = [os.path.join(ROOT, "tools", "xleft.sh")]
    if host: cmd += ["--host", host]
    cmd += list(args)
    env = dict(os.environ)
    env.setdefault("FFXU_XLEFT_DIR", "/data/shared/ffxu-runs/lua-eval")
    r = subprocess.run(cmd, capture_output=True, text=True, env=env)
    if check and r.returncode != 0:
        raise RuntimeError("xleft.sh %s failed (%d): %s%s" % (" ".join(args[:2]), r.returncode, r.stdout[-800:], r.stderr[-800:]))
    return r

def latest_stamp(host):
    out = os.path.join(ROOT, ".scratch", "xleft", "latest.stamp")
    if host == "x-boss" and os.path.exists(out):
        with open(out, encoding="utf-8") as f:
            return f.read().strip()
    base = os.environ.get("FFXU_XLEFT_DIR", "/data/shared/ffxu-runs/lua-eval")
    if host == "x-boss": return None
    r = ssh(host, "ls -1t %s/.scratch 2>/dev/null | head -1" % shlex.quote(base))
    return r.stdout.strip() or None

def run_dir_for(host, stamp):
    if stamp is None: return None
    base = os.environ.get("FFXU_XLEFT_DIR", "/data/shared/ffxu-runs/lua-eval")
    return base + "/.scratch/" + stamp + "/data"

def do_start(host, idle, devsave, extra_args, timeout_s=600):
    xleft("sync", host=host)
    # Background the xleft run; record its exact PID. xleft writes latest.stamp in its output dir.
    stamp_file = os.path.join(ROOT, ".scratch", "xleft", "latest.stamp")
    try: os.unlink(stamp_file)
    except OSError: pass
    args = []
    if devsave: args.append("--devsave=%d" % devsave)
    args += ["--lua-eval"]
    if idle and idle > 0: args.append("--lua-eval-idle=%d" % idle)
    args += list(extra_args)
    wall = max(900, (idle or 600) + 300)
    env = dict(os.environ); env.setdefault("FFXU_XLEFT_DIR", "/data/shared/ffxu-runs/lua-eval")
    logf = open(os.path.join(ROOT, ".scratch", "lua-eval", "player.log"), "ab")
    p = subprocess.Popen([os.path.join(ROOT, "tools", "xleft.sh"), "--host", host, "run", "--headless",
                          "--timeout", str(wall), "--"] + args,
                         stdout=logf, stderr=logf, env=env, start_new_session=True)
    # Wait for the stamp + ready.json (boot on a busy box can take minutes).
    deadline = time.time() + timeout_s
    stamp = None
    while time.time() < deadline:
        if os.path.exists(stamp_file):
            with open(stamp_file, encoding="utf-8") as f: stamp = f.read().strip()
            break
        if p.poll() is not None:
            raise RuntimeError("player launcher exited %s before a run folder appeared; see .scratch/lua-eval/player.log" % p.returncode)
        time.sleep(1)
    if not stamp: raise RuntimeError("no run stamp appeared for the player")
    rd = run_dir_for(host, stamp)
    ch = Channel(host, rd)
    while time.time() < deadline:
        if ch.ready(): break
        if p.poll() is not None:
            raise RuntimeError("player exited %s before ready.json; see .scratch/lua-eval/player.log" % p.returncode)
        time.sleep(1)
    else:
        raise RuntimeError("player not ready within %ds; see .scratch/lua-eval/player.log" % timeout_s)
    sess = {"host": host, "run_dir": rd, "stamp": stamp, "launcher_pid": p.pid, "idle": idle or 0}
    save_session(sess)
    return sess

def do_stop(sess):
    if not sess: return
    host = sess.get("host", "x-boss"); rd = sess.get("run_dir")
    pid = sess.get("launcher_pid")
    try:
        ch = Channel(host, rd)
        ch.write_req({"id": "quit-" + uuid.uuid4().hex[:8], "cmd": "quit", "code": "", "session": "", "budget": 0, "timeout": 0})
    except Exception:
        pass
    # Wait on the exact recorded PID (never a pattern).
    if pid:
        for _ in range(100):
            try: os.kill(pid, 0)
            except OSError: break
            time.sleep(0.2)
        else:
            try: os.kill(pid, signal.SIGTERM)
            except OSError: pass
            for _ in range(25):
                try: os.kill(pid, 0)
                except OSError: break
                time.sleep(0.2)
    clear_session()

def eval_once(host, run_dir, code, budget, timeout_ms, session):
    ch = Channel(host, run_dir)
    rid = uuid.uuid4().hex[:12]
    ch.write_req({"id": rid, "code": code, "session": session or "",
                  "budget": budget or 0, "timeout": timeout_ms or 0, "cmd": ""})
    deadline = time.time() + on_wait(timeout_ms)
    while time.time() < deadline:
        body = ch.read_resp(rid)
        if body:
            try: return json.loads(body)
            except Exception as e: return err_obj("bad reply JSON: %s" % e)
        time.sleep(0.05)
    return err_obj("timeout: no reply within %d ms" % deadline_ms(timeout_ms))

def on_wait(timeout_ms):
    return max(30.0, (timeout_ms or 10000) / 1000.0 + 20.0)

def deadline_ms(timeout_ms):
    return timeout_ms or 10000

def main(argv):
    host = "x-boss"; run_dir = None; budget = 0; timeout_ms = 0; session = ""
    idle = 600; devsave = 7; mode = "eval"; code = None; file = None; extra = []
    i = 0; positional = []
    while i < len(argv):
        a = argv[i]
        if a in ("start", "stop", "once") and not positional and code is None and file is None:
            mode = a; i += 1; continue
        if a == "--host": host = argv[i+1]; i += 2; continue
        if a == "--run": run_dir = argv[i+1]; i += 2; continue
        if a == "--budget": budget = int(argv[i+1]); i += 2; continue
        if a == "--timeout": timeout_ms = int(argv[i+1]); i += 2; continue
        if a == "--session": session = argv[i+1]; i += 2; continue
        if a == "--idle": idle = int(argv[i+1]); i += 2; continue
        if a == "--devsave": devsave = int(argv[i+1]); i += 2; continue
        if a == "-f": file = argv[i+1]; i += 2; continue
        if a == "--": extra = argv[i+1:]; break
        positional.append(a); i += 1
    if mode == "stop":
        do_stop(load_session())
        return print_obj({"ok": True, "value": "stopped", "log": [], "frames": 0, "ms": 0})
    if mode in ("start", "once"):
        try:
            sess = do_start(host, idle, devsave, extra)
        except Exception as e:
            return print_obj(err_obj(str(e)))
        if mode == "start":
            return print_obj({"ok": True, "value": {"host": sess["host"], "stamp": sess["stamp"]}, "log": [], "frames": 0, "ms": 0})
        host = sess["host"]; run_dir = sess["run_dir"]
    if file:
        with open(file, encoding="utf-8") as f: code = f.read()
    elif positional:
        code = positional[0]
    elif not sys.stdin.isatty():
        code = sys.stdin.read()
    if code is None or code == "":
        return print_obj(err_obj("no code: pass 'code', -f file, or stdin"))
    if not run_dir:
        sess = load_session()
        if sess and sess.get("run_dir"):
            run_dir = sess["run_dir"]; host = sess.get("host", host)
        else:
            return print_obj(err_obj("no session player: run `tools/lua.sh start` first, use --run DIR, or use `once`"))
    try:
        r = eval_once(host, run_dir, code, budget, timeout_ms, session)
    except Exception as e:
        r = err_obj(str(e))
    if mode == "once":
        do_stop(load_session())
    return print_obj(r)

if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
