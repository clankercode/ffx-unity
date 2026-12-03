#!/usr/bin/env python3
"""Make one fresh Steam-format save with the pinned headless core; never import saves."""
import os
from pathlib import Path
import re
import socket
import subprocess
import tempfile
import time


ROOT = Path(__file__).resolve().parents[1]


def make_save():
    game = os.environ.get("FFX_GAME_DIR")
    if not game:
        raise SystemExit("Set FFX_GAME_DIR to the Steam game folder.")
    scratch = ROOT / ".scratch"
    scratch.mkdir(exist_ok=True)
    documents = Path(tempfile.mkdtemp(prefix="c0-save-", dir=scratch))
    host = ROOT / ".build/cargo-target/release/ffx-rust"
    if not host.is_file():
        raise SystemExit("Build ffx-host first (see game/README.md).")
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        port = listener.getsockname()[1]
    env = dict(os.environ, FFX_NO_STEAM="1", FFX_HOST_PLATFORM="headless", FFX_HARNESS=str(port),
               FFX_HARNESS_SEED="23", FFX_HARNESS_FAST="1")
    args = ["timeout", "85", str(ROOT / "tools/capped.sh"), "nice", "-n", "10", str(host),
            "--game-dir", str(Path(game).resolve()), "--documents", str(documents),
            "--sym", str(ROOT / "upstream/ffx-rust/symbols/ffx.sym"), "--gfx-null", "--skip-opening", "--budget", "75"]
    with (documents / "run.log").open("w") as log, subprocess.Popen(
            args, cwd=documents, env=env, stdout=log, stderr=subprocess.STDOUT) as core:
        deadline = time.monotonic() + 25
        while time.monotonic() < deadline and core.poll() is None:
            try:
                conn = socket.create_connection(("127.0.0.1", port), timeout=0.4)
                break
            except OSError:
                time.sleep(0.15)
        else:
            raise RuntimeError(f"No harness connection; see {documents / 'run.log'}")
        with conn, conn.makefile("rwb") as channel:
            conn.settimeout(30)

            def send(command):
                channel.write((command + "\n").encode())
                channel.flush()
                return channel.readline().decode().strip()

            try:
                while time.monotonic() < deadline and core.poll() is None:
                    status = re.search(r"presents (\d+)", send("stats"))
                    if status and int(status[1]) > 0:
                        break
                    time.sleep(0.15)
                else:
                    raise RuntimeError("The core did not present a frame")
                # Load built-in developer save 7, not a player's save. Invoke the core's
                # MenuSave_PackSave and SaveDataManager_debugSave_Internal (pinned symbols).
                for command in ("wait 1000", "devsave 7 lockstep", "wait 100",
                                "call 0x008b3e60 0x01597f70 0x0112ca90 1",
                                "call 0x006f0510 0x6900 0x01597f70"):
                    reply = send(command)
                    if not reply.startswith("ok"):
                        raise RuntimeError(f"{command}: {reply}")
            finally:
                send("quit")
    saves = list(documents.rglob("ffx_000"))
    if len(saves) != 1 or saves[0].stat().st_size != 0x6900:
        raise RuntimeError(f"Expected one PC autosave; see {documents / 'run.log'}")
    return saves[0]


if __name__ == "__main__":
    print(make_save())
