review shadows-outlines: land with follow-ups
4a856bcc

# B165 shadows-outlines: review (Opus high)

Reviewed `lane/shadows-outlines` at ready 2e7c06e5 / report 8ec72269, then merged ffxu-dev (B160 landed, 3030c591)
as 0f714a27. Native was rebuilt and installed (merge touched `native/`) before the player build.

## Findings and fixes

1. **Bug (fixed, 832d438d): the GPU grass's SSAO normal was turned upside down on half the blades.**
   `ClassicSurface.hlsl:128` (`FfxuEncodeDepthNormal`). The lane turned a normal round whenever it lay behind the
   drawn triangle's plane (`dot(n, gn) < 0`). `FoliageGrass.shader:109` passes a fixed hint normal `(0, 1, 0)`. On a
   blade leaning towards the camera, the blade's plane (turned to the camera) points slightly down, so "up" was turned
   to "down", and SSAO read those blades as facing the ground. Fix: turn only when the normal is behind the triangle
   **and** faces away from the camera (the back of a sheet). Silhouette normals (the halo fix) are in front of their
   triangle, so they are still never turned; Cull Off sheet backs still are. Test: `SilhouetteNormalIsNotTurnedIntoTheBody`
   now requires both conditions. Flora shaders pass a zero normal (they use `gn`), so this didn't affect them.
2. **Risk (fixed, 4a856bcc): an unreadable mesh was judged a card by bounds alone.** `ShadowSettings.cs:288`. Every
   thin prop would then have lost its shadow, including the gates, wheels and reliefs the sheet and detail tests exist
   to keep. Today this changes nothing live: glTFast builds map meshes readable and calls `UploadMeshData` only
   under `GLTFAST_KEEP_MESH_DATA`, which isn't defined. Readability is runtime state, the same under Mono and IL2CPP.
   Now an unreadable mesh is never a card: it casts, as before B165. Test: a sealed gate (`UploadMeshData(true)`) in
   `CardMeshTestReadsTheMeshTriangles`. README updated.

Checked, no change needed:
- **Thin axis.** `OrientedSize` scales the mesh's own box by the column lengths of `localToWorld`. That is right for
  rotation and uniform or per-axis scale, and a negative scale drops out (magnitudes). `SheetShare` uses the same
  per-axis scale.
- **Cost.** It runs only when `MapParts` changes reference (once per room; `WarmRoom` once per switchable room),
  with static reused lists: no per-frame work or allocation. Not measured with the alloc counter; this is from the code.
- **Classic.** `ApplyMapCasters` turns every map caster off when `LiveLook.ClassicOnly`. Classic has no real-time
  map shadows, and the lchb13q/swin02 Classic pictures show none.
- **Halo fix edge cases.**
  - No NaN: `gn` falls back to `viewDir`, and `n` falls back to `gn`. The final `normalize` can't take zero, because
    the worst case `n = -viewDir` gives `0.05·viewDir`.
  - 2D rooms (`FFX_LAYER`) keep B124's camera-facing normal.
  - The pass is the depth-normals prepass, which no AA path changes.
  - The `ddx`/`ddy` sign difference between GL and Vulkan cancels, because `gn` is turned to the camera.
  - `FFX_PROJECTEDLAYER` takes the general branch, as it did before the lane.
- **Tests.** The 4 shadow-rule tests call the real `IsFlatCard`, `SheetShare`, `ThinAxis` and `IsCardMesh` on real
  `Mesh` objects. The SSAO test is a source-pattern test of the shader, which is weaker but is the project's pattern.
- **Report accuracy.** The "swin02" pictures (`shots-xl/swin02a-*`) are lchb02 (Luca dock, Wakka against the sky):
  the owner's swin02 last-save has moved on to lchb02. The lchb02 pair is still a valid halo check. I added real
  swin02 pictures via room warp (below).

## Checks (after fixes, at 4a856bcc on the merge)

- `tools/unity.sh check`: FFXU compile ok, before (2e7c06e5), after the grass fix, and after the merge + native.
- `tools/unity.sh test EditMode "Shadow|Rooms3D|AmbientOcclusion|GroundShadow|ModelDetail"`: 97/97 before; 97/97
  after the grass fix; 97/97 at 4a856bcc (0 failed, 0 skipped), with `CardMeshTestReadsTheMeshTriangles` (the
  unreadable-mesh assert) passing.
- `tools/xleft.sh sweep 7 15 27` (x-left): 3/3 PASS, 3 exact map/update matches, median / worst 6.895 / 9.279.
- `--selftest-rooms-3d --rooms-3d-maps=263,152,159,148,257` (devsave 7): PASS on x-boss, 5 rooms rebuilt and
  compared. On x-left every warp is refused ("game is paused"), as in the lane's own x-left run: environment, not code.
- SSAO cost, bsil00, devsave 7, x-left exclusive, 1861×1024, others ≤1.7% of the GPU:
  - GPU mean: off 2.479 / 2.492, on 2.719 / 2.713 ms.
  - GPU p95: off 3.644 / 3.646, on 3.521 / 3.502 ms.
  - Main-thread work: 2.30-2.32 ms in every segment.
- Pictures (x-boss, `.scratch/shadows-outlines/review/`):
  - **lchb13** (owner quick-save): `shots/lchb13q-{rem,cards,cla}.png`, `lchb13q-pair.png`,
    `lchb13q-left-crop.png`. Log: 5 cast + 3 flat cards vs 8 cast. The two hanging banners stop throwing a copy
    on the wall; the bench and the people keep their shadows.
  - **swin02** (room warp, map 94): `warp/{rem,cards,noao,cla}/`, `swin02-grid.png`. 1 cast + 1 card vs 2 cast.
    The crate keeps its shadow; there is no halo round Tidus, with SSAO on looking the same as off.
  - **lchb02** (owner "swin02" save): `shots/swin02-{rem,noao,cards,cla}.png`. No halo round Wakka against the sky.
  - **bvyt09** (map 198, card census's biggest parts): the log says 5 cast + 1 card vs 6 cast, but there is no
    picture, because the warp stalls at the scene start.

## Follow-ups

- bvyt09 (Via Purifico): picture the one dropped card once a held-cutscene shot exists (the lane's lchb08 follow-up).
- `--selftest-rooms-3d` on x-left: warps are refused as "game paused" there but not on x-boss; worth a look (B105).
- The SSAO shader test is a regex over the source. A render test of `FfxuEncodeDepthNormal` (silhouette, sheet
  back, grass hint) would be stronger.

## Clean-up

- Owner save copies removed from `/data/shared/ffxu-runs/shadows-outlines-review/saves/`.
- Run folders cleaned on both boxes (`xleft.sh clean --all`).
