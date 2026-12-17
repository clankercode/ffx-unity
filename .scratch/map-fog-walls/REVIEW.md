land with follow-ups
reviewed head 48d544a44

# B501 map-fog-walls: independent review (Opus high)

Lane ready 5de6dff40, report 5739cd58f. ffxu-dev 571975581 merged in 41aac8307 with both sides kept. No conflicts.

## Findings

1. **Game frames in git (MUST FIX, fixed).** Commit 6d328c16a ("census-cross evidence: cross PNGs, diag frame,
   verdict side-by-side, logs") added six PNGs under `.scratch/map-fog-walls/pictures/cross/`:
   classic-24-cross, classic-24-leakmask, remastered-24-cross, remastered-24-leakmask, remastered-steep and
   verdict-side. They are untracked in ae88f83d8 and the local files are kept. No other commit added pictures.
   `git ls-files .scratch/map-fog-walls` now lists only text files (md, logs, txt). History still carries the
   PNGs through 6d328c16a, so the lead should purge them from history before landing.
2. **Fragment NDC: correct.** The fog pass takes NDC as `2*(SV_POSITION.xy - _MapViewport.xy)/_MapViewport.zw - 1`
   with no flip of its own. That is NDC in the GPU's own convention, the one the rasterizer used. The y flip lives
   in `GL.GetGPUProjectionMatrix(proj, true)`, which builds `_MapFogClipToPlane = PlaneToClip(gpuVP, y).inverse`.
   Both sides use the same GPU matrix, so they agree on:
   - Vulkan and D3D11/12, where the GPU matrix carries the render-target flip;
   - OpenGL, where it does not.

   The lane's earlier bug was taking NDC from the raw projection in the vertex shader.

   The minimap, full map and Esc still all draw through `MapRenderer.DrawRoom` into offscreen Scene, Aux and Base
   targets. The map never draws the fog into the back buffer, so a back-buffer y convention never applies. Any
   viewport offset is removed by `_MapViewport`. The targets are made with msaa 1. If MSAA were turned on,
   SV_POSITION would still be the pixel centre (no per-sample shading), so the formula would still hold.

   Proof: OpenGL ran live for the first time in this review, with census 0/0 ×4 on omeg00 and sins02. The sins02
   GL still shows the revealed patch under YOU, not mirrored. D3D is checked by reading the code only (Linux-only
   boxes).
3. **Shared formula and source pin.** `MapRenderer.FogGroundNdc` and `FogGroundPoint` are the C# twins used by
   the census and the tests. The shader is held to them by a source-text pin. The lane's pin matched exact text,
   so a harmless edit (spacing, a comment, a line break) would have broken it. It now matches comment- and
   whitespace-stripped code (874d9b1df, `FogShaderNdcFormulaIsTheSharedOneWhateverTheLayout`). It still goes red
   when the formula changes: it asserts both axes of FogGroundNdc's formula on `i.clip`, and that `o.ndc` and
   `noperspective` are gone. The headless contract test is a real red/green on the old code. The round-5
   vertex-NDC shader uses `o.ndc` and lacks the `i.clip` formula, so it fails the pin.

   The pin checks source text, not behaviour. The live census on Vulkan and OpenGL is the behaviour proof.
4. **Discard threshold was a bare `.5` in two places (fixed).** The shader had `fogVis > .5` and the census had
   `groundReveal > .5` with nothing tying them together. Now `MAP_FOG_WALL_CLEAR` (MapCommon.hlsl) and its C# twin
   `MapFog.WallClearVisibility` say why .5: it is the reveal's half-way point. Classic's step sits exactly there
   and Remastered's smoothstep(.02,.90) crosses it once. A test pins the two together (49f3d983e). Both looks were
   checked: walls stand only at the reveal edge. The top layer's `.98` is a different rule (the veil fades out
   over nearly revealed ground) and is left as it is. As the lead asked, the threshold was not loosened for the
   omeg01 sliver.
