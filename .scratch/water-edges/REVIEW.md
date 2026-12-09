review water-edges: land with follow-ups
reviewed head: 297a0281 (lane head a7606bf4 + one review fix)

# Review of lane B164 water-edges (Opus high)

## Fixes (committed on lane/water-edges)

1. `297a0281` lane(water-edges): review: layer_state doc list passes clippy.
   `tools/native.sh clippy` failed at `native/ffx-unity-core/src/layer_state.rs:115`
   (`-D clippy::doc-lazy-continuation`, "doc list item without indentation"). Added a blank `///` line before the
   "Returns false ..." paragraph. The failing clippy run is the test; clippy now exits 0.

No other code defects found that needed a fix before landing.

## Findings

### Classic stays exact
- `Water.hlsl:1` is included only under `FFX_WATER && FFXU_WATER_CLEAR` (Remastered). The new `mode == 1`
  composite (`Water.hlsl:292-296`, `P = Rbase*a*mirror + (1-Rbase)*P`, alpha kept) and the outer-sea branch
  (`Water.hlsl:167`, `:241`) never run in Classic. `WaterRuntime.cs:285` / `:486-490` clear `_WaterOuterSea` in
  `ClearRoom` and for the Classic look.
- `RoomSceneryClip.hlsl:17`: zero `_FfxuSceneryBounds` (the default; `MapLayers.cs:167` `ClearSideFill` resets it in
  3D rooms, rooms without side fill and on unload) returns before any work: one uniform compare, no clip. It is
  bypassed while drawing the water mirror. Characters, layers and shadow casters do not include it
  (`RoomAspectTests.cs:188` `FillVsSceneryShaderRuleClipsSceneryAndEffectsWhilePreservingCharacters`).
- UI pre-render path: only rooms with `g_PhyreScene+0x93d` set take `uiOverlay` (`MapLayers.cs:303-317`); the
  layers then draw only when the game's `DrawUIPrerenderScene` gate is open (`UiDrawn`), with the game's per-layer
  matrix and `rcbgLayer+0x43` alpha. That follows the game rather than inventing a look.
- Sweep (Classic, x-left) exact map and update on all saves, including a 2D room and bsil00, which sets `+0x93d`.

### Native reader
- `layer_state.rs`: read-only through the arena reader (`is_mapped`), null table/pointer checks, count capped at
  `MAX_LAYERS` 256 (`:42`, `:108`, `:132`), loaded flag checked first, a ring of 4 kept snapshots keyed by update.
  ABI `abi/layer_state.rs:14` `ffxu_layer_states(g, i64 update, *mut Buf) -> i32` matches
  `native/include/ffx_unity_classic.h` and `FfxGame.LayerStates.cs` (magic "LYRS", 16-byte header, 24-byte
  entries, length checked; `EntryPointNotFoundException` guarded).
- The observer reads only while `WANTED` > 0 (`layer_state.rs:281-328`, 90 updates after a request). See
  follow-up 1: MapLayers requests every tick in every 2D room.

### Class, not instance
- `IsOuterSea` (`WaterRules.cs:168`): not a level-only plane, lowest point within 5 of the plane, top within 80,
  and reaching > 50 past the plane's area or ≥ 1000 across. Elevated pools, waterfalls (vertical, fail max.y),
  sky domes (fail min.y/max.y), rivers inside their plane area, Macalania ice (level planes) and underwater rooms
  (no plane above) all stay out. `WaterRulesTests.cs:443-463` cover inner disk, cylinder, bowl, elevated pool, waterfall and sky dome.
- Scenery clip: one global set from the painting rect (`MapLayers.cs:165`) for every 2D room with side fill; the
  lane's 78-room census plus my ptkl18 21:9 pictures in both looks show no 3D leak onto the fill.
- Overlay path keys on the game's flag, not on room names, so other UI pre-render scenes (S.S. Liki/Winno maps)
  take the same path.

### Labels
- `MessageView.cs:518` `IsBorderlessLabel` needs: not battle, no options, frame Kind 1/2, and Window > 0 or anchor
  ≠ 4 (keeps bottom subtitles out). `MessageView.cs:935` applies it only when `!OldPlace && !blitz`, so B154
  blitzball anchors and B167 columns are untouched; the B167 bare-name gap is skipped only for borderless windows.
  Tests: `MapLayersTests.cs:108-119`.

## Checks

| check | result |
| --- | --- |
| `tools/native.sh clippy` | failed at lane head (layer_state.rs:115) → fixed, exit 0 |
| `native.sh build linux`, `install-unity linux` | ok |
| `native.sh test` | ffx-unity-core 388 passed / 0 failed / 2 ignored; other crates pass |
| `tools/unity.sh check` | FFXU compile ok, linux64 player built |
| EditMode `MessageText\|MessageView\|Water\|FallingWater\|RoomAspect\|Viewport\|MapLayers\|Blitz` | 162 / 162 passed |
| sweep (x-left, Classic) | 7 bsil00 9.309, 15 klyt00 6.897, 27 6.663, 18 7.6, 45 9.198, 52 kami01 (2D) 3.723: 6/6 PASS, exact |
| cost bsil00 devsave 7, x-left `--exclusive`, 1861x1024 Vulkan | classic main 2.067 / p95 3.887 / p99 4.399 ms, GPU 2.505 / 2.985 / 3.682; planar-high main 2.840 / 4.628 / 5.233, render 1.226, GPU 3.028 / 4.453 / 5.243; delta +0.79 main / +0.53 GPU |
| pictures | swin02 Remastered planar-high: reflections continue over the outer sea to the horizon, no ring (self-test PASS); ptkl18 2520x1080 21:9 Remastered + Classic: clean side fill, no water/scenery leak (3/3 PASS each); swin02 travel map: lane's after/ pictures 16:9 and 21:9 — map overlay and place names drawn, centred |

Cost: the report's +0.556 main / +0.479 GPU is a little lower than my +0.79 / +0.53; the lane's own before
numbers were +0.808 / +0.487, so the lane leaves water cost unchanged within noise.

## Follow-ups (not blocking)

1. `MapLayers.cs:303`: `ReadLayerStates` is called every tick in every 2D room with layers, which keeps the
   native observer reading every update there, not only while an overlay is up. Small and bounded, but the brief
   asked for no per-frame reads without an overlay: request only in rooms whose flag says UI pre-render, or poll
   at room load and on fades.
2. `MapLayers.cs:304`: `uiPrerenderDrawn = !hasStates || ...` — with an old plug-in (no export) an overlay room
   always draws its layers. Default to not drawn in overlay rooms when states are missing.
3. `ClassicMaterials.cs:244-251`: the overlay pass sets `_ZWrite 0` on the shared layer materials and the
   non-overlay branch does not restore it. Safe today (the flag is per room and `Show()` → `LayerVariant`
   restores it on load), but fragile.
4. bsil00 sets `+0x93d` (a partial layer), so it is treated as an overlay room: side fill and `TickRebuilt` are
   skipped and its layers draw only while the UI pre-render gate is open. The sweep is exact and this matches the
   game's gate; worth an owner check in Remastered at 21:9.
5. `Water.hlsl:296`: after SrcAlpha blending the mirror term weighs `Rbase*a²`, so reflections fade faster than
   linear on low-alpha sea sheets. Looks right in swin02; check a shallow, low-alpha sea (e.g. bika/Besaid shore)
   before tuning.
