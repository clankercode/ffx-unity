land 9f90a9ac3 (B480 picker-feet-to-head; ffxu-dev merged, no code changes by review)

## Findings
1. FitBones: person rig map -> canonical body bones (needs head + a foot, else falls back); no map -> every driven bone
   except `m.Hang`, which is the same ClothOnlyChains (+ rig unmapped chains) the cloth code uses. No local name list.
   Rig map comes from the retarget map for swapped costumes, else ShownRigMap(model). Not run on every costume live;
   the report's census covers c043/c101/c102/c107 at rest.
2. Horizontal extent uses the same fit bones; gear points (weapon/armour) are collected as before, so the B382/B426
   weapon arrangement is unchanged. Only dress/cloth chains no longer widen the body. Not re-measured at 16:9.
3. Scissor: DrawMemberToCanvas and the composite both EnableScissorRect(cell rect); picker cards and Status strip share
   this stage, both looks. Hem is cut at the cell.
4. FitBones built once in StageCore, cleared on release; Frame/CollectCurrentPoints loop an array. No LINQ/closures
   per frame (fit.Contains is staging-only).
5. Tests: 2 new (wedding with map, cloth chain without map), reported red on old framing (2.84 vs 1.42).
6. ResidentModelCache: separate lane (different file/framing path); not touched.

## Run
- tools/unity.sh check: FFXU compile ok.
- EditMode filter: 171/171 passed (report said 169; ffxu-dev merge added tests).
- No drawing fix, so no selftest rerun.

## Follow-ups
- ResidentModelCache loading showcase still frames by mesh points (Lulu's skirt counts).

## Owner check
Wear the wedding dress (Settings > Yuna outfit), open Triangle > Status/Abilities/Equipment: Yuna as tall as the
others, feet on the card line, hem stops at the card. Lulu slightly taller than before; strip matches.