5. **Instrumentation was on in normal play (fixed).**
   - `FogStatePush` ran in every mask build and scene render, outside the census too: a ring write and a bytes
     hash per draw. It is now gated by `MapRenderer.FogStateRecording`, which only `--map-fog-walls` sets
     (c34a0934b, test `FogStateRingStaysIdleOutsideTheCensus`).
   - Each fog-wall rebuild allocated a `new[]{...}` of bounds and logged "fog volume: geometry extends past the
     grid". It now uses a static `GrowToBounds` helper, and the log fires once per room (1052e9d68).
   - `LiveBaseViewport` and `Targets.BaseViewport` were written but never read, so they were removed.

   The rest of the instrumentation is behind flags: the `-diag` tints are behind `--map-fog-walls ... -diag` /
   FogDiagnose, and the census masks, cross pictures and leak lines are census only. Bench: 0.0 B/frame in every
   phase.
6. **Raw `Application.Quit(1)` (fixed).** Lane commit 706bf2e6e made unknown `--map-` flags quit through a raw
   `Application.Quit(1)` in MapView. That breaks `QuitCodesTests.EveryRuntimeQuitGoesThroughSelfTestExitOutsideTheAllowList`.
   It now goes through `SelfTestExit.Quit(1)` (48d544a44).
7. **Fog look: right.** These were checked in stills of the review head:
   - Cloudy noise over unrevealed ground in both looks.
   - Revealed corridor clear: a dark band under YOU.
   - Walls only at the reveal edge.
   - At the steepest tilt, no slab and no wall over revealed ground.

## Fixes (commits on top of 5de6dff40)

- ae88f83d8 untrack the six census cross pictures (files kept locally)
- 874d9b1df NDC source pin tolerant of layout and comments (red first)
- 49f3d983e wall clear threshold is one named constant shared by shader and census (red first)
- c34a0934b fog state ring records only in the self-test (red first: 9 entries vs 7 expected)
- 1052e9d68 no allocation or log per wall rebuild; dead base viewport removed
- 41aac8307 merge ffxu-dev 571975581
- 48d544a44 unknown `--map-` flag quits through SelfTestExit (QuitCodes test was red on the lane)

## Checks

