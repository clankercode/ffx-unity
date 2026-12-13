# Review and fix B309 warp-settle (medium effort)

You own the independent review of lane B309 `warp-settle`: the worktree `/data/projects/ffx-unity-wt/warp-settle`
(branch `lane/warp-settle`). The implementer (agy, Gemini 4 Neon) reported `ready 7fd4aca98`; its report is
`.scratch/warp-settle/REPORT.md`; the brief is `docs/lanes/briefs/B309-warp-settle.md`. The diff,
`git diff ffxu-dev...7fd4aca98` (C# only, 35 files, +374/-85):
- `SelfTests/WarpWait.cs`: one shared "warped room is shown" check, with an optional control mode;
- 29 self-tests moved onto it (18 room-shown, 10 control mode, BenchTest by scene); 4 left alone (see the report);
- `Tests/EditMode/WarpWaitTests.cs`: 9 tests.

## Do

1. **The rule.** Read `WarpWait.IsReady` and `CoverUp` against what each test needs. "Room shown" must mean the
   target room's view is really loaded and on screen: map, no map change or load, `StateView3D` level equal to the
   world level, no loading cover, no load hold. Check that it can't pass on the old room's view, mid-fade, or
   before the room's 3D/water/foliage is built for tests that read those.
2. **Behaviour where control does come must not change** (brief item 2). For each control-mode test, compare the
   old wait with the new one: same conditions, same extra settle time. A look-only test that used to wait for
   control and now doesn't must not take its pictures or measurements earlier than its subject is ready
   (e.g. a fade-in or the first frames after the cover lifts). Name any test where it can, and fix it.
3. **The four left alone.** Agree or not with each reason.
4. **Allocation-free per frame**, as the brief asks; the zero-allocation test must be real.
5. **Tests.** The mutation in the report failed 2 of 9 tests: check that the map, view and cover cases also fail
   when their own condition is removed (one mutation of your own at least). Rerun the gates yourself.
6. Fix what you find, each as its own commit with a test where one fits.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "WarpWait|Water|FallingWater|SelfTest"`.
- Live from the head you review (fresh player build, `xleft.sh sync`, `--host x-left`): the water self-test to znkd07
  and to bvyt10 PASS; one control-mode test (shop or arena) and two look-only tests that changed (e.g. SSAO or
  hair, plus foliage or fire) PASS.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/warp-settle-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/warp-settle/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks and follow-ups. No owner check is needed (dev tooling only).

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/warp-settle-review`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. Prefer `--host x-left`. Never touch windows on this machine's desktop. Clean both boxes after
  (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both sides).
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
