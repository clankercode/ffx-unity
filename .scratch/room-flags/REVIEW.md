land with follow-ups
reviewed head 7fe8d84c9

# B445 room-flags: independent review (Opus, high)

Implementer READY was 2425711dc. I merged ffxu-dev at 6ae3b2a8c. My fixes follow in five commits; each fix has a
test that fails before the fix.

## Verdict

The cause is right. The tool is safe enough to land: it writes only a listed flag of the current room, behind the
cheat gate, and only while the room can safely be re-entered. I found three real faults and fixed them:

- a refused reload could leave the byte written;
- story flags that other rooms share were offered as rows;
- the row named the gate by the wrong object number.

The gate pictures now show the gate itself, closed and open, from both sides of the doorway.

## Findings

### F1: story flags shared with other rooms were offered as rows (fixed, a2e4076dc)

The scanner listed any storage-0 byte that a room script tests before it moves, shows or hides a map object. Eight of
those bytes are story flags or counters that other rooms' scripts also read and write. Some examples:

- var 0x99 is the Mi'ihen, Mushroom Rock and Djose counter;
- var 0xa97 is a Bikanel counter;
- var 0xa98 is used in about 40 rooms;
- var 0x131 is shared by guad0000 and the ikai rooms;
- the others are 0xa11, 0xa31, 0xa3d and 0xa4c.

Setting one of these from a single room could break progress elsewhere.

- Fix: `SHARED_STORY_BYTES` lists the 8 bytes. `scan()` leaves them out, and `set_room_flag` refuses them even when a
  stale list still offers one: "save+0x… is a story flag other rooms also use; it cannot be set here".
- Guard: the game-gated test `shared_story_bytes_match_every_shipped_script` walks every map-table room script
  (deduplicated, all var opcodes, storage 0). It fails if the list is missing a shared byte or holds a stale one. The
  developer `test*.ebp` scripts are left out because they copy real rooms and are unreachable.
- The census is now 329 rooms, 11 flags, 7 one-way. The lane reported 35 and 20; the difference is the shared bytes.
- Red logs: `review-logs/f1-red.log` (2 failures) and `f1-census-maptable.log`. Green: `f1-green.log`.

### F2: a refused reload left the byte written (fixed, 3bce6b47b)

`apply_room_flag` wrote the byte and then asked `map_jump` to re-enter the room. `map_jump` can still refuse after its
own gate check passes: a missing script context, or a jump it can't queue. The edit then returned an error with the
byte already changed, so the room was half-edited and would re-enter with the new value at the next door.

- Fix: if the reload fails, the old byte is written back, and the error reads "the room cannot reload now, so the flag
  was not changed: …". The write and the reload now happen together or not at all. The header and modding.md say so.
- Test: `room_flag_edit_with_a_refused_reload_writes_nothing` uses a MemBackend with a reload refusal. Red log
  `f2-red.log`, green `f2-green.log`.

### F3: the row named the gate "Object 8" while the view logged "obj 7" (fixed, c19836203 + 47d6a34d6)

Both numbers were right, because they count different things:

- `WorkerSetType4(8)` binds a worker to map group 8, which is the meshes' `m_groupID` (`SceneMesh.Layer`).
- The view's `SceneObject.Id` is the mesh `m_objID`, a separate numbering. For this gate it is 7.

So "Object 8" named the right gate with a misleading word, and the log printed a different id.

- Fix: rows read "Map group 8" (or "Map groups 9, 10"), and the mod's reader lines say "(map group N)". The self-test
  logs `obj 7 (group 8) Δ39.9` and fails unless group 8 is the one that moved. The doc comments, modding.md,
  dev-tools.md and the EditMode fixtures were updated to match.
- Red log `f3-red.log` (4 failures), green `f3-green.log` (13/13).

### F4: the owner pictures did not show the gate (fixed, c19836203 + 7fe8d84c9)

The self-test now frames the doorway from two fixed free-camera spots, one each side. The spots come from the closed
gate's bounds. It takes the same shots at the closed and the open values, and fails unless the closed gate sits lower
than the open one. On x-left the gate's centre is at y 62.9 when open and 23.0 when closed.

This needed a small test-only hook: `CameraModes.PlaceFreeForTest(position, target)`.

My first version framed the raised gate, and that taught me which way the gate moves. Worker 21 places the gate at
y −40 (raised, open) and moves it to −0.1 (down in the doorway) when save+0x1f8 is 1. Event e6 plays the slam. The
lane's reading ("1 keeps the gate shut") is right.

## Safety of the save write (checked)

