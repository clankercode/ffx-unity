# Review and fix B343 ops-tap-regression (agy Gemini 4 Neon, high)

You own the independent review of lane B343 in `/data/projects/ffx-unity-wt/ops-tap-regression` (branch
`lane/ops-tap-regression`). The implementer reported `ready 4d1422725`; its report is
`.scratch/ops-tap-regression/REPORT.md`; the brief is `docs/lanes/briefs/B343-ops-tap-regression.md` plus the owner's
change `.scratch/ops-tap-regression/NOTE-single-tap.md` (`\` is now one tap, kept from the game). The diff is
`git diff ffxu-dev...4d1422725`.

## Do

1. **Single tap.** One press of `\` opens and one closes the operations menu; Esc, pad B, mouse back and the X close it;
   `\` never reaches the game in any state (field, battle, menus, movies, name entry) and can't be rebound. It must not
   open over name entry, the Esc menu, save screens, the room map, F12 or the bug report box. A held `\` must not
   flicker open/closed (one press = one toggle).
2. **GameInput.cs** is shared by every input path: read the three "standalone" fixes (same-frame release + re-press,
   pad `sawRel`, the new-keyboard first event) line by line. They must not let a withheld key or a speed chord leak
   to the game, double a press, or drop one. Check B333's double-input-speed tests and B332 auto-input-unfocused
   behaviour still hold. Say for each fix whether it is a real bug with a failing-first test.
3. Stale text: `grep -rn -i "double tap\|double-tap\|\\\\ \\\\"` outside `docs/lanes/`.
4. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "GameInput|FfxuKeys|OpsCameras|SelfTestInput|Operations|AutoInput"`.
- On x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ops-tap-review`, developer saves only:
  `--selftest-ops-cameras=quick --devsave=7 --assume-focus` PASS (also once with `--fps-cap=8`),
  `--selftest-input-speed` PASS, `--selftest-resume-control` PASS.

## Finish

`.scratch/ops-tap-regression/REVIEW.md`: line 1 `land`, `land with follow-ups` or `not ready`; line 2
`reviewed head <sha>`; then findings, fixes with commits, checks, follow-ups, owner-check line. Commit it last
(`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree; never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- Players only through `tools/xleft.sh`; never `.scratch/owner-*` saves or `~/.config/unity3d/`; clean the box after.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
