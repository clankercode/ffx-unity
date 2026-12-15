# B383 summon-fx: Shiva's ice shards and cold air, Anima's floor (Remastered)

Four owner reports, build 150, Macalania · Antechamber battle (map 80 `mcyt06`, Seymour), Remastered. Read only their
text and screenshots (and `snapshot.txt`); never load or copy a report's `last-save/` or `quick-save/`:

1. `.scratch/owner-2026-12-13e/reports/2026-12-13_1604_mcyt06/`: "some gfx glitching in the ice shards when shiva is
   summoned".
2. `.scratch/owner-2026-12-13e/reports/2026-12-13_1605_mcyt06/`: "shiva's face upside down in her summon intro when
   reflected in ice shards".
3. `.scratch/owner-2026-12-13e/reports/2026-12-13_1606_mcyt06_2/`: "some flickering of icey-cold-air effect around
   shiva's feet".
4. `.scratch/owner-2026-12-13e/reports/2026-12-13_1606_mcyt06/`: "some gfx glitching during anima summon, the
   textures on the floor at least".

The other two reports from that fight (1602 buffs, 1607 Anima's overdrive bar) went to B272; not this lane.

## What is known

- Summon intros are the game's own effect programs drawn by FFXU's effect path (R1 fx-remaster, B27 game-frames
  effect blend above ×1, B76 fx-capture, B300 battle-fx-2) with Remastered passes on top: effect reflections
  (B186 fx-reflections, B204 mirror-params), SSR/water (R11, B127, B142), SSAO (B124), relief (B113), shadows (R7),
  and mirrored models (B372: negative-scale models drawn inside out).
- An upside-down face in a reflection points at a flipped V or a mirrored projection in a reflection/capture pass, or
  at the game's own reflection-camera effect drawn with the wrong handedness (compare B372's mirror rule).
- Flicker at the feet (cold air) and floor glitches (Anima) point at depth fighting with FFXU's added passes
  (decals, relief, SSAO, contact shadows), an alpha/blend order change, or a pass that is on for some frames only.

## Do

1. For each report, find the cause with evidence: which pass, shader or effect id; Classic vs Remastered; ×1 vs ×2;
   frames where it differs. Say if Classic shows the same (then it is the game's own and should match the game).
2. Fix each so Remastered matches the game's intent: Shiva's face upright in the shards, no glitching shards, steady
   cold air, a clean Anima floor. Keep the Remastered additions where they are right.
3. Fix the class: census the other summon intros and big battle effects (all aeons, Overdrives with reflections,
   Seymour's and Yunalesca's fights) for the same causes; fix all that share the code path.
4. Tests that fail first for each rule you add.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Fx|Reflection|Mirror|Battle|Summon|Effect"` (narrow it to
  what you touch).
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/summon-fx`, developer saves only (make one with the dev tools or
  `--battle=` for the Seymour fight in mcyt06 if none exists; say how): frame-by-frame pictures (or a 60 fps clip) of
  Shiva's intro and Anima's summon in both looks, before and after. Look at every picture yourself and say what it
  shows.
- Cost: GPU and main-thread mean/p95 during a summon before and after.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/summon-fx tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- Buff/status icons and enemy overdrive bars (B272); Remiem door emblems (task #303).
