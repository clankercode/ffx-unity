review room-shadows: land with follow-ups
e5334650

# Review of lane B149 room-shadows (Opus high)

Reviewed `lane/room-shadows` at 53efc234 (ready), plus b81109ed (REPORT) and my merge of ffxu-dev, e5334650
(B150 party-picker through B155 f11-movie-fill; clean, no conflicts). I made no code fixes: I found no real bug
that a small, safe change would fix. The open points are design trade-offs and checks, listed under follow-ups.

## Findings

1. **SSAO is suppressed for the whole room, which takes AO off characters and 3D props too** (design; follow-up).
   `RebuiltRoom.cs:302` calls `AmbientOcclusionRuntime.SetRoomSuppressed(on && DressedCount == 0)`. Only mods
   register dressing (`RoomDressing.Register`; none ship), so `DressedCount` is 0 in all 78 rebuilt rooms.
   Every rebuilt room therefore draws with URP SSAO off (`AmbientOcclusionRuntime.cs:97`), including on
   characters, chests and the 3D props of hybrid rooms (slik04, swin04, hiku00, lchb10 has 3 map parts).
   The pictures confirm it: in bsvr09, lchb10 and djyt04, "SSAO on" and "SSAO off" differ by at most 3/255.
   This trade-off is what removes the depth-card grime and the halos around characters that the brief lists,
   and it saves about 0.8 ms of GPU time (below). Recovering AO on the real 3D objects would need SSAO limited
   to non-plane pixels (a stencil or layer mask in the SSAO pass). That is lane-sized work, not a review fix.
   It's the owner's call whether characters in painted rooms should get AO back.
