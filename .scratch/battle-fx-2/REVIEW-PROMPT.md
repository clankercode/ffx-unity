# Review and fix B300 battle-fx-2 (medium effort)

You own the independent review of lane B300 `battle-fx-2`: the worktree `/data/projects/ffx-unity-wt/battle-fx-2`
(branch `lane/battle-fx-2`). The implementer (Opus) reported `ready 87ab3c06b`; its report is
`.scratch/battle-fx-2/REPORT.md`; the brief is `docs/lanes/briefs/B300-battle-fx-2.md`. The diff,
`git diff ffxu-dev...87ab3c06b` (C# only, +292/-13):
- `WeaponFireTracker.cs`, `VfxActorDraws.cs`, `StateView3D.cs`: Compact (Remastered) gear flames sized from the
  gear's shown box (7e5c75b89) and centred on the game's own fire centroid on the gear (41403c2ea); this also
  changed Wakka's ball;
- `FireScreenTests.cs`: 4 new tests;
- `GameFramesTest.cs` / `PoseSelfTest.cs`: `--party` for the battle it starts (0914e6a0b).
- Item 1 (Thrust Kick) has no code: the report says the game itself never animates the kicked member.

## Do

1. **Every weapon fire, not only Rikku's.** The size and centring change is shared by all gear flames: check all 7
   party members' fire-elemental weapons (and Wakka's ball) in both looks, plus enemy or summon fires that go
   through the same tracker, if any. Nothing that worked before may now sit off the weapon or shrink to nothing
   (tiny or empty gear boxes, gear hidden mid-attack, gear swapped in battle, a weapon not yet drawn). Look at the
   lane's flame sheet (`.scratch/battle-fx-2/pics/flame-sheet.png`) yourself and make one of your own live.
2. **The centroid read.** Where does "the game's own fire centroid" come from? Bounds on every read; no stale value
   after the member changes gear, dies, leaves the party or the battle ends; nothing per frame when no fire shows.
3. **Thrust Kick.** Check the report's cause: the kicked member is hidden (0x12) while the camera is on YKT-63, and
   the game never animates them. If you agree, say so with the evidence; the FFXU fly-off is the owner's decision
   (follow-up), not a fix here.
4. **Cost.** Main thread +0.10 ms mean / +0.60 ms p95 is reported: find where the p95 comes from and whether it can
   be cut cheaply (rule: no long cost-cutting rounds).
5. **Tests.** Each new test fails without its change: run one mutation yourself. Rerun the gates yourself.
6. Fix what you find, each as its own commit with a test.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Fire|FireScreen|WeaponFire|VfxActor|StateView|GameFrames"`.
- Live from the head you review (fresh player build, `xleft.sh sync`): Rikku's flame weapon in battle at Mt. Gagazet
  or another developer save with her fire weapon, both looks; one other member's fire weapon.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-fx-2-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/battle-fx-2/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, cost, follow-ups, and an owner-check text.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-fx-2-review`.
  Developer saves only; the owner's report copies in `.scratch/owner-2026-12-14/reports/` are read-only and their
  `last-save/` is never loaded or copied; never `~/.config/unity3d/`. `--exclusive` at most 300 s, windowed. Prefer
  `--host x-left`. Never touch windows on this machine's desktop. Clean both boxes after (`--host x-left clean
  --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both sides).
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
