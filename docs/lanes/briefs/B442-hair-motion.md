# B442 hair-motion: Yuna's hair calm when walking; Rikku's braids and FFX-2 hair move like hair

Owner reports, builds 202/203, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16c/reports/2026-12-16_0545_bvyt09/` (Via Purifico): "Yuna's hair goes a bit wild when she walks."
2. `.scratch/owner-2026-12-16c/reports/2026-12-16_0546_bvyt09/`: "hair goes wooooo." (same room; the rest of this report is B445)
3. `.scratch/owner-2026-12-16c/reports/2026-12-16_0656_mtgz08/` (Gagazet, a cutscene): "Rikku's hair (ffx high poly) particularly the braids at the
   back is not hair-like enough. they are very stiff."
4. `.scratch/owner-2026-12-16c/reports/2026-12-16_0638_mtgz02/` (Gagazet, a cutscene): "rikku's hair (ffx-2 model) should have hair physics"

## What is known

- Hair cards and their motion: B245 hair-rebuild, B198 hair-roots, B225 hair-blend, B305 hanging-braids (Rikku's
  braids, Yuna's hair tail), `Runtime/Look/Hair/HairSurface.cs`, `Runtime/ClassicLibrary.Hair.cs`.
- B336 x2-hair-see-through fixed FFX-2 hair drawing; FFX-2 models came with B302 and their hair has no motion yet.
- B438 costume-cloth (queued) owns the FFX-2 cloth (Rikku's scarf, Yuna's skirt). Share the solver, not the lane.

## Do

1. Find why Yuna's hair overreacts while walking: too little damping, root motion fed in at walk speed, a step at
   ×2+, or a collision push. Fix the class for every character whose hair moves.
2. Rikku's HD braids swing with weight and follow-through instead of moving stiffly.
3. FFX-2 Rikku (and FFX-2 Yuna's hair if it has none) gets the same hair motion as the FFX models.
4. Tests that fail first for the settings or solver rules you change. Clips at 60 fps of a walk and a turn, before
   and after, for each character.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Hair|Cloth|ModelDetail|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Clips with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-motion`, developer saves only; sweep `7 15 27`.
- Cost: main thread and GPU before and after in a room with three party members.

Runner: Opus high (needs clips and judgement).
