# Review and fix B333 double-input-speed (agy Gemini 4 Neon, high)

You own the independent review of lane B333 `double-input-speed`: the worktree
`/data/projects/ffx-unity-wt/double-input-speed` (branch `lane/double-input-speed`). The implementer reported
`ready dc9f52463`; its report is `.scratch/double-input-speed/REPORT.md`; the brief is
`docs/lanes/briefs/B333-double-input-speed.md`. The diff is `git diff ffxu-dev...dc9f52463` (16 files, +2050/-3):
native hooks on `inputGetCurTime` (`0x0063_0c60`, real time instead of game time) and `TOGetPadStatus`
(`0x008b_7cd0`, held mask kept across `g_TOPadGetCtrl == 0` ticks), a pad trace, and `GameInput` same-frame
edge tracking through `InputSystem.onEvent`.

## Do

1. **Every caller of the hooked clock.** `inputGetCurTime` may be read by more than the repeat timers. Find every
   caller in the game (the lane's notes, ffx-rust/upstream docs, the import/disassembly tools the repo already uses)
   and check that real time is right for each one at ×1, ×4 and ×16, and in virtual-clock runs (sweep, benches).
   Anything that should follow game time (animations, timeouts, minigames, blitzball, the Sphere Grid, battle
   timers, Lightning dodging, Chocobo races) must not change. List the callers and the verdict for each.
2. **The `TOGetPadStatus` hook.** Check that keeping the held mask across `g_TOPadGetCtrl == 0` ticks cannot leak a
   press into a screen that should not see it (a menu closing, a battle ending, a cutscene starting, the bug report
   or Esc menu, an unfocused window with B322's gates) and that ×1 is byte-for-byte as before.
3. **`GameInput`.** `InputSystem.onEvent` tracking: subscribe/unsubscribe on every path (domain reload, quit, F7,
   host restart), 0 B/frame (`AllocCounter`), focus gates still hold (B322 `GameInput.Gates`, B332 if merged), and
   FFXU's own menus still get exactly one edge per press.
4. **The x-left misses** (`held=0` on one check per run): find whether it is the test or the product; a real
   press must never be lost. Fix it or prove it is the self-test.
5. **Hold repeat at speed**: ×4 gives 8-9/s against ×1's 7-8/s; check this matches the game's own repeat as closely
   as the frame rate allows, and that held Sphere Grid / menu scrolling doesn't feel faster at ×4/×16.
6. Fix what you find, each fix as its own commit with a test where one fits. Tests must fail before a fix.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `build linux`, `install-unity`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode
  "GameInput|BattleMenu|Focus|PauseHolds|CutsceneSkip|Input|SelfTestRetapGuard|SphereGrid|Blitz"`.
- Live: `--selftest-input-speed` on x-boss and x-left (log lines only), and one minigame that uses timing (blitzball
  or the Lightning plains dodge, from a developer save) at ×1 and ×4 to prove it is unchanged.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/double-input-speed-review tools/xleft.sh --host x-left sweep 7 15 27`
  exact.
- A progress build may hold the build lock: queue behind it.

## Finish

Write `.scratch/double-input-speed/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then the caller list with verdicts, findings, fixes with commits, checks, follow-ups and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait. If a turn
  ends on a server error, carry on from your notes.
- **Players:** only through `tools/xleft.sh` with `--host x-left` (or `--host x-boss`) and
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/double-input-speed-review`; developer saves only; never `.scratch/owner-*`
  saves or `~/.config/unity3d/`; windowed; clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
