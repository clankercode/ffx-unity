ready 5eace84b

# B174 backfaces: report

Lane commits: 65270e0b (fix + tests), 62d503b4 (model close-up self-test), merge of ffxu-dev (B158 hd-faces,
B171 menu-leftovers), 5eace84b (docs).

## Causes

1. **Stand-in heads hollow.** `StandInHumanoid`'s ellipsoids (head, hands, feet, joints) were wound inside out:
   triangles (i0,i2,i1) faced inward. The signed volume of the ellipsoid submesh was −4.03. Under Cull Back only
   the far inside wall drew, so the heads looked hollow and dark. The tubes were already wound outward, but their
   ends were open.
2. **See-through fiends show their inside.** For characters, `ClassicMaterials.Apply` used
   `StateOf(new MaterialExtras(), layer)`, so every non-glass character material got Cull Back and the game's own
   pass cull was ignored. The game draws its `DOUBLE_SIDED` variant with cull NONE. The Water Flan's innards
   (m016 material 1: Opaque pass, cull NONE) are wound inward (signed volume −360). With Cull Back, FFXU drew only
   the far wall of the innards, seen from inside, through the see-through shell.

## What the game does

The game's pass data (MaterialExtras `ffx_passes`, mapped by `MapPass`): `DOUBLE_SIDED` parts take an Opaque or
Transparent pass with cull NONE. Every other character part is cull FRONT with clockwise front faces, which is
Unity's Cull Back after the importer's handedness flip. The double-sided pixel program
(`PhyreChrLitShader.fx`, Opaque variant translated with `ffx-import effect --wgsl`) never reads the facing, so
back faces are lit the same as front faces. FFXU's shader does the same.

The flan shell (m016 material 4, `ALPHA_ENABLED` + `SPECULAR_SUGIMOTO`, FFXU's glass from B40) is single-sided
with depth write in the game too. All 86 glass materials in 61 models are Cull Back with depth write, so no
character needs a two-pass back-then-front draw or a depth pre-pass. The 1225 game-blended materials in 598
models that FFXU draws opaque with an alpha cut (B40's choice) are not changed by this lane.

## Fix (shared path, all characters)

- `ClassicMaterials.Apply`: a non-glass character keeps FFXU's opaque, alpha-cut state but takes its cull from
  the game's mapped pass (`CharacterCull`). Without pass data it falls back to Cull Back. Map and layer materials
  are unchanged. Cloth (ClothView, and B158's cloth copy) and ActorFader copy the material, so they inherit the cull.
- `StandInHumanoid`: ellipsoid winding flipped to (i0,i1,i2), and the tube ends capped, both facing outward.
- Tests (`BackfaceTests.cs`): `MeshWinding.InwardTriangles` / `SignedVolume` check every stand-in triangle
  faces outward (plus a negative control), and cull tests cover double-sided, single-sided, no-pass and map
  materials.

## Census (829 models, 3144 materials; tool `.scratch/backfaces/py/census.py`, output `census.txt`/`census.json`)

Mapped pass / cull / blended: Opaque Back unblended 1760; Transparent Back blended 1285; Opaque Off 51;
Transparent Off blended 22; OpaqueNoMSAA Back 22; postTransparent Back blended 4.

**Changed: 73 materials in 35 models, all Back → Off. No blend changes.**
c004 Kimahri (m0,1,3,4,8,9,11), c006 Lulu m19, c008 Seymour (m0–m10), c101 m12, c102 m0, c104 m0/m5/m20,
c802 m0, c803 m0, c807 m0/m1, c812 m0–m2, c813 m0/m1, c816 m0/m1, c817 m0/m1, c904 m0/m5/m34,
m016 Water Flan m1, m018 Snow Flan m1, m019 Ice Flan m2, m020 Flame Flan m1, m021 Dark Flan m1, m085 Behemoth m5,
m112 (m0,1,3,4,8,9), m140 Sin m0/m9, m169 m9, m232 Water Flan m1, m241 Aqua Flan m1, m267 Anima m1,
m288 Yojimbo m9, m295 Jumbo Flan m1, m340 Dark Yojimbo m8.

## Pictures (all in `.scratch/backfaces/pics/`, nothing committed)

- `standin-heads-{remastered,classic}.png`: devsave 12 `--battle=34,0,0 --anim-standin=all`, before on top and
  after below. Heads are hollow and dark before, solid and lit after. Full frames are in `before/` and `after/`
  (both looks, stand-ins all and none).
- `closeups/{remastered,classic}-NAME.png`: the 10 worst models (m016, m295, m267, m140, c008, c004, c006, c817,
  c812, m085), from the new `--selftest-model-closeups`. Each shows four turns, with the top row at Cull Back
  (before) and the bottom row as built (after). Changed pixels: c817 1.05%, m016 0.94%, c812 0.93%, m295 0.59%,
  m267 0.22%, m140 0.04%, c008 0.02%, c004/c006/m085 ~0%. Remastered and Classic match. The flan's innards now
  show their near wall, not the inside of the far wall. c812/c817 gain their double-sided hair and inner cloth.
- `before-flan/`, `after-flan/`: Water Flan battle, devsave 7 `--battle=6,0,0`, both looks. The flan is small
  there, so use the close-ups. Whole battle frames differ 4–28% between runs from rain, lightning and animation
  timing, so they are not a pixel test.

## Sweep (Classic look, x-left)

`tools/xleft.sh sweep 7 15 27`: 3/3 self-checks PASS, 3/3 exact map/update matches, all within 12/255 of the
game references (median 6.897, worst 9.347). The battle saves used here (7 and 12) are field saves. Their battles
were checked with pictures in both looks.

## Cost (x-left `--exclusive`, `--bench=battle --devsave=7 --battle=6,0,0`, Remastered, A B A B)

mean/p95/p99 in ms:

| run | main work − waits | render thread | GPU frame |
|---|---|---|---|
| base 1 | 3.213/3.938/4.385 | 0.886/1.191/1.356 | 2.400/3.368/3.384 |
| fix 1 | 3.211/3.965/4.410 | 0.904/1.212/1.387 | 2.417/3.378/3.405 |
| base 2 | 3.198/3.971/4.379 | 0.879/1.175/1.241 | 2.393/3.368/3.385 |
| fix 2 | 3.246/4.010/4.432 | 0.905/1.206/1.273 | 2.437/3.373/3.389 |

GPU is +0.03 ms mean, under the +0.1 ms budget. No two-pass transparency was added. GPU others 0.5% average and
1.3% at most (gnome-shell). Frame gap 3.47 base / 3.50 fix, shown only beside the work numbers.

## Checks

`tools/unity.sh check` → FFXU compile ok (after the ffxu-dev merge). `tools/unity.sh test EditMode
"ClassicMaterial|StandIn|Retarget|Character|Shadow|Outline|ClassicWorld|Backface|ClassicMaterialCull|StandInWinding|EnemyEditor|ModelDetail"`
→ 167 total, 164 passed, 0 failed, 3 skipped (pre-existing ignores). Before the merge: 139/139.

## Left behind / notes

- The battle pictures can't show the flan large. The close-up tool fills that gap, and the owner can check in a
  build with any flan battle (Besaid `--devsave=7 --battle=6,0,0`).
- Run folders removed on x-left and x-boss. The 632 MB import and the extra players were deleted.
