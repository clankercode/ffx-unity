# B568 walk-model-auron: Auron's arm and hands, and Kimahri's tail, on the walking model

Owner reports, build 246 (`fa883355`), Remastered, Cavern of the Stolen Fayth (`nagi05`), game speed ×4, walk-model mod
on. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-20a/reports/2026-12-18_1351_nagi05/` (Auron walking, game camera): "in the walking around
   model, auron's arm runs through some animation super fast".
2. `.scratch/owner-2026-12-20a/reports/2026-12-18_1351_nagi05_2/` (paused, free camera close on Auron): "also both hands
   need work (different problems for each tho)". The screenshot shows his free (right-hand side of the picture) hand
   as a stiff black glove, fingers splayed down; the other hand rests on the sash.
3. `.scratch/owner-2026-12-20a/reports/2026-12-18_1352_nagi05/` (same place, a moment later): "another position auron's
   arm ends up in". The tucked hand now hangs by the hip instead.
4. `.scratch/owner-2026-12-20a/reports/2026-12-18_1352_nagi05_2/` (Kimahri walking): "lol and kimahri's tail is still
   out straight". Build 246 predates B534 walk-model-physics-2 (landed 29053ec6a, first in a later build), which gave
   Kimahri a tail chain; check whether HEAD still shows it straight before working on it.

## What is known

- Walking model: B483 walk-model-mod (`Runtime/WalkModel.cs`, mod `StreamingAssets/mods/walk-model/`), B514
  walk-model-yuna (each member's own move set: `WalkModel.cs` `MoveSet` rows, Auron = c003 0x1064..0x106c),
  `StateView3D.Walk.cs`, `StateView3D.WalkPose.cs`, B525, B534 (cloth/tail; follow-up (d): Kimahri's sub 3 sits inside
  his body), B541.
- Auron's arms: the game swaps Auron's arm pair by motion set (B511 menu-model-fixes, B542 auron-menu-arm: "menu
  figures hide parts by the pose set they play; battle idle shows the free arm, field idle the tucked arm"). On the
  walking model the arm pair shown may not match the clip playing, or flip between clips: likely why the arm "ends up"
  in different positions.
- "Runs through some animation super fast" at ×4: suspect a clip played at game-update rate times the speed twice, a
  clip whose length or frame rate is read wrong for c003's arm bones, or a loop of a short arm clip. Measure the
  clip time and the arm bones' angular speed per frame at ×1 and ×4 against Auron as the real leader.
- Hands: B116 hands-smooth (smooth hands default), B158 hd-faces, B194 hd-sleeves, B481 heeled-feet. The splayed glove
  may be a hand pose from the wrong motion set or missing finger bones in the retarget.

## Do

1. Reproduce on a developer save with the walking model set to Auron (and Kimahri), ×1 and ×4, game camera and a
   close free camera. Picture the arms and hands against Auron as the real party leader on the same save.
2. Find the cause of each: the fast arm, the arm that changes position, each hand. Fix the class: the arm-pair/part
   rule and hand poses must follow the clip being played for every member with alternate parts or hand sets, not
   Auron only.
3. Kimahri's tail: if HEAD still shows it straight, fix it (with B534 follow-up (d)); if not, say so with a picture.
4. Tests that fail first (part set follows the playing clip; clip time advances once per game update at any speed).

## Checks

`tools/unity.sh check`; `tools/check-test-filter.py` then `tools/unity.sh test EditMode "WalkModel|MenuFigure|Hair|Cloth"`
(adjust to what you touch). Live pictures on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/walk-model-auron`,
developer saves only: before/after contact sheet of Auron (walk, stop, idle, both hands close) and Kimahri's tail at
×1 and ×4. Sweep `7 15 27` if shared drawing code changes.

## Not this lane

The Sphere Grid's T key (B569).
