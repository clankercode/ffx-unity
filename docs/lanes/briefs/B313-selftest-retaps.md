# B313 selftest-retaps: no timed re-tap that can double a press on a slow box

## Why

The B310 review (battle-win-gate, landed 3e3e3012e; BACKLOG B310 note, follow-up (a)) found that
`StatusPageSelfTest` re-tapped Triangle and Confirm on a timer. On a slow box the first tap was still queued, so the
second one shut the menu the first had opened, and the test failed for no real reason. The fix (e59dadfe3) re-taps
only when `host.IsScanTapBusy(scan)` is false. Other self-tests in `Runtime/SelfTests/` may have copied the same
timed re-tap pattern without that check. Fix the class, not the instance.

## Do

1. **Census.** List every self-test that taps a key again on a timer or in a loop (`host.Tap`, `host.TapUpdates`,
   `TapUntil` and similar helpers, under `Runtime/SelfTests/` and any shared self-test helper). For each, write down
   file:line, the key, the timer, and whether it already checks `IsScanTapBusy` (or an equal guard). Put the table in
   the report.
2. **One shared guard.** Where a re-tap can land while the last tap of that key is still queued, guard it the same
   way as e59dadfe3. If there are many, add one helper (e.g. `TapIfIdle(host, scan)` or a guard inside the shared
   re-tap helper) and use it, instead of repeating the condition. Don't change what any test proves.
3. **Pin it.** An EditMode test for the helper: a busy scan is not re-tapped, an idle one is. If the helpers can be
   reached from EditMode, add a reflection or source check that fails when a self-test calls a raw timed re-tap that
   skips the guard (the B306 page test is an example of such a check).

## Tests

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SelfTest|StatusPage|PauseFocus|CutsceneSkip"` plus any
  test file you add.
- Live on x-left from your own build (`tools/unity.sh build`, then `tools/xleft.sh sync`): each self-test you changed
  PASS once (flags from its source or `docs/dev-tools.md`). Run the three most-used ones (status page, cloister,
  msg-skip) twice. A busy-box run if `xleft.sh` can pin a CPU load; if not, say so.

## Report

Write `.scratch/selftest-retaps/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then the census table, each change, the guard test and its mutation (remove the guard once, note which test fails),
  and the live runs.

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first.
- Work only in `/data/projects/ffx-unity-wt/selftest-retaps`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/selftest-retaps`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
  - Long jobs run in the background; wait on their exact PID in the foreground (`tail --pid=PID -f /dev/null`).
    Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it, never break it.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
