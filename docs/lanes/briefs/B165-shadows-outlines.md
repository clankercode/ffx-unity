# B165 shadows-outlines: character shadows, objects that shouldn't cast, line-art halos, faceted shading

Owner bug reports (2026-12-08, builds 090/091), read-only copies with the owner's picture, snapshot and save under
`/data/projects/ffx-unity/.scratch/owner-2026-12-08/reports/` (part of "Shadows and outlines" and "Polygonal NPCs"
in `docs/lanes/BACKLOG.md` › "Owner bug reports 2026-12-08"):
- `2026-12-08_1729_ptkl18` (Kilika house, a rebuilt 2D room, build 090, Remastered): "tidus's shadow incorrect.
  shadow bug at female npc's feet".
- `2026-12-08_1916_lchb13` (stadium corridor, build 091, Remastered): "Some objects like the door in this case
  shouldn't cast a shadow. not that big a deal but we probably need a way to identify classes of objects that
  shouldn't cast a shadow." The picture shows a long hard shadow across the floor from the door/wall on the left.
- `2026-12-08_1858_swin02` (S.S. Winno deck at night, build 091, Remastered): "there are artifacts around some of
  the characters sometimes that look like lineart or something. not sure if that's intentional but it sometimes
  isn't great, like around yuna's right arm pit here."
- `2026-12-08_1928_lchb07` (stadium, build 091, Remastered): "see the guado on RHS for the shader/shadows issue that
  looks like lineart. also a little bit around wakka's shoulders."
- Faceted shading: `2026-12-08_1728_ptkl18` (090, Remastered): "polygons/shading even here on normal NPCs is an
  issue. Need normal smoothing?"; `_1715_kami04` (090): "polygons visible. unsmooth shading"; `_1930_lchb08` (091,
  Classic): "got some very polygonal looking npcs in blitzball cutscene with wakka."; `_1943_lchb08` (091, Classic):
  "classic look here, heavily polygonal" (Wakka's face in the sphere pool shows hard triangle facets).

## What is known

- B149 `room-shadows` (landed d1dcd06b, after these reports) fixed six fault classes in the 78 rebuilt 2D rooms:
  clipped shadows at walk-mesh edges, the floor pulled ahead of boots, SSAO grime from flat cards (SSAO is now off in
  rebuilt rooms), long shadows from low fill lights (clamped 58°-72°), blob spray, prop-only rooms. Its review found
  no stray shadow at ptkl18 after the fix. Read `.scratch/landed/room-shadows/REPORT.md` and `REVIEW.md` first;
  don't redo its work.
- B143 `faceted-models` (landed 17c284ec, in 091) made SSAO read mesh normals. Two of the faceted reports are from
  091 and in Classic, so SSAO is not the whole story there. `ClassicSurface.hlsl:121` falls back to a derivative
  (flat, per-triangle) normal when a mesh has no normal; check whether game models arrive without normals (or with
  per-face normals) in some paths, e.g. NPC/crowd models, the blitzball pool, the underwater look
  (`Look/Underwater/Resources/UnderwaterLook.shader` also uses derivatives).
- Shadow code: R7 `Look/Shadows/`, B114 char-shadows (`CharShadowCensusTest`), B57 blob shadows
  (`Look/GroundShadows/`), `Rooms3D/RebuiltRoom.cs`. Outlines: B85/B87 battle target and portrait outlines are
  battle-only; check whether any outline, rim or edge pass draws in the field. SSAO: `Look/AmbientOcclusion/`.

## Do (fix the class, not each report)

1. **Character shadows at ptkl18.** On 093+ (or ffxu-dev), load the owner's save and look: Tidus's shadow and the
   shadow at the woman's feet. If either is still wrong, find the cause (two shadow sources, a wrong light direction,
   a caster's bounds, a receiver plane) and fix it for every room where it can happen. If B149 fixed it, say so with a
   picture.
2. **Objects that shouldn't cast.** Make a rule for which scenery casts real-time shadows: doors, walls, thin flat
   panels, things the painting or the game already shades. Decide it from data the game has (the model's kind,
   whether it is a door or gate worker, its size and shape, whether it's part of the room's mesh or a moving object),
   not a list of rooms. Show lchb13 before/after and a census: how many rooms' casters the rule turns off, with three
   rooms pictured where casting stays right.
3. **Line-art halos.** At swin02 and lchb07, find what draws the dark lines around characters: SSAO (depth edges,
   radius, a missing depth-normal for hair, cloth or the Guado), a shadow-map edge, an outline/rim pass, MSAA or
   SMAA on depth edges, or the upscaler. Fix the cause, in both rooms and in general (characters over far or sky
   backgrounds), at a cost near today's.
4. **Faceted shading.** Check the four faceted reports on 093+ in both looks. Find where game models get flat
   normals (missing normals, a derivative fallback, per-face normals in the import, a lighting term that uses the
   geometric normal) and give them smooth shading where the game has it. Classic must match the game's own shading:
   compare with the game where you can, and say what the game does.

## Saves

Copy the owner's saves you need into your run folder for `--loadpack=`. The originals are read-only: never write or
commit them, and delete your copies when done. ptkl18: `2026-12-08_1729_ptkl18/last-save/ffx_001` (also
`quick-save`) and `_1728_ptkl18/last-save/ffx_000`. lchb13: `_1916_lchb13/last-save/ffx_133`. swin02:
`_1858_swin02/last-save/ffx_124`. lchb07: `_1928_lchb07/last-save/ffx_150`. kami04: `_1715_kami04/last-save/ffx_000`.
lchb08: `_1907_lchb08/last-save/ffx_131`, `_1930_lchb08/last-save/ffx_151`, `_1943_lchb08/last-save/ffx_175`.
Use developer saves for the rest.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Shadow|Rooms3D|AmbientOcclusion|GroundShadow|ModelDetail"`
  plus your new tests: the caster rule, the halo fix, the normal path.
- Live (x-left for pictures and GPU cost): before/after pictures per case under `.scratch/shadows-outlines/` (never in
  git), both looks where it matters. Cost (GPU and main-thread work, mean and p95) before/after in one room per
  changed pass. `tools/xleft.sh sweep 7 15 27` exact; `--selftest-rooms-3d` still PASS.

## When done

`.scratch/shadows-outlines/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): each case's cause and fix, or
"the game does this too". Also the census, pictures, cost, files changed, tests run, and the owner-check text.
