# B221 fp-cutscene-lag: cutscenes drop to ~3 fps in the First-person camera

Owner (2026-12-10 14:05-14:06, build 119, reports `guad06` 1405, 1405_2, 1406): in the Guadosalam mansion's
Great Hall (map 141 `guad06`, story 1104), at ×2 game speed, "some parts here are lagging hard. like 3fps. and
opening up the bug report thing (which pauses) seems to fix it". Then: "it seems much better now i disabled 1st
person mode. so might be something to do with that or locking camera during cutscenes". Window 3440×1440,
Remastered, Radeon 8060S. The log tail ends with "ffx-host: slow: update 78563 has run for 10 s; the main thread is
in FFXApplication_animate".

## Start from

`tools/wt.sh new fp-cutscene-lag`. The owner's save from just before the scene (quick save Q-68, map 141, read-only
copy) is at `.scratch/fp-cutscene-lag/saves/guad06-q68` in your worktree (git-ignored). Load it with
`--loadpack=<path>`. Copy it into your run folder for player runs, delete it from both boxes when you clean up, and
never commit it. You still never open `~/.config/unity3d/` and never use any other owner save.

## Do

1. **Reproduce and measure.** Run the save with the First-person camera (`Runtime/Cameras/CameraModes.cs`; find
   the flag or setting the self-tests use) and again with the Game camera, at ×1 and ×2, letting the cutscene play
   (`--pose-watch=S --pose-tap` if it needs taps). For each run, log game updates per second and main-thread work
   minus waits (mean, p95, p99), and say where the time goes (BenchProbe / the host-cost seam / the slow-update
   lines). Do this in numbers only: don't open any picture.
2. **Find the cause.** Look at what First person does while the game holds control: a camera fighting the game's
   camera channel, a per-frame rebuild, the see-through fade, colliders, a lock or wait between the main thread and
   the game thread (the "slow update" line points at the game thread waiting), or a pause or hold that never
   releases. Why does opening the bug report (a pause) fix it?
3. **Fix the class, not the room.** During a cutscene or event (the game has control), First and Third person must
   cost no more than the Game camera. If the right behaviour is to hand the camera to the game during cutscenes,
   do that and say so. Check that walking control and the camera come back as before when the event ends.
4. **Census.** Run two or three other cutscene rooms in First person (e.g. developer saves near Luca or Kilika
   events) to show it's fixed generally, not only in guad06.
5. **Tests.** EditMode tests for the rule you fix, and one self-test or bench line that fails before and passes
   after: a cutscene in First person stays within 1 ms of the Game camera's main-thread work.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Camera|ThirdPerson|FirstPerson|<your filter>"`.
- If you touch native code: `tools/native.sh clippy`, `build`, `install-unity`, `test`.
- `tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** don't open image files yourself. Judge from logs, numbers and tests; the lead looks at any picture.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/fp-cutscene-lag`.
  `--exclusive` runs at most 300 s. Never touch windows on this machine's desktop. While ffx-multiplayer holds
  x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. `tools/unity.sh`
  takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/` first; then git add, `python3 -I tools/check-privacy.py`, and commit, with no
  attribution. Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/fp-cutscene-lag/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then the cause with
   evidence, each change (file:line), the before/after numbers per camera mode and speed, the census, the checks
   with numbers, and the owner-check text.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), and
   confirm the save copies are gone.
4. Stop.
