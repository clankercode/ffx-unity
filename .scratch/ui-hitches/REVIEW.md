review ui-hitches: land with follow-ups
2109315e

# B129 ui-hitches: review (Opus high)

Reviewed the lane at ca13c6c3 (agy Gemini), merged ffxu-dev twice (54751064 B127 water-2, 2109315e wt.sh) and
fixed four things, one commit each. The lane's three classes hold up: no leaked or reused `NativeArray`, no
main-thread wait left in the restore, and the targets made ahead are bounded.

## Findings and fixes

1. **Restore into a new room lost the room change (fixed 31058905).** `EffectDrawView.Rendering.cs`
   `RestoreAction.ClearForNewRoom` set `_level` to the new room while it held. The frame that resumed then saw no
   `levelChanged`, so the cursor, blend, always-1x and wet state of the old room carried into the new one. Now
   `_level` is left alone and `AtOneReset()` runs. Test `RestoreIntoANewRoomKeepsTheRoomChangeForTheResumeFrame`.
2. **The cached Esc still base went stale (fixed 24d494bd).** `MapRenderer.DrawStill` reused its base whenever
   pose and size matched, so a chest opened, a door or prop moved, or a part hidden while the menu was shut kept
   the old picture. The base now also keys on `TextureChanges` and a scene signature (each room/layer
   renderer's enabled state, position, rotation and scale). Test `MapStillBaseNoticesAPartThatMovedOrWasHidden`.
3. **The report's cost line did not name its longest frame (fixed c6016d4d).** `BugReports` now logs
   `the longest frame +N (x ms)`. That pointed at the 12-14 ms frame (finding 5).
4. **At UI scale 1.25 the kept still had the wrong size (fixed 097a3712).** The shut rail was laid out with
   one blank line each, but at 1.25 the real place line wraps. `KeepStill` kept 320x160 and the cold open
   reallocated and drew 320x124 on its own frame (same in the lane's own run). `PauseInfoView.SyncClosedLayout`
   now lays the shut rail out with the real lines: read at most once a second, laid out again only on a new place
   or an info line of a new length, with no room read forced. `MapView.KeepStill` re-measures on the rail's
   layout revision. After the fix, kept = drawn = 320x124 in three x-left runs. Closed heap growth is unchanged
   (4-12 KB / 300 frames, as before). Test `ShutRailIsLaidOutWithTheRealLinesAndTheKeptStillFollowsIt`.
5. **What the 12-14 ms report frame is (not fixed, follow-up).** It is not a read-back or an allocation of
   this lane. It is +311 (Vulkan) / +317 (GL) frames after the key: the quick save's notice picture.
   `Ui.ShowNoticePicture` -> `SaveThumbnail.Decode` makes a `Texture2D` and `LoadImage`s the PNG on the main
   thread. That is shared Ui code outside the brief.

Checked with no change needed: `SaveThumbnail` / `BugReports` `NativeArray`s are disposed in the task's
`finally` (cancel, disable, destroy and failed read-backs drop the map read; a second report waits on
`MapReadPending`). Workers touch no `UnityEngine.Object`; `EncodeNativeArrayToPNG` is thread-safe, and the flip
and alpha are tested. `hidden.rs`: SeqCst atomics, returns ready when not running or paused, 100 ms fallback,
native tests. `TryTakePrepareSlot` is one target per frame. Prepared sizes replace (not add to) the old target and
are released on Classic or off. The minimap `_live` targets are sized to the room and never shrink.

## Checks (x-left RX 5700 XT 1920x1080 `--exclusive`; x-boss 8060S 1280x720 hidden)

- Native 317 passed / 0 failed / 2 ignored + 5 integration; clippy exit 0; `unity.sh check` ok (before and after).
- EditMode full at ca13c6c3: 1909 / 1902 passed / 0 failed / 7 skipped. Filtered after the fixes 198/198 and
  142/142. Full at the final head (2109315e): 1919 / 1912 passed / 0 failed / 7 skipped.
- Bug report, Vulkan: main work mean 3.407 / p95 4.500 / p99 9.223 ms, longest 12.43 (+311, the notice picture);
  render 1.252 / 1.437 / 1.707; GPU 4.360 / 4.989 / 5.060. Key's frame 7.93, map 1.66 ms. PASS.
- Bug report, OpenGL: main 3.278 / 4.135 / 7.397, longest 12.80 (+317); render 2.455 / 2.946 / 3.401; GPU n/a. PASS.
- Restore from minimized, OpenGL, 90 fps: the first picture 17.3 ms after the change (one frame at 90 is
  11.1 ms), "waited 0.0 ms" (was 32.9). Restore frame main work 22.99 ms (render/GPU not sampled on GL). Focused
  again: main 4.78 / 7.52 / 8.11 ms; render 2.46 ms a picture. Minimized 81.8% of a core. PASS.
- Esc after a UI-scale change (x-left, 1.25 then 1.00): still 320x124 kept and drawn. open_scaled menu_ms
  0.136-0.48 (pass). open_cold/open_warm at 1.25 are 1.7-2.8 ms against the 1.0 ms desktop gate, and the plain
  1x bench fails the same gate (cold 4.28, warm 1.03). The lane's own x-left runs also failed it (1.44/2.56):
  the 1.0 ms desktop gate does not hold on x-left with or without this lane (pause/edge baseline noise of
  ~1-3 ms on a 4 ms frame).
- x-boss hidden `--pc-menu-gate-ms=6`: PASS both times. Final head: open_cold menu 4.12, still 0.92 ms
  (228x136); open_warm 3.06; open_scaled 3.55 (220x86); report longest 11.39, p95 7.94, p99 11.39; render
  0.72 / 0.94 / 1.09; GPU 1.29 / 1.76 / 1.87.
- Sweep 7 15 27: 3/3 PASS, 3 exact map/update matches, worst mean RGB 9.385.
- GPU others 0.5-2.3% on average during the x-left runs.

## Follow-ups

- The quick save's notice picture: decode it off the main thread (`ImageConversion.LoadImage` into a texture
  made at start-up, or decode on a worker into a `NativeArray` and `LoadRawTextureData`). This is the remaining
  12-14 ms report frame (`Ui.ShowNoticePicture`, `SaveThumbnail.Decode`).
- `PcMenuBench` x-left desktop gate: 1.0 ms menu_ms fails at 1x too. Either measure it as the median of several
  opens like pause_edge, or gate x-left on work0 minus baseline.
- `PcMenuBackdrop.WarmResting` still encodes on the read-back callback (warm-up only, once).
- FxSandbox, LookTest and the foliage `ReadPixels` fallback are dev/test/fallback only; left as they are.
- Restore-frame render/GPU are 0 on OpenGL (not sampled there); the Vulkan restore was not run in this review.