2. **The light snaps when the rebuild stops drawing mid-room** (minor; follow-up).
   "Rebuilt room" has one source of truth, `StateView3D.RoomRebuilt => _layers.RebuiltDrawing`
   (`StateView3D.cs:95`). `ShadowView.cs:36/48`, `GroundShadowView.cs:273` and `HasShadowFloor`
   (`StateView3D.cs:101`) all use it, and battles and 3D rooms have no `_rebuilt`, so they never get the clamp.
   But `RebuiltDrawing` also turns false whenever the game's camera leaves the scene's camera (a cutscene pan,
   the window's squeeze changing). The shadow then switches from 58°/0.42 to the normal 38-62° rule.
   ShadowView treats that as `snapLight` (no blend), so the shadow jumps. It's rare and short, but a blend
   would hide it.
3. **The R13 `--selftest-rooms-3d` difference rose** (expected; check nit). Its rebuilt-vs-flat "plain" pass
   sets Shadows Off but leaves blob shadows on (`Rooms3DSelfTest.cs:185`). The blob direction now follows
   `RoomRebuilt`: 58° rebuilt, 38° flat. Two examples: kami01 rose from 0.0001 to 0.243 mean, genk04 from
   0.0009 to 0.38. The self-test still passes, since no `--rooms-3d-max-mean` is set, but blob shadows should
   also be off in the plain pass if that threshold is ever used.
4. **The REPORT's cost runs carry the brief's commit.** Its before/after logs both say "synced from b2d87ec4",
   so the provenance was unclear. I re-measured both sides myself (check 6 below); the GPU drop is real.
5. Checked and correct, no action needed:
   - Stencil bit 64 (`FfxuRoomFloor.shader:28-35`) collides with nothing. The only other bit-64 user is
     FfxuSmaa, which uses its own `FFXU SMAA Stencil` target (`AntiAliasingPass.cs:170`). Outlines,
     see-through, water and the portrait pass use no stencil, and the PC renderer's stencil override is off.
   - SSAO comes back on every path. Room change, battle entry/exit, a load from the title and quit all go
     through `MapLayers.Show`/`Dispose` → `RebuiltRoom.Dispose` → `SetDrawing(false)`. F7 Classic and a camera
     mismatch also call `SetDrawing(false)`. A Settings toggle goes through `ApplyActive`, which keeps
     honouring the flag. WaterRuntime's mirror pass restores SSAO from `isActive`, so it can't re-enable it
     either. Nothing leaks after a mid-frame unload: Dispose clears the flag. The menu blur (B30) doesn't
     touch SSAO.
   - The clamp only lowers values. Table entries apply after it but only lower strength (bsvr01-06 0.3,
     zkrn00 0.25). The bearing still follows the painting's key light; only the elevation is clamped. A low
     sunset or lamp light becomes a 58° shadow pointing the same way, which reads better than the old long
     throw.
   - The depth-pass changes are safe. `RebuiltRoom.cs:443-444` drops DepthOnly only on `_ZWrite==0` planes,
     and DepthNormals on undressed planes. The floor still writes depth wherever skirt alpha ≥ 0.85 (`_DepthCut`,
     `FfxuRoomFloor.shader:88`), so water depth, R11 Clear, see-through, click picking, fog, outlines and FSR 3
     motion vectors still see the walkable floor and the opaque planes. lchb10 is a second water room: its
     water is intact in my pictures.
   - The skirt's temporary lists, set and dictionary (`RoomProjection.cs:205-240`) are built once per floor,
     not per frame. GC is 0.5 KB/frame on both base and head, the same as before the lane.
   - The census checks the rule, not just that rooms load. Per room it checks: double shadow, no shadow source,
     no floor, floor pull, plane receivers, plane DepthNormals, plane depth mask, AO active, the elevation and
     strength bounds, and real-time shadows still on with Shadows Off. It doesn't check skirt bounds or measure
     shadows landing on planes beyond the receiver count (follow-up).
   - Owner reports: ptkl18 (map 294; "Tidus's shadow wrong, a shadow at an NPC's feet") is a rebuilt room. On
     this head it shows one soft 58° shadow per actor and no stray shadow, so the lane covers it.
     lchb13 doors casting, and the swin02/lchb07 halos, are outside this lane: lchb13 is a 3D room and swin02 an
     overlay room.

## Checks

1. Pictures (x-left, windowed, mine): kami01 devsave 52 (20 pictures, `rv-head`), plus 4 rooms the lane didn't
   picture: bsvr09 (145), lchb10 (170), djyt04 (160), ptkl18 (294). Each has High+AO, Low+AO,
   High no-AO, Off+blob, Off no-blob and Classic. Skirts show no ring or halo and don't poke through props or
   walls, and shadows don't stop short at walk-mesh edges. Boots are bright (no pull), and Classic is
   unchanged. Self-tests PASS in every run.
2. SSAO lifecycle: verified by reading the code (above). Live, AO is off in rebuilt rooms (diag `ao=False`)
   and SSAO on vs off differs by ≤3/255.
3. Clamp: diag gives 58°/0.42 in all five rooms (kami01's key light sits at 0°). Classic/flat goes back to the
   normal rule.
4. Depth consumers: verified by reading the code. lchb10 water is intact in the pictures.
5. Census: checks the rule invariants (above).
6. Cost (x-left `--exclusive`, field bench kami01, 1861×1024 Vulkan, run back to back). Base is progress build
   092 (f5b992bf, the same unity/native/tools trees as the lane base 61d53020). Columns: work mean/p95/p99,
   render, GPU mean/p95/p99, draws.
   - base 1: 3.66/5.95/6.71, render 0.74, GPU 2.63/3.43/3.45, 907 draws.
   - head 1: 3.49/5.80/6.25, render 0.65, GPU 1.79/1.82/1.83, 738 draws.
   - base 2: 3.63/5.88/6.46, render 0.74, GPU 2.61/3.43/3.45, 898 draws.
   - head 2: 4.07/6.98/8.88 (CPU contended by chrome-headless), render 0.64, GPU 1.80/1.82/1.83, 727 draws.
   The GPU drop of about −0.82 ms is real. The head ran at *lower* shader clocks (800-1015 MHz) than base
   (800-1820 MHz), so the drop isn't a clock artifact. It comes from about 170 fewer draws: no DepthNormals
   prepass and no SSAO. Main-thread work is flat within noise. GC is 0.5 KB/frame on both, with no new
   per-frame allocation.
7. `tools/unity.sh check`: compile ok. Filtered EditMode `Shadow|Rooms3D|BlobShadow|GroundShadow|AmbientOcclusion`:
   79/79. Full EditMode on the merge e5334650: 2179 total / 2169 passed / 0 failed / 10 skipped.
   `--selftest-rooms-3d` hidden on x-boss with the lane's 10 maps: PASS, 10/10 rebuilt and compared.
   `tools/xleft.sh sweep 7 15 27` on e5334650: 3/3 PASS, 3 exact map/update matches, mean 9.318/6.895/6.667.

## Pictures kept (.scratch only)

`.scratch/room-shadows/review/head/` (kami01, 20), `review/rooms/` (bsvr09, lchb10, djyt04, ptkl18; 6 each),
`review/crops/`. Logs: `review/*.log`. Player logs: `.scratch/xleft/20261208-*.log`.

## Owner check (unchanged in substance)

Remastered, devsave 52 (`kami01`, Thunder Plains Travel Agency): walk the room, the counter and the door with
Shadows High, Low and Off, and press F7 for Classic. Expect bright boots, NPC shadows that aren't clipped,
short soft shadows (58° light), no long wall or prop shadows and no SSAO grime. Also look at `ptkl14`, `ptkl18`,
`hiku00` and `slik04`/`swin04`. Note: painted 2D rooms now draw without SSAO, characters included. Say if
characters there should get AO back.

## Follow-ups

- SSAO on real 3D objects in rebuilt rooms: limit SSAO to non-plane pixels instead of turning it off for the
  room (finding 1; the owner decides whether it's wanted).
- Blend instead of snapping when `RoomRebuilt` flips mid-room (finding 2).
- `--selftest-rooms-3d` plain pass: blob shadows off as well (finding 3).
- Census: add a skirt-bounds check (no skirt vertex outside its 9 u ring, |slope| ≤ 0.35) and a check that no
  pixel on a plane above the floor darkens.
- lchb13 doors casting, and the swin02/lchb07 halos (owner reports): not this lane; still queued in the
  "Shadows and outlines" BACKLOG item.
