# Review and fix B332 auto-input-unfocused (glm54, medium)

You own the independent review of lane B332 `auto-input-unfocused`: the worktree
`/data/projects/ffx-unity-wt/auto-input-unfocused` (branch `lane/auto-input-unfocused`). The implementer reported
`ready 5c5cac951`; its report is `.scratch/auto-input-unfocused/REPORT.md`; the brief is
`docs/lanes/briefs/B332-auto-input-unfocused.md`. The diff is `git diff ffxu-dev...5c5cac951` (18 files, +680/-21):
a shared helper `Runtime/AutoInputHold.cs` (`AutoInputHold.Sync(host, want)`) used by the Sphere Grid sweep, the
cloister skip, auto Tech Copy, the opening logo skip and a load's way out of menus, plus `GameHost` changes (log on
change, F12 holder names, input off after two failed UI ticks).

## Do

1. **No hold left behind.** For each of the five owners, find every way the run ends (finish, cancel, view closed,
   room change, battle end, host fail/stop, F7, quit to title) and check the hold is let go. A stuck hold means the
   game thinks it is focused while the window isn't: check `DropAutoInput` still clears everything.
2. **The player's input stays gated.** While a hold is on and the window is unfocused, the player's keys, mouse and
   pad must still do nothing in the game (B322's `GameInput.Gates` / `KeyThisFrame`). Read the gate code with the new
   changes and check no new path lets the player's input through.
3. **The new `GameHost` behaviour.** "Switches its own input off if the UI tick fails twice": make sure this cannot
   trip in normal play (a single slow frame, a room load) and that it recovers or logs clearly.
4. **Runs that should not go on:** steps that wait on the player's own choice must still wait for focus. Check the
   census in the report against the code (`Ui.cs`, `PauseView.cs`, `SaveController.cs`).
5. No per-frame allocations (`AllocCounter`).
6. Fix what you find, each fix as its own commit with a test where one fits. Tests must fail before a fix.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode
  "SphereGrid|Cloister|Blitz|PauseHolds|Focus|CutsceneSkip|BackgroundPower|GameInput|AutoInputRun|Opening|LoadAnywhere|SaveController"`.
- If you change runtime code: fresh `tools/unity.sh build linux64`, `tools/xleft.sh --host x-left sync`, the Sphere
  Grid sweep self-test unfocused (log lines only), and
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/auto-input-unfocused-review tools/xleft.sh --host x-left sweep 7 15 27`
  exact.
- A progress build may hold the build lock: queue behind it.

## Finish

Write `.scratch/auto-input-unfocused/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then the findings, fixes with commits, checks, follow-ups and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **You must not read image files.**
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- Long jobs run in the background; wait on their exact PID and keep working.
- **Players:** only through `tools/xleft.sh` with `--host x-left` and
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/auto-input-unfocused-review`; developer saves only; never `.scratch/owner-*`
  saves or `~/.config/unity3d/`; windowed; clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
