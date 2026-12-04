"""Run the Unity save checks serially and compare their map-only pictures."""
import argparse
import json
import os
from pathlib import Path
import re
import statistics
import subprocess
import time


TOLERANCE = 12
CLASSIC_CHECKPOINT = "ffxu classic checkpoint: look=classic effects=classic"
# Repeated exact-update launches still disagree on the effect payload. Report
# these scores for context; use same-session frozen A/B to judge changes.
# 22: its held update falls during a full-screen movie and the scene after it, whose timing moves with the game's speed
# and the movie's decode; identical code scored 10 to 98 there (the lead's timing runs, 2026-12-04).
NOISY_SAVES = frozenset({22, 51, 53, 67, 96})


def checkpoint(log, exit_code, picture, expected_level, expected_update):
    held = re.findall(r"ffx selftest: hold: held at update (\d+)", log)
    level = re.findall(r"ffx selftest: PASS \((/\S+) shown,", log)
    modes = [line for line in log.splitlines() if line.startswith("ffxu classic checkpoint:")]
    classic = modes == [CLASSIC_CHECKPOINT]
    passed = exit_code == 0 and picture and bool(level) and classic
    actual_update = int(held[-1]) if held else None
    actual_level = level[-1] if level else None
    return dict(self_check="PASS" if passed else "FAIL", classic_verified=classic, held_update=actual_update,
                actual_level=actual_level, checkpoint_matched=passed and actual_level == expected_level
                and actual_update == expected_update)


def summary(rows):
    means = [r["mean_difference"] for r in rows if r["mean_difference"] is not None]
    within = sum(r["self_check"] == "PASS" and r["mean_difference"] is not None
                 and r["mean_difference"] <= TOLERANCE for r in rows)
    return dict(total=len(rows), passed=sum(r["self_check"] == "PASS" for r in rows), compared=len(means),
                within_tolerance=within, tolerance=TOLERANCE,
                median_mean_difference=statistics.median(means) if means else None,
                worst_mean_difference=max(means) if means else None,
                seconds=round(sum(r.get("seconds") or 0 for r in rows), 1))


def report(output, rows):
    stats = summary(rows)
    median, worst = stats["median_mean_difference"], stats["worst_mean_difference"]
    comparable = f"{median:.3f} / {worst:.3f}" if median is not None else "n/a"
    headline = (f'{stats["passed"]}/{stats["total"]} self-checks PASS; {stats["compared"]} compared; '
                f'{sum(r["checkpoint_matched"] for r in rows)} exact map/update matches; '
                f'{stats["within_tolerance"]}/{stats["total"]} within {TOLERANCE}/255; '
                f'median / worst mean RGB difference: {comparable} (0–255).')
    lines = ["# Unity developer-save sweep (Classic look and effects required)", "", headline, "",
             "Noisy saves are reported for context; use a frozen same-session comparison to gate them.", "",
             "| Save | Oracle map | Self-check | Classic verified | Exact checkpoint | Noisy | Mean RGB | Diff |",
             "|---:|---|:---:|:---:|:---:|:---:|---:|---|"]
    for r in rows:
        value = r["mean_difference"]
        diff = f'[{r["diff"]}]({r["diff"]})' if r["diff"] else "—"
        lines.append(f'| {r["save"]} | {r["map"]} | {r["self_check"]} | '
                     f'{"yes" if r["classic_verified"] else "no"} | '
                     f'{"yes" if r["checkpoint_matched"] else "no"} | '
                     f'{"yes" if r["noisy"] else "—"} | '
                     f'{format(value, ".3f") if value is not None else "—"} | {diff} |')
    for name, text in [("report.md", "\n".join(lines) + "\n"),
                       ("report.json", json.dumps(dict(summary=stats, saves=rows), indent=2) + "\n")]:
        temp = output / (name + ".tmp")
        temp.write_text(text, encoding="utf-8")
        temp.replace(output / name)
    return headline


def wait_for_memory():
    # Leave at least 8 GiB available before starting a player on the shared host.
    while True:
        available = re.search(r"^MemAvailable:\s+(\d+) kB$", Path("/proc/meminfo").read_text(), re.M)
        if not available or int(available[1]) >= 8 * 1024 * 1024:
            return
        print("Waiting for at least 8 GiB of available memory", flush=True)
        time.sleep(15)


def player_command(player, args, deadline, width, height):
    # Run timeout on the player itself, not xvfb-run (which needs to reap Xvfb).
    # The scope deadline also catches processes that escape the command's group.
    # On the test box (tools/test-box.sh (not published) sweep sets FFXU_SWEEP_REMOTE=1) each player gets its own scope with a memory and
    # CPU limit; players never run on the agents' machine (tools/capped.sh refuses them).
    if os.environ.get("FFXU_SWEEP_REMOTE") == "1":
        return ["systemd-run", "--user", "--scope", "-q", "-p", "MemoryMax=6G", "-p", "MemorySwapMax=0",
                "-p", "CPUQuota=400%", "-p", f"RuntimeMaxSec={deadline + 15}s", "nice", "-n", "15",
                "env", "-u", "FFX_NO_VFX", "-u", "FFX_NO_CLOTH", "-u", "DISPLAY", "-u", "WAYLAND_DISPLAY",
                "FFX_NO_STEAM=1", "LIBGL_ALWAYS_SOFTWARE=1", "LP_NUM_THREADS=2", "SDL_AUDIODRIVER=dummy",
                "xvfb-run", "-a", "-s", f"-screen 0 {width}x{height}x24", "timeout", "--foreground", "-k", "10",
                str(deadline), str(player), *args]
    return ["tools/capped.sh", f"--runtime-max={deadline + 15}", "nice", "-n", "10",
            "tools/headless-env.sh", "env", "-u", "FFX_NO_VFX", "-u", "FFX_NO_CLOTH",
            "FFX_NO_STEAM=1", "LIBGL_ALWAYS_SOFTWARE=1", "xvfb-run", "-a", "-s",
            f"-screen 0 {width}x{height}x24", "timeout", "--foreground", "-k", "10",
            str(deadline), str(player), *args]