- **Other maps, offsets and values.** The request must name the current map and a listed save offset, and the value
  must be 0-255. A stale list after a room change fails the map check. An unlisted offset or a shared story byte is
  refused. There are native tests for each case.
- **Title screen, load, battle, menu, cutscene, movie, fade, queued jump.** These are refused by the save-editor gate
  and by `map_jump::read_gate` + `check_all`: no valid save, `MapLoading`/`MapChange`, battle, menus, event or movie
  control, and an existing JUMP_REQUEST. A request queued across a load names the old map and fails the map check.
  Since F2, a reload refused at the last moment writes nothing.
- **Cheat gate, end to end.** The Lua API checks the mod is on, "Allow cheat mods" is on, and the calling section is
  marked `cheats = true`. A mod that calls `ffxu.save.set_room_flag` directly from a non-cheat section is refused by
  the same check in ModHost. The bundled mod ships `enabled = false`.
- **Re-entry.** The reload uses the save's own entrance. Live: two reloads went back to room 198 at entrance 2 with
  control back.

## Scanner: is "one-way" right?

I checked the rule against the disassembled scripts:

- bvyt0900: v9/save+0x1f8 is set to 1 only by line sensor w65, and nothing in the room clears it.
- sins0400: v5, v6 and v7 are set once by w0 after a cutscene and read by gate workers 7, 8 and 9 (groups 8, 9 and 10).
- cdsp0000, djyt0600, lchb0500, mihn0500 and bjyt0200 were cross-checked against the census.

The false flags I found were the shared story bytes (F1). I found no missed door in the rooms I spot-checked. The
"one-way" rule (written in the room, never reset there) holds for the rooms I read.

## Cost (spot-checked)

The scan runs once per event/block, cached by map, block address and length. There is no per-frame work. With the mod
off, the state is never read and nothing new runs. The self-test's object reads and pictures run only under
`--selftest-room-flags`.

## Checks (on 47d6a34d6; then C# only, rebuilt and rerun on 7fe8d84c9)

- Native clippy clean (`review-logs/final-clippy.log`). Native tests: room_flags 8/8 (`final-test-room_flags.log`) and
  save_editor 18/18 (`final-test-save_editor.log`).
- `tools/native.sh build linux` + `install-unity linux`, built at 47d6a34d6. `strings` finds the new F1 refusal text in
  the installed plug-in.
- `tools/unity.sh check`: FFXU compile ok (`f3-check.log`).
- `tools/unity.sh test EditMode "SaveEditor|Modding|RoomWarp|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  276/276 passed.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/room-flags-review`, devsave 73 = room 198):
  `--selftest-room-flags` **PASS**. The row reads "Map group 8 · save+0x1f8 = 0 · one-way". The run went
  0 → Set 1 & reload → 1 → Set 0 & reload → 0, `obj 7 (group 8) Δ39.9` each way, and the closed gate is lower than the
  open one. The log scan found 0 exceptions or errors. Run 20261216-155608-810656 (first run 20261216-154906-214566
  also passed).

## Follow-ups (not fixed here)

1. Room warp (B66) and room graph: warn when the target room has a one-way flag set that keeps a door shut on the
   arrival side, so the trap doesn't happen. (This is the lane's follow-up 1, still open.)
2. Rows are capped at 30 a room (the mod's 32-action limit). The largest room in the census is far below that.
3. `SHARED_STORY_BYTES` is a fixed list kept honest by the game-gated census test. If a future data change (mods,
   other languages) adds shared bytes, the test catches it only where the game is installed.

## Owner check (updated)

> Via Purifico gate (B445): in Settings › Mods, turn on "Room Flags" and "Allow cheat mods". Load a save in the
> Via Purifico room where the gate closed behind you, open Esc › Mods › Room Flags, and on the row
> "Map group 8 · save+0x1f8 = 1 · one-way" press "Set 0 & reload". The room reloads and the gate is open again.
> Other rooms list their door, gate and lift flags the same way. Story flags that other rooms also use are not
> listed.

## Pictures for the lead

In `.scratch/room-flags/review-shots/`:

- `03b-gate-closed-a.png`, `03b-gate-closed-b.png`: the closed gate (bars in the doorway), one picture from each side.
- `05b-gate-open-a.png`, `05b-gate-open-b.png`: the same two spots with the gate open. The corridor is clear and Yuna
  is visible through it.
- `02-mods-before-close.png`, `04-mods-before-open.png`: the Mods page row "Map group 8 · save+0x1f8 = …".
- `01-field-start.png`, `03-field-gate-closed.png`, `05-field-gate-open.png`: the game camera at each step.
