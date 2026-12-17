ready 4d7cc2dd6

# B531 flora-near-shrink — REPORT

What changed (9 shaders + Foliage.hlsl + tests): the B295/B404 view-share
shrink is gone from every flora layer (grass, bush, cover, detail, joint
plant, underwater, restyled vine, Macalania crystals and motes). Drawn scale
is constant at any distance; only the far fade touches scale. Near the lens
a piece dithers out (screen-door, interleaved gradient noise, all three
passes) over ~3 near-plane depths (gone ≤0.7 m, full ≥2.2 m at near=0.5) —
no size change, no pop. Path/lens clearance stays by placement (walk field +
camera path); `--flora-legacy-b295` now only disables the dither.

Numbers (shader maths mirrored in C#): OLD crystal drawn scale 0.000 at
cameras 4–200 m away; OLD generic 0 at ≤12 m, 0.585 at 20 m, 1 at ≥30 m; NEW
2.300/1.000 constant. Of 101 synthetic sprays OLD drew 0 fully at
10/15/20/30/40/50/60/80 m; NEW draws 101/101. At the owner's five steps no
crystal is inside the near band, so the drawn count is identical at every
step (maca00 census: 14,457 crystal pieces, 7,318 shards + 7,139 motes).

Lake questions (0046 report):
1. Nothing of the lake is missing in Remastered. The Classic-vs-Remastered
   pair from the owner's camera (lake-pair.png) shows the same ice surface
   in both looks; the “hole” was the old shrink/dither artefact. Lead to
   confirm by eye.
2. No FFXU layer changes walking, collision, walk mesh, maps or NavMap:
   flora is GPU-instanced, creates no GameObjects, colliders or physics
   layers; room colliders are the room's own MapParts (layer 30). Pinned by
   FloraPiecesCarryNoColliders.

Checks: `tools/unity.sh check` → compile ok, exit 0. check-test-filter ok.
EditMode (Flora|Foliage|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|
SelfTestRetapGuard|FloatSortGuard) → 201/201 passed (XML verified), incl.
DrawnScaleIsConstantAsTheCameraApproaches, NoFloraShaderShrinksNearTheCamera,
FloraPiecesCarryNoColliders. Live on x-left (devsave 7): maca00 dolly+lake,
mcfr00, bsyt00 all PASS; klyt10 indoor, no flora, PASS. Sweep 7/15/27: 3/3
exact. Cost (exclusive, --foliage-cost=5): +crystal vs off — main −0.007 ms
(p95 3.00), render +0.07 ms (p95 1.26), GPU +0.31 ms (p95 2.49); before-cost
≈ this build, dither off.

Pictures in .scratch/flora-near-shrink/shots/ (lead to look): before- and
after-owner-strip.png (rock keeps its crystals), lake-pair.png,
lake-classic/remastered.png, maca00-classic/foliage.png,
mcfr00-classic/foliage.png, bsyt00-classic/foliage.png, raw/ (all 24 run
PNGs + sweep diffs).

Follow-up: none for the shrink; crystal look is B532. .scratch keeps logs,
numbers.md, owner copies and shots as evidence (owner copies never
committed). Includes the ffxu-dev merge (668bfc2f2).
