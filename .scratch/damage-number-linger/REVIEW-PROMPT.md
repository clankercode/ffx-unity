# Review and fix B330 damage-number-linger (glm54, high)

You own the independent review of lane B330 `damage-number-linger`: the worktree
`/data/projects/ffx-unity-wt/damage-number-linger` (branch `lane/damage-number-linger`). The implementer reported
`ready 9a2fe7f44`; its report is `.scratch/damage-number-linger/REPORT.md`; the brief is
`docs/lanes/briefs/B330-damage-number-linger.md`. The diff is `git diff ffxu-dev...9a2fe7f44` (7 files, +1243/-58):
`Runtime/UI/BattleHudView.cs` keeps its own real-time copy of each damage number so it stays on screen as long at
×2-×8 as at ×1; `BattleDamageSelfTest.cs` measures it live; rule tests.

The lane measured ×1 986 ms, ×2 1008, ×4 1014, ×8 1165, 0 B per steady frame.

## Do

1. **Correctness of the linger copy.** Read the new code in `BattleHudView.cs` line by line:
   - a new number on the same battler stacks above and never reuses a lingering one by mistake (the `above` rule);
   - battle end, room change and the Classic/Remastered switch (F7) clear lingering numbers;
   - the cap (about 32) drops the oldest first, and a long ×8 multi-hit chain stays bounded;
   - paused (Esc menu, Pause) the numbers hold and resume, not jump;
   - at ×1 and below nothing changes (compare the drawn rise/fade against the old formula).
2. **×8 at 1165 ms is 18% over ×1.** Find out why (frame step, game list timing, fade start) and fix it if the
   cause is in this code; otherwise explain it in REVIEW.md.
3. **Allocations.** No per-frame allocations once built (strings only when the value changes, pops reused).
4. Fix what you find, each fix as its own commit with a test where one fits. Tests must fail before a fix.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleHud|BattleDamage|BattleUi|Pop"`.
- Live (fresh `tools/unity.sh build linux64`, `tools/xleft.sh --host x-left sync`): `BattleDamageSelfTest` at ×1
  and ×4 (log lines only), if you changed runtime code.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/damage-number-linger-review tools/xleft.sh --host x-left sweep 7 15 27`
  exact, if you changed runtime code.
- A progress build (release 177) may hold the build lock: queue behind it.

## Finish

Write `.scratch/damage-number-linger/REVIEW.md`:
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
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/damage-number-linger-review`; developer saves only; never `.scratch/owner-*`
  saves or `~/.config/unity3d/`; windowed; clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
