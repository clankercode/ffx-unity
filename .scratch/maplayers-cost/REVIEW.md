review maplayers-cost: land with follow-ups
reviewed head d38d2012 (last code commit; ffxu-dev merged in at d38d2012)

Reviewer: Sonnet-medium, taking over from a stalled glm-5.4 reviewer (handoff in REVIEW-HANDOFF.md). No pictures opened.

## Findings and fixes (one commit each)
1. ABI golden bytes (2399976d Rust, 965af828 C#): nothing pinned the buffer layout (buffer + trailing LE32 counter)
   that both sides share. Added the same golden hex to native/ffx-unity-core/src/layer_state.rs
   (the_encoding_is_the_one_the_frontend_decodes) and MapLayersTests.TheLayerStateBufferIsTheOneBothSidesShare.
   The first attempt (17:55) failed in the native test because the hex was wrong (alpha 1/2 = 0000003f, not 0000803f);
   fixed before commit, passes now.
2. Turn-on block bug (e92ad399, MapLayers.cs BlockLookedFor ~line 347, used in Tick ~line 441): a layer's property block was
   set only for a layer that draws and only on a tick where states were read. A layer hidden (show table, closed UI
   prerender gate) while its alpha/offset/scale moved came back on with the stale block until its state moved again.
   Now a layer turning on gets its state looked for. Test ALayerBackOnGetsItsStatesLookedForThoughNothingWasReadThatTick.

## Brief points
1. Counter: VERSION bumps in Kept::record when the encoding (bytes after the update header) changes and in clear()
   (update number going back = load/reset/another game; C# RefreshStates also rereads when s.Update goes back). Slot version is
   stored per update, so a read returns the counter as of that update. u32 wrap: equality compare only, wrap is harmless
   (a 2^32 wrap onto the held value would need 4 billion changes between two reads). Plug-in without the export: LayerStatesVersion
   returns false, the states are read every game update as before. Read from code; not tested live for F7/warp separately.
2. (b) fallback: overlay rooms (S.S. Winno / Liki travel map: uiOverlay) draw only with states and the game's
   DrawUIPrerenderScene flag; without states they draw nothing and warn once. Right for a matched plug-in (states always
   exist); only an old plug-in loses the travel-map layers. Judged from code (UiPrerenderDrawn, ShouldDrawLayers), no
   live check of swin02/slik00. Follow-up: owner check below.
3. (c) ZWrite restore: read in ClassicMaterials/LayerPass; no per-frame allocation seen. Not re-run live after F7.
4. #67: Tick takes a nullable camera and uses the snapshot's layer window (WindowFrame); the room rebuild still waits for
   a camera. Layers cannot place from a null window: Valid is required, else the previous _window is kept.
5. Cost/GC: new path asks one native counter read per game update, reads only on change; 3D rooms unaffected
   (_layers.Count==0 returns early). No new per-frame allocs seen in the code; I did not re-run the lane's bench.

## Checks (head d38d2012)
- tools/native.sh clippy OK, build OK, install-unity OK (built at d38d2012)
- native test: 514 passed, 0 failed, 2 ignored (+ game-gated tests: all ok, exit 0)
- tools/unity.sh check: exit 0, 0 error CS
- unity.sh test EditMode "MapLayers|Water|Overlay|Room|LayerVariant": 320 total, 316 passed, 0 failed, 4 skipped
- Linux player built (0 errors); tools/xleft.sh sweep 7 15 27 18 45 52: 6/6 self-checks PASS, 6/6 exact map/update matches,
  median / worst mean RGB difference 7.245 / 9.262 (0-255), all within 12/255

## Owner check
In a 2D room with animated layers (Besaid, Luca) and in the S.S. Winno / S.S. Liki travel map: layers animate and fade as before;
walk through a door that hides a layer and back: the layer shows its current alpha/position at once, not the old one.
Press F7 in a 2D room: layers stay right.

## Follow-ups
- Look at swin02/slik00 live (travel-map overlay) once: not covered by the sweep.
- Live check of the ZWrite restore after F7 and room change.
