ready 64864651

# B143 faceted-models

**Cause.** The meshes were fine; Remastered SSAO was drawing the facets. B124 (landed 2026-12-07 06:05, the owner reported at 15:48) made SSAO the default with `Source: Depth`, which rebuilds normals from depth: one flat normal per triangle. Stored normals are smooth: only 2-3% of vertices are more than 20° off the welded smooth normal. NormalSmoother, the c10x swap, skinning and the drape all keep that. AO off: smooth. Shadows off with AO on: still faceted. Classic is unaffected.

**Fix.**
- `PC_Renderer.asset`: SSAO `Source: DepthNormals` (reads mesh normals).
- New `DepthNormalsPrepassPass`: GPU flora and grass draw into URP's prepass, so they stay in the normals and in the camera depth the water reads.
- `--ssao-source=depth|depthnormals` for before/after runs, plus two EditMode tests.

**Per-mesh measure** (`tools/facet_census.py`: share of corners whose SSAO normal is more than 20° off smooth), before → after, all 21 models affected: c001 51→2, c002 44→3, c003 43→2, c004 47→4, c005 40→3, c006 33→1, c007 50→4, c008 42→6, c101-c108 27-46→1-9, n081/n172/n216/n257/n334 54-62→2-12. Full table: `census-models.txt`.

Face close-ups (devsave 105), AO-term edge energy before → after: c001 314→137, c002 69→65, c005 82→63, c006 68→60, c007 108→90.

**Pictures** (`pictures/`, before left, after right):
- `sheet-hdoff.png`: Remastered, High-detail off
- `sheet-hdon.png`: High-detail on (c10x)
- `sheet-battle.png`: Yuna, Lulu, Kimahri
- `sheet-classic.png`: Classic, unchanged

In the Kilika woods SSAO (s15) self-test, flora and grass are still occluded, matching B124.

**Cost** (x-left `--exclusive`, 1861×1024 Vulkan, SSAO on minus off; p95/p99 in `cost-*-player.log`):

| | Depth (before) | DepthNormals + prepass |
|---|---|---|
| GPU klyt00 / bsil00 | +0.12 / +0.13 ms | +0.22 / +0.23 ms |
| render thread | +0.07 / +0.06 ms | +0.14 / +0.13 ms |
| main work | flat | flat |

GPU p99 for klyt00 with SSAO on: 4.80 → 4.95 ms. `GPU during the run:` others 0.6% average, 1.8% max; busy 54%. Load time unchanged.

**Files.** `PC_Renderer.asset`, `AmbientOcclusionSettings.cs` (cost note), `DepthNormalsPrepassPass.cs`, `FloraBatch.cs`, `FoliageGrass.cs`, `SsaoSelfTest.cs`, `ModelDetailSelfTest.cs`, `AmbientOcclusionTests.cs`.

**Tests.**
- `unity.sh check` ok; build 0 errors.
- `test EditMode "AmbientOcclusionTests|ModelDetail|Foliage|Flora"`: 74/74.
- SSAO and five model-detail self-tests PASS, log-scan clean.
- No sweep: the change is Remastered-only.

**Lua.** Nothing exposed: a render-pipeline asset and passes aren't Lua-able.

**Leftovers** in `.scratch/faceted-models/`: `pictures/` (game frames, never commit), `tools/`, logs. The GLB cache and box run folders are deleted.