def run_save(save, ref, entry, player, output, deadline, extra=()):
    name = f"devsave-{save}"
    shot, diff, log = [output / (name + suffix) for suffix in (".png", ".diff.png", ".log")]
    for stale in (shot, diff, log):
        stale.unlink(missing_ok=True)
    row = dict(save=save, noisy=save in NOISY_SAVES, map=entry.get("level"), map_number=entry.get("map_number"),
               expected_update=entry.get("held_update"), held_update=None, actual_level=None,
               self_check="FAIL", classic_verified=False, checkpoint_matched=False, mean_difference=None, diff=None,
               exit_code=None, log=None)
    if not ref.is_file() or not isinstance(row["expected_update"], int):
        return dict(row, error="missing reference picture or held update")
    width, height = entry["width"], entry["height"]
    data = Path(".scratch/b5/sweep-data").resolve()
    data.mkdir(parents=True, exist_ok=True)
    cmd = player_command(player, [
        "-force-glcore", "-screen-fullscreen", "0",
        "-screen-width", str(width), "-screen-height", str(height), "--mute", "--look=classic", f"--devsave={save}",
        f"--shot={shot}", "--hold-shot", f'--hold-update={row["expected_update"]}', "--hide-actors",
        f"--data-dir={data}", f"--documents={data / 'documents'}", f"--selftest-timeout={deadline - 5}",
        "-logFile", str(log), *extra], deadline, width, height)
    wait_for_memory()
    started = time.monotonic()
    with (output / (name + ".run.log")).open("w") as stream:
        row["exit_code"] = subprocess.run(cmd, stdout=stream, stderr=subprocess.STDOUT).returncode
    row["seconds"] = round(time.monotonic() - started, 1)
    if log.is_file():
        row["log"] = log.name
        row.update(checkpoint(log.read_text(errors="replace"), row["exit_code"], shot.is_file(),
                              row["map"], row["expected_update"]))
    if shot.is_file() and row["classic_verified"]:
        compare = subprocess.run(["python3", "-I", "tools/compare-refs.py", str(shot), str(ref), "--diff", str(diff)],
                                 text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        (output / (name + ".compare.log")).write_text(compare.stdout, encoding="utf-8")
        if metric := re.search(r"mean RGB: (\d+(?:\.\d+)?)/255", compare.stdout):
            row["mean_difference"] = float(metric[1])
            row["diff"] = diff.name
    return row


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("saves", nargs="+", metavar="all|N")
    parser.add_argument("--timeout", type=int, default=90, help="per-player timeout in seconds")
    # The game runs to each save's held update and stops there exactly (BesaidTest parks and steps), so a faster game
    # and fewer drawn frames shorten a run without moving the picture's update.
    parser.add_argument("--speed", type=float, help="game speed for every player (--speed=N), e.g. 4")
    parser.add_argument("--frame-limit", type=int, help="frame limit for every player (--frame-limit=N), e.g. 30")
    args = parser.parse_args()
    if args.timeout < 10:
        parser.error("--timeout must be at least 10 seconds")
    if args.saves == ["all"]:
        saves = range(1, 111)
    elif all(re.fullmatch(r"[0-9]{1,3}", n) and 1 <= int(n) <= 110 for n in args.saves):
        saves = dict.fromkeys(map(int, args.saves))
    else:
        parser.error("choose all, or one or more save numbers from 1 to 110")
    player = (Path(os.environ.get("FFXU_PLAYER_DIR", ".build/player")) / "linux64/FFXUnity.x86_64").resolve()
    if not os.access(player, os.X_OK):
        parser.error("build the Linux player with tools/unity.sh build linux64 first")
    # the reference pictures live in the main tree, shared by every worktree (tools/wt.sh)
    common = subprocess.run(["git", "rev-parse", "--path-format=absolute", "--git-common-dir"],
                            capture_output=True, text=True, check=False).stdout.strip()
    shared = Path(common).parent if common else Path(".")
    refs = Path(os.environ.get("FFXU_REFS", shared / ".scratch/refs/gd-ffx")).resolve()
    if not (refs / "manifest.json").is_file():
        parser.error("missing reference manifest; see docs/reference-oracle.md")
    manifest = json.loads((refs / "manifest.json").read_text())["images"]
    output = Path(".scratch/sweep").resolve()
    output.mkdir(parents=True, exist_ok=True)
    extra = []
    if args.speed is not None:
        extra.append(f"--speed={args.speed:g}")
    if args.frame_limit is not None:
        extra.append(f"--frame-limit={args.frame_limit}")
    rows = []
    for save in saves:
        ref = f"classic/devsave-{save}-map.png"
        row = run_save(save, refs / ref, manifest.get(ref, {}), player, output, args.timeout, extra)
        rows.append(row)
        print(f'{save}: {row["self_check"]}, checkpoint matched={row["checkpoint_matched"]}, '
              f'mean={row["mean_difference"]}, {row.get("seconds")} s', flush=True)
        headline = report(output, rows)
    print(headline)
    return int(any(row["self_check"] != "PASS" or row["mean_difference"] is None for row in rows))


if __name__ == "__main__":
    raise SystemExit(main())
