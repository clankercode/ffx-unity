# Review and fix B296 water-looks (high effort)

You own the independent review of lane B296 `water-looks`: the worktree `/data/projects/ffx-unity-wt/water-looks`
(branch `lane/water-looks`). The implementer reported `ready eb6349768`; its report is
`.scratch/water-looks/REPORT.md`; the brief is `docs/lanes/briefs/B296-water-looks.md`. The diff,
`git diff ffxu-dev...eb6349768` (16 files, +607/-101), is C# only:
- `WaterRules.HidesBakedReflection` + `WaterRuntime` + `WaterSelfTest`: the game's baked upside-down reflection
  is kept drawn under R11's planar mirror in every look (bika00 palms); `--water-hide-baked` gives the old rule;
- `Effects/GrowthHold.cs` (`PairedQuads`) + `EffectDrawView.Rendering.cs`: a cross-fading growth made of doubled
  quads is drawn whole instead of half every other update (the bvyt00/bvyt10 splash flashing, both looks);
- `FallingWater/*` (`FallingWaterClip`, `Place`, `Probe`, the self-test), docs, tests.

## Do

1. **GrowthHold is shared by every effect** (fire, smoke, summons, battle FX, pyreflies). Check `PairedQuads` can't
   match an effect that isn't a cross-fade, can't draw both halves where the game draws one, and costs nothing per
   frame for effects without pairs. Census or test over effect kinds; one live non-water effect (a battle or a fire
   room) before/after, both looks.
2. **Baked reflection kept.** Check it can't double a reflection where R11's mirror does see the object (two copies,
   one offset), across the water census rooms (bika00, klyt00, znkd10, ptkl02, lchb05, bsil05), Remastered only;
   Classic unchanged.
3. **znkd07 and bvyt10 warps time out** in a scene; the self-test still fails there. Say whether that's this lane's
   or pre-existing (try the same warp on ffxu-dev).
4. **Tests.** Each new test fails without its change: run one mutation yourself. Rerun the gates yourself.
5. Fix what you find, each as its own commit with a test.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Water|FallingWater|GrowthHold|Effect|FxCapture|Fire|PyreSmoke"`.
- Live from the head you review (`xleft.sh sync`): bika00 and bvyt00 in both looks; one non-water effect room.
  Pictures/clips you look at yourself, in `.scratch/water-looks/review/`, never in git.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/water-looks-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/water-looks/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, cost, follow-ups, and an owner-check text.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/water-looks-review`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. Never touch windows on this machine's desktop. Clean both boxes after (`--host x-left clean --all`, then
  `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both sides).
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
