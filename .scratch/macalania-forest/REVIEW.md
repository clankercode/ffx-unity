land with follow-ups

# B549 macalania-forest: review

Reviewed `git diff 7783c6a60..HEAD` (lane tip 04397b0b1): FloraForest.cs, FloraMacalania.cs, the three FloraForest
shaders, FoliageRuntime.cs and FoliageSelfTest.cs hooks, FloraForestTests.cs, ShadowRuleTests.cs. The look was not
redesigned. I made 3 fix commits, listed below.

## What holds

- **Threads.** ComputeData touches no Unity objects. It uses only value types (Vector3, Matrix4x4, Bounds), Mathf,
  FloraRng and the pure FoliageRules.Weights. Its inputs are the worker's own mesh copies (FoliageMeshCopy) and a
  read-only walk-field closure. Meshes, materials and globals are built only in ApplyData, on the main thread (asset
  step 8). The statics (`Arg`, `Strengths`, `LookArg`) are set once at type init and never written.
- **Leaks.** ApplyData starts with Clear(), which destroys every Mesh and per-copy Material it made. Dispose also
  destroys the two shared materials. DropRoom and the empty-forest path call Clear(), and OnDestroy calls Dispose().
  The battle park keeps the meshes alive by design (as the other flora do). No GraphicsBuffers are used.
- **Null materials and meshes.** A missing or unsupported shader leaves `_plantShader`, `_light` or `_air` null, and
  that part is skipped. On a Null device the constructor returns early, so nothing is drawn. A null source material
  or an empty mesh is skipped. FloraDrawPass.AddMesh also drops null meshes and materials.
- **Classic and `--crystal-look=current` unchanged.**
  - The forest only builds when `look == Forest`. The asked old looks map to themselves in RoomLook, so
    `output.Forest` stays null and `_forest.Clear()` runs.
  - Classic: `_forest` is never made when `LiveLook.ClassicOnly`. An F7 switch to Classic sets `_on` false, so
    QueueDraws is not called. Nothing outside the forest shaders reads the `_Forest*` globals (grep), and Clear()
    zeroes the light count.
  - FloraMacalania's B404 pieces are off for Forest, and the static `Look` maps Forest to Current, as Lake does.
- **Visual only.** No GameObjects, colliders, walk mesh, camera or game-state writes. The walk floor is only
  sampled. The overlay and air shaders write no depth. The plant copies write depth like the game's own plants, and
  have no collider.
- **Per-frame GC.** QueueDraws allocates nothing: CalculateFrustumPlanes into a cached array, a for loop over a
  List, MaterialPropertyBlock.SetVector, and AddMesh into a reused list.
- **IL2CPP and C# 9.** No reflection, dynamic, LINQ in hot paths or default interface members. Local functions,
  tuples, `is` patterns and `??=` are all C# 9-safe.
- **Shader uniform bounds.** `count = min(_ForestLightCount, 32)` matches the C# array size of 32
  (SetGlobalVectorArray, full length every time, so the array size is fixed on first set). The divisions are
  guarded: `L.w` is at least 30 units, and both `max(dist, 1e-3)` and the fog `max(..., .01)` are in place. Pow
  bases are saturated.

## Findings

