review faceted-models: land
17a9783e

# Review: B143 faceted-models

Merged `ffxu-dev` (`424d9888`) cleanly before reviewing (`17a9783e`; code at `64864651`). No blocking or functional bugs found; no code commits needed.

## Findings

- **Shaders & depth consumers (clean):** All 17 opaque/alpha-tested FFXU shaders (`Classic*`, `FfxuRoomFloor`, `FoliageMap`, `FoliageGrass`, `FloraMossMap`, `FloraPathMap`, 6 GPU `Flora*`) implement `DepthNormals` with `_GBUFFER_NORMALS_OCT` and `FfxuEncodeDepthNormal`. GPU probes matched `camDepth == camNorm == actDepth` to the pixel across Besaid (`bsil00` 9193/9216), Kilika Woods (`klyt00` 8642/9216), Besaid Temple (`bsyt00` 9216/9216), Battle (`cdsp00_a` 9216/9216), R13 2D rooms (`kami01`/`ptkl14` 9216/9216), and MSAA 4× (`bsil00`/`klyt00`). Water clarity/reflections, ground shadows, footprints, and R13 floors all read full opaque depth.
- **Flora/grass prepass & live switching (clean):** `DepthNormalsPrepassPass` runs at `AfterRenderingPrePasses` only when `AmbientOcclusionRuntime.Active` is true (zero cost in Classic, SSAO Off, or foliage Off), reuses the exact opaque `Material`/`MaterialPropertyBlock`/vertex shaders (wind sway and distance fade match, including future B141 changes), allocates nothing per frame, and does not draw into offscreen cameras. F7 look switch and live toggles work cleanly.
- **Owner's case (verified):** Devsave 52 (`kami04`) Tidus close-ups show clear diagonal cheek/nose facets with `--ssao-source=depth` and completely smooth shading with `DepthNormals` for both High-detail Off (`c001`) and On (`c101`).
- **Prepass cost:** Independent x-left `--exclusive` run (`s15_klyt00`, 1861×1024 Vulkan, 4649 frames) measured SSAO on minus off: main work 2.626→2.661 ms (+0.035 ms, p99 3.555→3.723), render thread 1.133→1.290 ms (+0.157 ms, p99 1.568→1.894), GPU 2.874→3.129 ms (+0.255 ms, p99 3.263→4.961); `GPU during the run:` others 0.4–0.5% during measurement (overall 2.2% avg / 52.9% max at exit; CPU 19% avg / 28% max). URP's `ScreenSpaceAmbientOcclusionPass.Setup` already skips when `Intensity <= 0`, and FFXU has only an On/Off toggle (0 ms when Off/Classic).

## Checks

- `tools/unity.sh check`: `FFXU compile ok`, 0 errors.
- `tools/unity.sh test EditMode "AmbientOcclusion|ModelDetail|Foliage|Flora|Water"`: 130/130 PASS (`RealDataIsolation` clean).
- x-boss hidden self-tests (all PASS, log-scan clean): `--selftest-ssao` (`s7,s15,w42,b7`, MSAA 4× `s7,s15`, R13 `w263,w152`), `--selftest-model-detail` (`--md-verify-live` + devsave 52 `kami04`), `--selftest-rooms-3d` (`263,152`).
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, exact map/update matches (mean RGB 9.322 / 6.896 / 6.667).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Follow-ups (optional)

1. Cache `Material.FindPass("DepthNormals")` per material in `FloraBatch` / `FoliageGrass` instead of per draw call, and set `requiresIntermediateTexture = true` defensively on `DepthNormalsPrepassPass`.
2. If prepass cost ever matters on slower GPUs, consider skipping tiny `FloraDetail` items or shortening `FoliageGrass` prepass distance (keeping underwater flora for water depth).
3. Pre-existing B124 note: `ClassicProjectedLayer` `DepthNormals` does not clip `_ZWrite < 0.5` planes (no issue seen on `kami01`/`ptkl14`).
