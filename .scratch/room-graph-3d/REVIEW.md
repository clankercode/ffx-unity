review room-graph-3d: land with follow-ups
d238446d

# Review of lane B137 room-graph-3d (Opus high)

Reviewed `lane/room-graph-3d` at 3e5c66d8 (code at 82de3711), merged ffxu-dev (e5345e3d, one brief commit, no
conflicts), and fixed three things, one commit each.

## Fixes

1. **aca3b1da: exit locks were open past guards the scan could not see** (check 1, the main finding).
   `exits.rs` seeded every entry of an actor or trigger worker as "runs unconditionally" and every entry ≥ 2 of a
   logic worker the same way. That shows an exit as Open when the room really guards it with something the scan
   does not read:
   - triggers that the room switches off or on (native 0x0035 DisableTrigger, 0x0056/0x005c TriggerSetActive with a
     value that isn't the constant 1, 0x0132 WorkerTriggerSetActive from any worker, and `op_79`, which rewrites a
     worker's trigger table). 101 jumping workers use the trigger natives and 0x0132 appears 271 times in the archive.
     Example: map 17 worker 62 turns its trigger on and off over story 134..196, and the lane showed its exit as
     always open.
   - entries ≥ 2 of a type-4 logic worker, which run only on a `req*` request (map 107 → 95: worker 18, entry 8).
   - type-0 function workers, which run only through `call`.
   - reads of `story_progress` after the room wrote it (48 jumping workers write story_progress and 12 of them read
     it back, so the comparison tested the script's own value, not the save's). Writes are found through
     `popv`/`popva`/`pushvref` on any variable that overlaps 0x0a00..0x0a02, and they carry through `call`.
   All of these now start "guarded", so the exit is Unknown unless a story check inside proves it. `is_story_var` also
   now needs a u16/s16 type (all 9582 descriptors declare it as type 2). Census over the live archive (677 exits):
   lane **424 always / 39 story / 18 partial / 196 unknown** → **339 / 32 / 12 / 294**. Every change moves toward
   less certain (85 always→unknown, 4 story→partial, 3 story→unknown, 10 partial→unknown); nothing became more
   open. The room graph cache schema went to v4, so old `room-graph.json` files rebuild. New test
   `switchable_triggers_story_writes_and_function_workers_are_never_open`. The README says when Open is claimed.
   (The review prompt's 436/45/12/184 doesn't match the lane's code. REPORT.md's 424/39/18/196 does.)
2. **a22cbbf3: cold open computed both layouts on the main thread** (check 3). `RoomGraphLayout.Compute` and
   `RoomGraphLayout3D.Compute` (the force and non-overlap pass) ran in the frame the background load landed in. Both
   are pure math, so they now run in a continuation of the load task: load errors still show as themselves, and
   cancellation still works. The landing frame is now measured (`LastLandMs`, in the ready log line and the cost
   self-test): **8.1-15.0 ms** on x-boss/x-left (the build, the meshes, the labels, centring). That is under the
   50 ms bar, so no loading state is needed beyond the existing "Loading…" label.
3. **d238446d: 3D labels made new strings every frame the camera moved** (check 5). `SyncLabels3D` runs on every
   orbit or pan frame. It built `$"{name} ({count})"` for every region chip and a star/truncated string for every room
   label each time. These are now cached per region and room, and reset when the layout changes.

## Checks by question

1. **Lock states.** Locked only when a story guard fails on every path (`possible` excludes the live value); Open
   only when every path passes (fix 1). A non-story guard (a flag, a trigger toggle, a request-only entry) now gives
   Unknown, not Open. Spot checks on map 17 (`bsvr00`), read in the disassembly:
   - **always** 17→60: worker 64 (type 2), entry 4, an unconditional jump; nothing switches that trigger.
   - **story** 17→42 (story ≥ 140) and 17→84 (< 140): worker 69 entry 4 branches on `v0 >= 140`.
   - **unknown** 17→337: worker 40 (type 1) entry 2, a talk entry, enabled only when
     `story > 1450 && !(v3 & 1)`.

   Visited: `RoomGraphLockState.ApplySaveSnapshot` uses the current, last, saved and last-saved rooms, the last save
   sphere, the affection-room fields and this session's rooms. Nothing is inferred. One weak source: see follow-up 2.
2. **Save reads.** `ffxu_room_graph_save_state` only reads. It reads `g_SaveData` through `shared.arena()` with
   mapped-page-checked `read_u16`/`read_u32` and never writes. It runs on the UI thread without the boundary lock, as
   the other debug readers do (atel-breaks `state_json`, atel-view). A field torn mid-write could at worst give one
   wrong room id for one refresh. It refreshes on open and on each room change. Before a save loads, the fields read
   0 and map 0 is skipped (nothing shown visited). During a room change, the map id is re-read the next time
   `World.Map` changes.
3. **No cost while closed, no leaks.** Nothing else on ffxu-dev uses layer 29 (30 is RoomColliders, 31 is
   Hidden/Showcase), and `HideFromWorldCamera` removes 29 from the ClassicCamera mask. On close, the root and the
   camera are set inactive. `Update` returns early while closed, so only the warp banner and tracker run. The scene
   is built once (`_built`): 1 root, 1 camera, 4 meshes and 2 materials, all reused on every open and destroyed in
   `Dispose`. There are no render textures. Reopening allocates no Unity objects, so 20 cycles can't leak. I checked
   this in the code and did not count it live. Closed baseline main work is 3.74 ms vs the lane's 3.72 ms.
   Cold open: fix 2.
4. **Keys.** No collisions. Zoom is `PageUp`/`PageDown`, the numpad and the mouse wheel. `-`/`=` are gated by
   `FfxuKeys.Withheld`, exactly as B72 left them on ffxu-dev. `Q`/`E` orbit and `Tab` 2D/3D: in FFXU those keys
   belong only to OwnModes/Free scopes, and the graph holds `host.Capture`. On the pad: right stick orbit, triggers
   zoom, LB 2D/3D, RB current. These are the same as the B72 pad layout, and the pad self-test passes.
5. **Cost** (x-left, 1920×1080, exclusive, d238446d; main work = Main Thread minus present/target-FPS waits):

   | phase | main mean / p95 / p99 | render mean | GPU mean |
   |---|---:|---:|---:|
   | closed | 3.74 / 5.47 / 5.84 ms | 1.14 ms | 2.92 ms |
   | 3D Spira | 5.38 / 6.95 / 7.65 ms | | |
   | 3D region | **6.87 / 8.84 / 9.28 ms** (lane 7.02 / 9.03 / 9.57) | 1.50 ms | 4.84 ms |
   | 3D room | 5.14 / 6.71 / 7.13 ms | | |
   | 2D | 3.80 / 5.32 / 5.60 ms | | |

   Cold open 1112 ms (1025 ms of it off the main thread), main-thread landing frame 13.7 ms; warm open 3.11 ms. The
   +3.1 ms region time is UI Toolkit label layout (up to 48 pooled labels repositioned every frame the orbit moves)
   plus URP for the 3D camera. Nothing is rebuilt each frame: dynamic meshes rebuild only when `_scene3DDirty`, and
   labels only on movement (`_labelsDirty`). The self-test orbits continuously, so labels sync on every frame.

## Checks run (at d238446d unless noted)

- `tools/unity.sh check`: compile ok (after each fix).
- `tools/unity.sh test EditMode 'RoomGraph'`: **20/20 passed**.
- Native: `cargo test -p ffx-import` **45/0 + 4/0** (exits 7/7, one new); `tools/native.sh test` (ffx-unity-core)
  **325 passed / 0 failed / 2 ignored**, including the live census and map_jump tests; `tools/native.sh clippy`
  clean. `cargo clippy -p ffx-import` flags two items in `lib.rs:2418/2434`, from B121 and pre-existing; not this lane.
- Self-tests (Mono player, devsave 7, `--mute`, `FFX_NO_STEAM=1`), all PASS with 0 exceptions:
  `--selftest-room-graph` on x-left windowed 1920×1080 (329 rooms, 414 edges, 23 regions, story 118);
  `--graph-keys` and `--graph-pad` on hidden x-boss; `--selftest-room-warp` (70→17→104, room 3 refused),
  `--warp-keys` and `--warp-pad` on hidden x-boss.
- Pictures, x-left 1920×1080, one per zoom level: `review/review-3d-spira.png`, `review-3d-besaid.png`,
  `review-3d-room-card.png` (half size). The ground, the plateaus, the labels without overlap, the current-room
  rings and the card all look right.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS, 3 exact map/update matches**, mean RGB 9.415 / 6.897 / 6.667.

## Follow-ups (not blocking)

1. 294 of 677 exits are now Unknown. To recover the honest ones, model trigger state per room (which workers switch
   which triggers, and under which story guard) and request edges (`req*` → entry), instead of treating them as
   guards the scan can't see.
2. `affection_room_flags` (+0x4c) counts as "visited", but ffx-rust's save.md marks the field "Fahrenheit, not
   checked". Confirm it with a save that has known rooms, or drop it.
3. Region view main work is +3.1 ms over closed: draw room labels at the Region zoom only when the orbit settles,
   or move them to a world-space mesh.
4. The save-state read has no lock. That is fine for a debug view, but if a player-facing feature reuses it, take
   the boundary lock.
5. Pre-existing ffx-import clippy items in `lib.rs` (B121).