| # | Where | What | Severity | Status |
|---|---|---|---|---|
| 1 | FloraForestLight.shader:87 | `normalize(i.normal)` unguarded: a zero or cancelled interpolated normal gives NaN, and an additive (`Blend One One`) NaN pixel stays in the frame | medium | fixed 7a74830da |
| 2 | FloraForestLight.shader:146 | returned alpha 1 under `Blend One One`, adding 1 to the frame's alpha on every lit pixel (the air pass already returns 0) | low | fixed 7a74830da |
| 3 | FloraForestPlant.shader:96 | the DepthNormals pass dithered by the near-plane keep only, while the colour pass also thins copies 5 m to 2.5 m from the camera; with SSAO on, the prepass wrote depth and normals for invisible fragments (an AO ghost round a thinned copy) | medium | fixed 0ec5c17f6 |
| 4 | FoliageRuntime.cs:1502 (ForestInputs) | sources always took `Uv0`; a map material with `FFX_UV1` samples its texture by the second set, so its copies (UV0 and UV1 both set from the passed set) and its overlay sampled the wrong texels. It now follows `MatInfos[mi].Uv1`, as the ground and grass extraction do | medium (only for rooms with an `FFX_UV1` plant or ground material) | fixed 742dc6cd0 |
| 5 | FloraForestLight.shader:156 | the overlay is `Cull Off` on every surface, but the game's map materials are mostly `Cull Back`. Where the camera sees the back of a single-sided root or bark mesh (the game draws nothing there), the overlay still adds pool or wood light on it, through ZTest LEqual. A fix needs the cull from the source material: a material per cull mode, since a property block cannot set render state, with mirrored parts handled. That needs a player picture to check | low-medium | follow-up |
| 6 | lane / brief | the brief says "mcyt rooms stay at 0". `IsForestRoom` (one or more crystal-tree mats, or three or more crystal-plant mats, in the Macalania set) was censused on mcfr* and maca00 only. B532's logs show mcyt rooms with 0 to 2 plant parts, so they are probably not the forest, but no mcyt run with this code exists | low | follow-up: census mcyt00/02/05/06/07, expect no `ffx flora forest:` line |
| 7 | FloraForest.cs:982 | `mat.shaderKeywords = src.shaderKeywords`, but FloraForestPlant compiles neither `FFX_UV_MORPH` nor `FFX_COLOUR_MORPH` (FoliageMap does). A plant material using either would draw its copies unmorphed. No forest plant material was seen using them | low | follow-up |
| 8 | FloraForest.cs:995-998 | `Plants` is counted per draw, then overwritten by `data.Placed`. With the plant shader unsupported, the census reports copies that never draw. Cosmetic (log and self-test only) | low | follow-up |
| 9 | FloraForest.cs:706 / 798 | normals go through `MultiplyVector` rather than the inverse transpose, and mirrored parts (negative determinant) are not flipped. This is exact for the map's uniform scale of 10 and only affects the overlay's `facing` term and the copy's shading normal | low | note |
| 10 | FoliageRuntime.cs:3765 | ApplyData builds every forest mesh (up to about 25k overlay tris, 22 mats) in asset step 8, beside the crystal and hero uploads. The lane measured per-frame cost but not that step's spike; the reveal hold covers it | low | note: check `Assets:crystal` in the set-up time log |
| 11 | FloraForestTests.cs | the planning rules are tested well: drop, cover, jut, walk, donors, strengths, determinism, the room choice. The shader test is string matching only. Nothing covers ApplyData, Clear or Dispose (they do nothing on the Null device in EditMode), and nothing covers the Classic or `current` path end to end. Acceptable for a visual lane; the live sweep covers the rest | note | - |

## Checks (local x-boss, per the lead's change: no FFXU_UNITY_HOST)

All at 742dc6cd0 (the three fixes):
- `python3 -I tools/check-test-filter.py "FloraForest|ShadowRule"`: ok. It selects FloraForestTests (18 tests)
  and ShadowRuleTests.
- `tools/unity.sh check`: `FFXU compile ok`. The quick compile was unavailable, so it fell back to the editor.
- `tools/unity.sh test EditMode "FloraForest|ShadowRule"`: 63/63 passed, 0 failed (result XML
  `.scratch/unity-EditMode.R2NicVdo.xml`). This covers the plant and light shaders compiling under Resources.Load.
- `python3 -I tools/check-privacy.py`: clean before each commit.
- No player, build or picture runs (outside a reviewer's scope here). Findings 5 and 6 need one.

## Fix commits

- 7a74830da lane(macalania-forest): review: overlay light never NaN, leaves alpha
- 0ec5c17f6 lane(macalania-forest): review: copy prepass thins as its colour does
- 742dc6cd0 lane(macalania-forest): review: forest sources take the material's UVs

Note for the lead: the implementer's REPORT.md first line still reads `ready SHA_HERE` (a placeholder).