- `tools/unity.sh check`: FFXU compile ok.
- `check-test-filter --base ffxu-dev`: ok. It selects MapFogTests (40) and MapSelfTestArgsTests (7). Filter in
  `.scratch/map-fog-walls/filter.txt`:
  `MapFog|MapRenderer|MapView|MapSelfTest|Minimap|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
- EditMode runs:
  - MapFog red run: 2 failed, as expected.
  - Green after the fixes: 52 total / 51 passed / 1 skipped (GPU test under -nographics).
  - Full filter before the quit fix: 133 / 131 / 1 failed (QuitCodes, the lane's bug) / 1 skipped.
  - After the fix: `QuitCodes|MapSelfTestArgs` 21/21.
  - Final full-filter run on 48d544a44: **133 total / 132 passed / 0 failed / 1 skipped**, exit 0.
- Build linux64: Succeeded.
- Fog census on the review build (x-left, developer saves 105/108, pitch 24 and 88, both looks), leaks/hidden:

  | Room | Vulkan | OpenGL |
  |---|---|---|
  | omeg00 | 0/0 ×4 | 0/0 ×4 |
  | sins02 | 0/0 ×4 | 0/0 ×4 |
  | omeg01 | 0/0 except classic@88 6/0 (share 1.2e-5, the accepted sliver; verdict prints FAIL because its limit is 0) | not run |

  omeg00 on devsave 105 hit the known map-jump flake (it loads hiku08) once per API; each rerun alone was clean.
- Cost: sins02, devsave 108, RX 5700 XT, Vulkan, mean/p95 ms. "Before" is progress build 241 (ffxu-dev b6fc4c035,
  no fog volume); "after" is the review head.

  1080p, exclusive, fullscreen:

  | Phase | Main, before → after | GPU, before → after |
  |---|---|---|
  | Room map | 2.085/2.823 → 2.166/2.982 | 2.836/4.007 → 2.911/4.281 |
  | Room map, redrawn every frame | 2.251/2.999 → 2.278/2.964 | 2.972/3.913 → 3.002/3.901 |
  | Minimap standing | | 2.885/3.976 → 2.947/3.977 |
  | Baseline (held, no map) | 1.903 → 1.978 | 2.487 → 2.526 |

  The map's own main-thread work was 0.234 → 0.241 ms (room map) and 0.389 → 0.401 ms (redrawn every frame).

  4K, headless, shared GPU:

  | Phase | Before | After (two runs) |
  |---|---|---|
  | Room map GPU | 8.520/8.560 | 8.475/8.514, 8.539/8.578 |
  | Room map, redrawn every frame, GPU | 8.864 | 8.868, 8.933 |
  | Room map main | 3.836/4.383 | 3.779/4.277, 3.792/4.329 |
  | Map main-thread work | 0.364 | 0.357 |

  The fog volume costs about +0.03-0.07 ms GPU, inside run-to-run noise at both sizes. The baseline moved by the
  same amount. Main thread is flat and nothing allocates. JSONs are in `.scratch/review/bench/`.

## Implementer quality (DeepSeek-Flash)

**Did well:**
- Built a real census, the leak and hidden directions at two pitches in both looks, early. It stated its limit
  (0) honestly and never loosened a verdict to pass.
- Wrote failing tests first for most behaviour changes.
- Kept the census instrument as the source of truth when its stills disagreed.
- Round 6 found the real root cause: the vertex shader's raw-projection NDC against the rasterizer's GPU-flipped
  one. It then fixed it at the shared formula so the shader, census and tests use one formula.
- Reported the omeg00 flake and the classic-88 sliver plainly.

**Did badly:**
- Six rounds. Rounds 2-5 changed the census and judging rules (half-strength, ground-burial,
  noperspective) before proving where the GPU's lookup pointed. A one-pixel cross test would have found the
  mirror in round 2.
- Committed six game-frame PNGs against RULES.
- Left a per-draw state ring, a per-rebuild allocation and log, and dead viewport fields on in normal play.
- Added a raw `Application.Quit(1)` that broke an existing guard test it did not run.
- Pinned shader source as exact text.
- Commit subjects were mixed (several without `lane(...)`, one far over 72 characters).

## Follow-ups

- **omeg01 classic@88 sliver:** 6 texels (share 1.2e-5) at the reveal edge, with hidden 0. The lead accepted it;
  the threshold stays at the reveal's half-way point. A follow-up should find whether it is Classic's hard step
  meeting a wall-top texel at that tilt (a geometry seam), not a threshold matter.
- **Booster tap:** d0aa7b073 makes the census's encounter-booster tap wait for idle input, because one tap during
  the entry event's settle was swallowed (before-evidence.md). This is a self-test timing workaround, not a
  product fix. The BACKLOG entry should stay until the swallowed tap's cause (input taken while the event
  settles) is found.
- **devsave 105 map-jump flake:** it sometimes lands in hiku08. The same flake was already known before this lane.
- **D3D:** no live D3D11/12 census (Linux boxes). Run the census once on a Windows build.

## Owner check

Open the map in Omega Ruins (omeg00/omeg01) and in a walked multi-level room (for example Sin's sins02) in both
Remastered and Classic. Check that:
- the corridor you have walked is clear, a dark band under YOU, with no flat fog slab over it;
- fog walls stand only at the edge between revealed and unrevealed ground;
- unrevealed areas look like cloudy fog, not a solid sheet.

Tilt to the steepest pitch and check again: no wall should cover revealed ground. Check the minimap too.

## New stills (local only, not tracked)

- `.scratch/review/stills/omeg01/` (Vulkan, review head: top, steep, steep-side, room, minimap, 24/88 cross,
  classic-88 leak mask)
- `.scratch/review/stills/sins02-gl/` (OpenGL, review head, same set)
- `.scratch/review/stills/v-omeg01-cla-top.jpg`, `v-omeg01-rem-steep.jpg`, `v-sins02gl-rem-top.jpg` (viewed
  thumbnails)
