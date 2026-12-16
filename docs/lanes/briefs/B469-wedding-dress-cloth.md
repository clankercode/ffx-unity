# B469 wedding-dress-cloth: Yuna's wedding dress collides with her body, feathers rest the right way, hair moves, and a cloth guide

Owner reports, builds 209/212/214, Remastered. Read only their text, screenshots and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-16h/reports/2026-12-16_1437_bvyt09_2/` (Via Purifico, field): "when yuna runs in the wedding dress, her foot pokes through
   the back. We need a lot of cloth/fabric work on the dress so it works correctly and looks good. We should maintain
   docs and/or a guide for fabric stuff since it's been troublesome for us in the past."
2. `.scratch/owner-2026-12-16h/reports/2026-12-16_1439_bvyt09/`: "with the fabric, it actually works okay when yuna is running and not obstructed
   (then it billows out a bit behind her like one might expect)".
3. `.scratch/owner-2026-12-16h/reports/2026-12-16_1610_bvyt09/`: "yuna wedding dress feathers on back still rotate weirdly." Owner video
   `~/Videos/Screencasts/Screencast_20261216_160959.webm`: 0:00-0:04 run/stop at ×2; 0:05-0:29 the same at ×0.25.
   "I'm not sure what the correct orientation is meant to be, but we definitely don't have it at rest." You may read the
   video and extract frames into this lane's own `.scratch/` only.
4. `.scratch/owner-2026-12-16h/reports/2026-12-16_1806_bvyt09_a/` (battle): "the back of yuna's leg pokes through her dress. Can we add collision for
   the fabric so that it doesn't clip into her body?"
5. `.scratch/owner-2026-12-16h/reports/2026-12-16_1811_bvyt09_a/` (battle): "add hair physics to yuna (wedding dress) model's hair".

## What is known

- B439 yuna-wedding-outfit (4c224f315) made the outfit; B208 cloth-drape and B218 cloth-cull-root own the cloth solver;
  B442 hair-motion and B225/B245 own hair cards. B438 costume-cloth (in review, not landed when this brief was written)
  added `ClothChains.cs`: one rule set for outfit chains (the wedding feathers among them), side-keeping, collision,
  game-time stepping. **Start after B438 lands; merge ffxu-dev first** and build on ClothChains, don't fork it.
- The feather rest pose: B438 says chains keep their side. The owner still sees them turn at rest, so check the rest
  orientation against the bind pose and the game's own feather bones (if any), not only the chain's solve.

## Do

1. Body collision for the dress panel and skirt: capsules or a signed-distance proxy on the legs/hips that follow the
   game's bones, so a running or battle-stance leg never pokes through. One rule for every cloth piece with a body
   behind it (FFX-2 skirt, wedding dress, Lulu's belts if they use the same path), not a wedding-dress special case.
2. Feathers: find the right rest orientation (bind pose / game bones) and make the chain return to it at rest and
   after stops at ×0.25 to ×4. A test that fails first: the rest pose drift after N run/stop cycles.
3. Hair physics on the wedding-outfit model's hair, using the existing hair path (B442/B225) if the mesh allows, else a
   small chain set like the feathers.
4. Write `docs/cloth.md` (or extend an existing cloth doc): how cloth and chains are built, stepped, collided and
   reset; the knobs; the tests and pictures to take; the past failures (B208, B218, B438, this lane). Link it from
   docs/lanes/RULES.md's related list if there is one.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Cloth|Hair|WeddingOutfit|Retarget|ModelDetail|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/wedding-dress-cloth`, developer saves only: run/stop
  clips at ×0.25, ×1 and ×2 (60 fps), one battle stance; before/after; sweep `7 15 27` exact. Cost: main and GPU, mean
  and p95, against HEAD.

## Not this lane

- Heeled feet (B438 follow-up), other outfits' looks.
