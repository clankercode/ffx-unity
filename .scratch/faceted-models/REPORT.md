ready 64864651

# B143 faceted-models

**Cause.** The meshes were fine; Remastered SSAO was drawing the facets. B124 (landed 06:05 on 12-07; owner report 15:48) made SSAO the default with `Source: Depth`, which rebuilds normals from depth: one flat normal per triangle. Stored normals are smooth: only 2-3% of vertices are more than 20° off the welded smooth normal. Smoothing, the c10x swap, skinning and drape keep that. AO off is smooth; shadows off with AO on is still faceted.

**Fix.**
- `PC_Renderer.asset`: SSAO `Source: DepthNormals` (reads mesh normals).
- New `DepthNormalsPrepassPass`: GPU flora and grass draw into URP's prepass, so they stay in the normals and in the camera depth the water reads.
- `--ssao-source` override for before/after; two EditMode tests.

**Per-mesh measure** (`tools/facet_census.py`: share of corners whose SSAO normal is more than 20° off smooth), before → after, all 21 models affected: c001 51→2, c002 44→3, c003 43→2, c004 47→4, c005 40→3, c006 33→1, c007 50→4, c008 42→6, c101-c108 27-46→1-9, n081/n172/n216/n257/n334 54-62→2-12.

Face AO-term edge energy (devsave 105): c001 314→137, c002 69→65, c005 82→63, c006 68→60, c007 108→90.

**Faces: Remastered vs Classic** (owner detail). One character shader for both looks (interpolated normals, no tangents or normal maps). With shadows and AO off, Remastered faces differ from Classic by 0.3/255. The Remastered-only terms are the key-light shadow and SSAO; amplified ×8, the shadow follows hair and soft gradients, not triangles (`shadow-term-*.png`, `tidus-terms.png`). So the triangles were SSAO's alone, on every face and with High-detail on or off (`sheet-classic-vs-remastered.png`).

**Pictures** (`pictures/`, before left, after right): `sheet-hdoff.png`, `sheet-hdon.png` (c10x), `sheet-battle.png` (Yuna, Lulu, Kimahri), `sheet-classic.png` (unchanged).

Kilika woods (s15): flora and grass still occluded.

**Cost** (x-left `--exclusive`, 1861×1024 Vulkan, SSAO on minus off; p95/p99 in `cost-*-player.log`):

| | Depth (before) | DepthNormals + prepass |
|---|---|---|
| GPU klyt00 / bsil00 | +0.12 / +0.13 ms | +0.22 / +0.23 ms |
| render thread | +0.07 / +0.06 ms | +0.14 / +0.13 ms |
| main work | flat | flat |

GPU p99 klyt00: 4.80 → 4.95 ms. `GPU during the run:` others 0.6% avg, 1.8% max. Load time unchanged.

**Files.** `PC_Renderer.asset`, `AmbientOcclusionSettings.cs` (cost note), `DepthNormalsPrepassPass.cs`, `FloraBatch.cs`, `FoliageGrass.cs`, `SsaoSelfTest.cs`, `ModelDetailSelfTest.cs`, `AmbientOcclusionTests.cs`.

**Tests.** `unity.sh check` ok, build 0 errors; `test EditMode "AmbientOcclusionTests|ModelDetail|Foliage|Flora"` 74/74; SSAO and 17 model-detail self-tests PASS, log-scan clean. No sweep: the change is Remastered-only.

**Lua.** Nothing exposed (render pipeline, not Lua-able).

**Leftovers** (`.scratch/faceted-models/`): `pictures/` (game frames, never commit), `tools/`, logs. GLB cache and box folders deleted.
