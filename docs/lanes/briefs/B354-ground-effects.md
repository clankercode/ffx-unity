# B354 ground-effects: battle moves' ground effects draw with a texture error (Leaping Swing and the like)

Owner bug report 2026-12-14 22:33 (build 179, Remastered, battle, `sins02_a`, speed 2x): "the leaping swing move
makes a texture error here with the ground effect. when fixing look for other similar issues and proactively fix
them." Text copy with screenshot (no saves):
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-h/reports/2026-12-14_2233_sins02_a/` (`report.md`,
`screenshot.png`, `player-log-tail.txt`). Leaping Swing is a monster's move (one of the two fiends in that fight).

## What is known

- Game effects are drawn from captured game vertices: `Runtime/Effects/EffectDrawView*.cs` (`Build`, the AtOne
  path, `EffectBlend`), with B248/B261's rules (UV limit, `GrowthHold`, `EffectBlend.Withhold`). Brief:
  `docs/lanes/briefs/B261-effect-hold.md`. Summon/ground looks were last touched by B271 `summon-looks`.
- Ground effects (shockwaves, dust rings, cracks) are flat decals on or near the battlefield floor: likely causes
  are stale vertices, a wrong texture or UV set, depth fighting with the floor, or a Remastered pass (SSAO, water,
  relief, the floor's own look) drawing over or under them.

## Do

1. Reproduce Leaping Swing (developer save 109 is in `sins02`; `--battle=F,G,N` with the formation from the report's
   battle, or the battle the brief's monsters are in) and capture the bad frames in both looks. Say what is wrong
   (texture, UVs, depth, blend, a pass) and why.
2. Fix the class: every ground or floor-hugging effect, not just this move. Find the others the owner means:
   run a census of battle moves with ground parts (a spread of fiend attacks, party overdrives and summons in
   developer saves) and list every one with the same fault, before and after.
3. Tests that fail first (EditMode, and native if the cause is there) for the rule you change.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Effect|Battle|Fire|Summon"`; native clippy and tests if
  native changes.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ground-effects`), developer saves only: Leaping Swing and
  the census moves, frames before and after, both looks. Look at the pictures yourself.
- GPU cost of effects during the move, before and after (mean and p95).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ground-effects tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/ground-effects/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the cause, the census, the fix,
tests (fail before / pass after), pictures, cost and an owner-check line. Commit it last with `git add -f`.
