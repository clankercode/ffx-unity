ready 2e7c06e5

# B165 shadows-outlines: report

Branch `lane/shadows-outlines`, merged with ffxu-dev at 169eac4a (merge 2e7c06e5). Lane commits:
- d6d5d157: SSAO normal keeps a silhouette's side (halos).
- c8f5dcc9: flat cards never cast real-time shadows.
- 079257e5: a card must also be a low-detail sheet.
- 3020d683: Shadows README.

## Case 1: ptkl18 character shadows (Tidus, the woman's feet)

The cause was B149's (room-shadows, d1dcd06b), and B149 fixed it. That lane landed after the report on build 090.
On this branch, each actor at ptkl18 casts one soft shadow from the room's key light. There is no second source, and
nothing is clipped at the walk-mesh edge. No change here.
Pictures: `shots-xl/ptkl18a-rem.png`, `ptkl18a-cla.png`, `ptkl18ba-rem.png` (owner save, both looks).

## Case 2: objects that shouldn't cast (lchb13 door)

**Cause.** Every prop-sized map part cast a real-time shadow, including flat sheets: door leaves, posters, banners,
flags, signs, rugs and floor decals. The painting already shades those. A sheet with no depth throws a long hard
blade of shadow, as at lchb13 with the low sun.

**Rule** (`ShadowSettings.IsCardMesh`, used in `ShadowView.ApplyMapCasters`; data only, no room list). A map part is a
card, and does not cast, when all of these hold:
- It is flat by its own placed axes: thinnest side ≤ 2 units and ≤ 0.1 of its longest.
- It is a sheet: at least 70% of its triangle area faces along the thin axis (`SheetShare`, `CardSheetShare`).
- It is low-detail: at most 1 triangle per unit² of face (`CardDensity`).

An unreadable mesh is judged by its bounds alone. The second and third tests keep gates of bars, ships' wheels and
carved reliefs casting: they are as thin as a door but are not plain sheets. Moving objects and characters are never
cards.

The ShadowView log line now reads "N map props cast, M map parts too big to cast, K flat cards".
`--shadows-keep-cards` (dev builds only) puts cards back, for before pictures.

