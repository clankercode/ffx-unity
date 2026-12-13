# Review and fix B301 cloister-shiva (high effort)

You own the independent review of lane B301 `cloister-shiva`: the worktree `/data/projects/ffx-unity-wt/cloister-shiva`
(branch `lane/cloister-shiva`). The implementer (agy) reported `ready d3ad0766b`; its report is
`.scratch/cloister-shiva/REPORT.md`; the brief is `docs/lanes/briefs/B301-cloister-shiva.md`. The diff,
`git diff ffxu-dev...HEAD` (10 files, +421): `CutsceneSkip.cs` (BattleWindow now gated on `World.Battle`),
`CloisterRules.cs`/`CloisterView.cs` (`IsOfferUiBlocked`), native `cloister.rs` and `CloisterSites.cs` (Macalania
`unsolved_from=1542`, `done_story=1557`, one step `w44 e4`), `CloisterSelfTest.cs`, tests, the upstream write-up.

## Do

1. **Stale BattleWindow.** The lane says `BTL_WINDOW_OPEN` stays non-zero on the field after a battle. Check every
   reader of `Menus.BattleWindow` in `Runtime/` (not only the two changed) and say whether any other one still trusts
   it outside battle. Check the `World.Battle` gate is right during the battle-start and battle-end frames (no skip
   offered while a battle is opening or its results show).
2. **Macalania story window.** Check the new window (`1542..1557`) and the `w44 e4` exit against the game's scripts
   (read-only: ffx-rust, the decompile): no offer on the way in (`1530`), an offer at `1545` and `1550`, none at
   `>=1557`; the exit really writes `1557` and lands in room 106 with the escape scene intact (no story step skipped
   that later needs to run). The other five cloisters are unchanged in behaviour (the table in the report).
3. **The Destruction Sphere prize.** At Macalania the prize given is the game's own (the report says Luck Sphere):
   check it matches the chest the game would give, and the treasure flag is set so the chest can't be taken twice.
4. **Self-test changes.** `CloisterSelfTest.cs` grew by 168 lines (`storypt:`, `--cloister-win-battle`, NameEntry
   handling). Check they are dev-only, can't hang (time-outs), and don't change normal runs.
5. **The pre-existing failure.** The report says `--selftest-cloister-manual --devsave=7` fails at Besaid Beach on 4
   hidden focusable `ScrollerSlider` controls. Check whether that is on `ffxu-dev` too (run it once there if cheap);
   write it as a follow-up with the cause if you find it, don't fix it here unless trivial.
6. **Tests.** Each fails without its change: run one mutation yourself (native and C#). Rerun the gates yourself.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test`; then `tools/native.sh install-unity`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Cloister|CutsceneSkip|TestHelper|BattleMenu|BattleHud"`.
- One live run from the head you review (`xleft.sh sync`): devsave 57 through Seymour to story 1550, the offer, the
  prize, landing in room 106, with pictures you look at yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloister-shiva-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/cloister-shiva/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, follow-ups, and an owner-check text.

Commit it last (`git add -f`, `.scratch/` is ignored) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloister-shiva-review`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. Never touch windows on this machine's desktop. Clean both boxes after (`--host x-left clean --all`, then
  `--host x-boss`).
- Nothing derived from the game goes into git (no game art or text). `upstream/`, ffx-rust and the game folder are
  read-only. No GPL/LGPL.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution. If
  `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- Never push, never run `tools/wt.sh land`, never edit the main tree.
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