**Census** (every 3D field map's exported parts, 224 maps; `census/cardstats.txt`, `census/sheet.txt`):
- 2,401 prop casters in all.
- 506 are flat by shape alone.
- 384 are turned off by the full rule, in 82 maps.
- The sheet and detail tests give back 122 parts. Among them are bvyt10's gate, slik03's wheel and swin03's and
  swin09's reliefs, which cast again.

**lchb13 before/after.** `shots-xb/lchb13q-cards.png` (keep-cards) vs `shots-xb/lchb13q-rem.png` (rule): the door's
blade across the floor is gone (5,696 pixels brighter where the blade was); characters keep their shadows.
Also `lchb13a-cards.png`, `lchb13a-rem.png`, `lchb13a-nosh.png`.

**Rooms where casting stays right.** These are devsave 7 room warps, keep-cards vs rule. Pictures are in
`zero/keep/` vs `zero/rule/`; the counts are from the live ShadowView line in `warp-keep.log` vs `warp-rule.log`:

| room | map | keep-cards | rule | what that means |
|---|---|---|---|---|
| slik03 | m154 | 1 cast | 1 cast | the ship's wheel keeps casting (pictured) |
| bvyt10 | – | 4 cast | 4 cast | the gate of bars keeps casting |
| dome05 | – | 4 cast | 3 cast + 1 card | only a one-triangle card drops |
| kino02 | m119 | 2 cast | 0 cast + 2 cards | both were flat cards; the big scenery and characters keep theirs (pictured) |
| lchb03 | m87 | 0 cast | 0 cast | unchanged (pictured) |

**The 12 maps left with no map caster, and why that's right:**
- ikai08: one 8-triangle card; the rest is too big to cast. Real 3D room, pictured: `zero/zero2/matrix-s7-01-m213.png`.
- kami02: a single painted-room part, a 146-triangle sheet.
- kino02: 2 cards; the rest is too big. Pictured: `zero/rule/matrix-s7-04-m119.png`.
- lchb03: one 2-triangle card. Pictured: `zero/rule/matrix-s7-01-m87.png`.
- lchb04: one 1-triangle card. Pictured: `zero/zero2/matrix-s7-02-m88.png`.
- mtgz06: one 6-triangle card. Pictured: `zero/zero2/matrix-s7-03-m272.png`.
- sins06: 2 cards. No picture: the warp stalls at the scene start (control never returned).
- slik04, slik07, swin04, swin07: one 0.5×8×19 door-like sheet each, 66-74 triangles.
- slik11: one 2-triangle card; the rest is too big. Pictured: `zero/zero2/matrix-s7-05-m282.png`.

All the pictured rooms look right: characters keep their shadows, and nothing that should cast has lost its shadow.
Live, in the devsave-7 warp state (`warp-zero2.log`), ikai08, lchb04, mtgz06, sins06 and slik11 log "0 map props
cast, 0 flat cards". Their one census card isn't drawn in that state, so the rule changes nothing there.

## Case 3: line-art halos (swin02 Yuna's armpit, lchb07 Guado and Wakka's shoulders)

**Cause: SSAO, from the depth-normal pass.** `FfxuEncodeDepthNormal` (ClassicSurface.hlsl) turned any normal that
leaned away from the camera round (`dot(n, view) < 0 → -n`). That rule was meant for the backs of double-sided
sheets. But a smooth normal on a character's silhouette also leans away from the view on the seen side. Turning it
round pointed it into the body, so SSAO read a crease there and drew a dark line round every character. It is
worst against far or sky backgrounds.

**Fix (d6d5d157).** The triangle's own plane now comes from the derivatives, turned to the camera. A normal is turned
round only when it is on the far side of that plane (the back of a sheet). A silhouette normal that still leans away
is laid into the view plane (facing ≥ 0.05). The fix is general: every character in every room, and in both rooms
reported. Test: `SilhouetteNormalIsNotTurnedIntoTheBody`.

Ruled out at lchb07, with the owner's save and one variant each (`run-lchb07-{rem,noao,nosh,noaa,cla}.log`):
- The halo goes with SSAO off.
- It stays with shadows off and with AA off, so it isn't shadow-map edges, MSAA or SMAA.
- No outline or rim pass draws in the field: B85 and B87 are battle only.

Pictures (owner saves, after): `shots-xl/lchb07a-rem.png` vs `lchb07a-noao.png`, and `shots-xl/swin02a-rem.png` vs
`swin02a-noao.png`. With SSAO on they now match SSAO off round the characters. Owner's crops before:
`owner/lchb07-guado.png`, `owner/lchb07-wakka.png`, `owner/swin02-armpit.png`.

## Case 4: faceted shading

**kami04 and ptkl18 (090, Remastered).** Fixed by B143 (faceted-models, 17c284ec, SSAO reads mesh normals), which
is in 091 and later but not in 090, where these were reported. On this branch kami04's Tidus is smooth in every look:
`md/k04-{cla,rem,remnoao}-c001-{face,body}.png`, plus the room pictures `shots-xl/kami04a-{cla,rem,noao}.png`.
ptkl18's NPCs are smooth too (`shots-xl/ptkl18a-*`).

**lchb08 (091, Classic): the blitzball cutscene and Wakka in the sphere pool.** Not reproduced. What I found:
- Classic lights characters per pixel from the mesh's own smooth normals.
- SSAO is off in Classic, and `FFXU_SHADOWS` is never on in Classic.
- The derivative normal in `FfxuEncodeDepthNormal` only feeds SSAO.
- The underwater look (`UnderwaterLook.shader`, derivative normals) is Off under Classic (`UnderwaterRuntime`).

So no FFXU pass gives a Classic character flat normals. If the pool scene is faceted, it is in that scene's models or
their normals (a cutscene-only model, or the pool's own character shader).

Routes tried to reach the pool cutscene (about 15 minutes, as asked):
- The owner's saves:
  - `_1930_lchb08`: the scene had passed; field pictures `crops/lchb08a-{cla,rem}-wakka.png` show Wakka smooth.
  - `_1943_lchb08`: loads into lchb04.
- `--selftest-model-detail --md-jump=121,0` from `_1943_lchb08`: the jump reaches lchb08 (10 characters) and the
  scene plays (lchb08 → lchb04 → lchb08). But the self-test waits for player control, so it timed out with no picture.
- The B66 room warp (`--selftest-room-warp --room-warp-list=121,124 --look=classic`, devsave 7): it reaches map 121
  and map 124 (the lchb08 pool, 14 and 12 actors). Both stall with "leader did not regain control (event holding
  control)". The scene runs, but the warp takes no picture without control.
- The B44 debug launcher's story skip: it covers only the six Cloisters of Trials, so it has no Luca route.

Follow-up: a "picture at update N" option for a held cutscene would close this. `--look-shot` and `--hold-shot` also
wait for control. With one, compare Wakka's face in the pool against the game.

## Cost (x-left, exclusive, 1861×1024)

These are the main thread's work minus waits, the render thread and the GPU, mean / p95 / p99 in ms, over two
off/on pairs.

**Halo fix (depth-normal pass, SSAO on, devsave 7, bsil00):**

| run | SSAO | main work | render | GPU |
|---|---|---|---|---|
| 094 before | on_1 | 3.824 / 5.872 / 7.654 | 1.386 / 2.179 / 3.144 | 3.518 / 4.801 / 4.816 |
| 094 before | on_2 | 3.832 / 7.225 / 9.416 | 1.418 / 2.702 / 3.960 | 3.458 / 4.804 / 4.815 |
| after | on_1 | 3.419 / 4.733 / 5.785 | 1.247 / 1.761 / 2.285 | 3.098 / 4.811 / 4.852 |
| after | on_2 | 2.827 / 3.610 / 4.280 | 1.147 / 1.570 / 1.811 | 2.648 / 4.073 / 4.772 |

GPU p95 and p99 are the same within noise; the mean is lower after. The 094 run had noisier main work (its off_2
main mean was 4.445 vs 3.257 after), so the halo fix is cost-neutral within noise. It adds two derivatives and a
cross product per depth-normal pixel.

**Card rule (lchb13, devsave 7 warp to map 72, SSAO and shadows on):**
lchb13 has 8 map props casting with keep-cards, and 5 casting plus 3 flat cards under the rule.

| run | pass | main work | render | GPU |
|---|---|---|---|---|
| keep-cards | off_1 | 1.928 / 2.522 / 2.724 | 0.804 / 1.063 / 1.217 | 2.753 / 2.997 / 3.003 |
| keep-cards | on_1 | 1.904 / 2.511 / 2.778 | 0.959 / 1.298 / 1.474 | 3.028 / 4.757 / 4.874 |
| keep-cards | off_2 | 1.866 / 2.431 / 2.754 | 0.787 / 1.042 / 1.220 | 2.730 / 2.996 / 3.003 |
| keep-cards | on_2 | 1.998 / 2.714 / 2.885 | 0.957 / 1.316 / 1.469 | 3.037 / 4.766 / 4.876 |
| rule | off_1 | 1.848 / 2.395 / 2.637 | 0.771 / 1.032 / 1.177 | 2.714 / 2.995 / 3.004 |
| rule | on_1 | 1.942 / 2.648 / 2.818 | 0.932 / 1.293 / 1.439 | 3.054 / 4.771 / 4.870 |
| rule | off_2 | 1.973 / 2.593 / 2.747 | 0.806 / 1.056 / 1.203 | 2.763 / 2.995 / 3.001 |
| rule | on_2 | 1.978 / 2.726 / 2.949 | 0.931 / 1.255 / 1.426 | 3.060 / 4.766 / 4.873 |

Every figure is the same within noise. Three thin cards in a small room are a few shadow-map triangles: the change is
in the picture, not the cost. Both runs were exclusive, with other GPU use at most 1.7%.

The rule runs once per room load (it reads each map part's triangles). It turns casters off, so shadow-map work can
only go down.

## Files

- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Shadows/ShadowSettings.cs`: the card rule (`IsCardMesh`, `IsFlatCard`,
  `SheetShare`, `ThinAxis`, `CardSheetShare`, `CardDensity`, `KeepCards`).
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Shadows/ShadowView.cs`: cards off in `ApplyMapCasters`; the log line.
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Shadows/README.md`: the rule and the census.
- `unity/FFXUnity/Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl`: the depth-normal fix.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/ShadowRuleTests.cs`: 4 new tests.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/AmbientOcclusionTests.cs`: 1 new test.

## Tests

- `tools/unity.sh check`: FFXU compile ok (before the merge, and again after it: FFXU compile ok).
- `tools/unity.sh test EditMode "Shadow|Rooms3D|AmbientOcclusion|GroundShadow|ModelDetail"`: 97/97 before the merge;
  after it: 97/97 (0 failed, 0 skipped).
- Sweep 7 15 27 (x-left): 3/3 PASS, 3 exact map/update matches, median / worst mean RGB difference 6.898 / 9.280.
- `--selftest-rooms-3d --rooms-3d-maps=263,152,159,148,257` (devsave 7): PASS, 5 rooms rebuilt and compared.
- `--selftest-ssao --ssao-cost`: PASS in every cost run.

## Owner check

> **Shadows and outlines (B165).**
> (1) Stadium corridor (lchb13) in Remastered: the door no longer throws a long hard shadow across the floor.
> Characters and solid props still cast.
> (2) S.S. Winno deck at night (swin02) and the stadium (lchb07): no dark "line-art" outline round Yuna's arm, the
> Guado or Wakka's shoulders.
> (3) Kilika house (ptkl18) and kami04: characters' shading is smooth, and each character has one shadow at its feet.
> (4) The blitzball sphere-pool cutscene in Classic (lchb08): is Wakka's face still faceted? If so, please send a
> save from just before the scene; I couldn't reach that moment with a picture.

## Follow-ups

- lchb08 Classic pool cutscene: not reproduced (routes above). It needs a "picture at update N" capture for held
  cutscenes, or an owner save from just before the scene.
- sins06 has no picture: its warp stalls at the scene start. It has 2 cards and no other prop casters, so the census
  answers it.

## Clean-up

- x-left and x-boss run folders removed (`xleft.sh clean --all` on both).
- Owner save copies deleted from `/data/shared/ffxu-runs/shadows-outlines/saves/`.
