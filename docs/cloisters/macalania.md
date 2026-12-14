# Macalania Cloister of Trials skip

Part of [the Cloister of Trials skip reference](README.md). The chest and its Anima bit came with
lane B38 (2026-12-05), the way out with lane B268 (2026-12-13), and the story window and the
single step with lane B301 (2026-12-14).

| Item | Value | Source |
| --- | --- | --- |
| Trial room (map) | 239 | `cloister.rs:311` |
| Event script | `mcyt0500`; event name `mc/mcyt0500` | `cloister.rs:313`, `1830` |
| Offer window | Story 1542 to 1556 | `cloister.rs:316-317` |
| Completion step | `w44 e4`, no story wait | `cloister.rs:211-215` |
| Chest | `w19 e2`, Anima bit `0x08`, room flag `+0x480` = 1 | `cloister.rs:319-329` |
| Entry override | Chest entry start moved from `0xd13b` to `0xd159` | `cloister.rs:328` |
| Fallback | None | `cloister.rs:330-331` |

## Rooms

| Map | Script | Role |
| --- | --- | --- |
| 106 | `mcyt0200` | The Great Hall: the way in, and where the skip lands |
| 239 | `mcyt0500` | The Cloister of Trials |
| 80 | `mcyt0600` | The antechamber, reached from the trial on the way in |
| 153 | `mcyt0000` | Macalania Temple road, where the escape scene continues (`cloister.rs:207`) |

Entrances:

- Way in, before Seymour: map 106 (`mcyt0200 w43 e4`) enters room 239 at entrance 0. `w45 e4`
  leads to map 80 at entrance 0.
- Way out, after Shiva: map 80 (`mcyt0600 w27 e4`) enters room 239 at entrance 1. `w44 e4` leads
  to map 106 at entrance 1 (`cloister.rs:202-210`).
- The skip lands at map 106, entrance 1 (other entrances into 106: ent 0 from `mcyt0000`, ent 2
  from `mcyt0300`, ent 3 from `mcyt0400`).
- Escape onward: `mcyt0200 w35 e11` jumps to map 153 (`mcyt0000`) at entrance 1.
- Developer save 58 (map 80, story 1545) reaches room 239 at entrance 1 (lane B38;
  `CloisterSites.cs:44`).

## The two passes through the room

The room is walked through twice (`cloister.rs:202-210`, `313-315`):

1. Way in, before the Seymour fight. On load the room raises a story below 1530 to 1530 and shows
   the puzzle solved (lane B268). There is nothing to skip.
2. After Seymour and Shiva (story 1545) the party comes back in from the antechamber. Crossing the
   intact ice bridge runs `w35 e4` (`!v101 && 1542 <= story < 1550`): it shatters the bridge and
   then writes `story = 1550` itself (`if story < 1550: story = 1550` near the end of `w35 e4`).
   That is the start of the trial, not its end. (The three other `story = 1550` writes in `w0 e0`
   are room-entry debug-jump branches.)
3. Solving the puzzle rebuilds the bridge and writes `g_SaveData + 0x486` = 1. The story stays
   1550.
4. The trial is over when the party leaves forward through `w44 e4` into the Great Hall. There
   `mcyt0200 w35 e1` (story 1545 to 1552) runs the escape, and `w35 e11` writes 1557 and jumps to
   map 153 (`mcyt0000`, entrance 1).

So the window is 1542 to 1556. Both 1545 (before the bridge breaks) and 1550 (after) are unsolved.

## Preconditions

- The offer and the start need room 239, `g_CurrentMapNo` 239 and story 1542 to 1556.
- No offer at 1504, at 1530 (the way in) or at 1540 (after Seymour, before Shiva). Offered at 1545
  and at 1550. No offer at 1557 or on a revisit at 2970 (`cloister.rs:2167-2175`).
- A start on the way in is refused and leaves no record (`cloister.rs:882-885`; test `2216`).
- After the Seymour fight the game leaves its battle-window flag set. It must not hide the offer
  (lane B301; `CutsceneSkip.cs:202-208`).

## Completion entry: `mcyt0500 w44 e4`

Requested as `AtelRegistSignal(0xffff, 44, 0, 1, 4)`. Calls that change game state, in order:

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `req0` worker 0 entry 19 | `0x00867230` | Helper request |
| 2 | `Native_0100_SndSepVolumeTranslate` (0x0100) | `0x00860460` | Sound fade |
| 3 | `Native_WaitFrames_0000` (0x0000) 1 | `0x0085c4e0` | Wait 1 frame |
| 4 | `Native_SetMapFadeFrames` (0x00bb) 15 | `0x008596b0` | `g_SaveData + 0x12 = 15` |
| 5 | `Native_SetMapFadeType` (0x00bc) 0 | `0x00859590` | `g_SaveData + 0x11 = 0` |
| 6 | `Native_MapChange` (0x0011) (106, 1) | `0x008581c0` | Map 106, entrance 1 |
| 7 | `end` | | |

No story write. The story stays at 1545 or at 1550.

`w45 e4` is the other door, back to the antechamber: `req0` worker 0 entry 18, the same sound fade
and fade-byte writes (`+0x12 = 15`, `+0x11 = 0`), then `Native_MapChange(80, 0)`. The skip does not
use it.

## Destruction Sphere chest: `mcyt0500 w19 e2`

Requested as `AtelRegistSignal(0, 19, 0, 2, 2)`, with the entry's start moved past the guard.

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 0 | Guard, code `0xd13b` to `0xd158` | `0x00856e20` | Ends entry if `1 && (y < 75)` |
| 1 | `Native_ControlDisable` (0x005e), code `0xd159` | `0x008567c0` | Control off |
| 2 | `req0` worker 0 entry 33; open animation | `0x00867230` (`req0`) | Lid opens |
| 3 | Bit `0x08` set in `g_SaveData + 0xc5c` | `0x0112d6ec` (derived) | Anima bit, before reward |
| 4 | `Native_015b_GiveEventReward` (0x015b) (1, 485) | `0x0085a8a0` | Takara 485 (`0x205e`): Luck Sphere |
| 5 | `req0` worker 0 entry 34 | `0x00867230` | Helper request |
| 6 | Opcode `0x79`: trigger-entry kind 0 to entry 6 | `0x00870d30` | Opened chest's entry |
| 7 | `Native_015e_MinimapSetForceDraw` (0x015e) 0 | `0x00857980` | Minimap |
| 8 | `g_SaveData + 0x480` = 1 | `0x0112cf10` (derived) | Room flag, after reward |
| 9 | `Native_ControlEnable` (0x005d) | `0x008566b0` | Control on |

The open animation is two motion calls, waits of 30 and 15 frames and two sound calls. Takara 485
has `kind=2` (item), `amount=1`, item ID `0x205e` (Luck Sphere).

Order: Anima bit, reward, room flag (`cloister.rs:319-321`). The room-load entry `w19 e0` reads
`+0x480`; when it is 1 the chest is drawn open and the trigger-entry table points at entry 6. Like
Djose, the body uses a three-branch template (`popb` loaded with `41` here, taking the branch that
sets bit `0x08`; the unused `69` branch would set `0x04`).

### The guard

The guard calls `Native_GetWorkerPos` (0x00a3) on worker 0 (`0xd13b..0xd149`), then tests
`1 && (y < 75)` (`0xd14a..0xd158`). Tidus enters the room at height `y` about 0.1 and the chest
stands at 76. The field's Y grows downwards (lane B38). So from the entrance `y < 75` holds, the
entry ends at once, and the chest does not open. It opens only when Tidus stands at it.

### The entry override

FFXU moves the entry's start past the guard, on the game thread just before the request
(`cloister.rs:1599-1633`, `1385-1417`):

1. Find worker 19's entry-2 slot in the entry table: the worker's block, plus the header's table
   offset, plus 2 times 4 (`cloister.rs:1352-1383`).
2. The slot must read `0xd13b`. If it reads anything else, the action fails and the skip stops
   with reason 6.
3. Write `0xd159`, the first instruction after the guard.
4. Send the request.
5. Put `0xd13b` back when the chest reads as open, or when the skip ends in the same room. If the
   room, the map, the script or the script block changed first, the patch is dropped without
   writing (`cloister.rs:1419-1441`).

`0xd13b` and `0xd159` are offsets into `mcyt0500`'s bytecode block, not FFX.exe VAs. A port needs
the same two numbers for the same script version.

## Where it leaves you

Map 106 (`mcyt0200`, the Great Hall), entrance 1: the top of the stairs. Story 1545 or 1550, as
before. Walking down starts the escape scene (`w35 e1`), which ends with story 1557 and map 153
(`mcyt0000`, entrance 1). No battle in between (lanes B268 and B301). Result line with choice 1:
`Prize taken: Luck Sphere · Trial skipped`.

## How it was verified

- Lane B38 (2026-12-05), with the old steps `w35 e4` then `w45 e4` and done value 1550: room 239
  to 80, story 1545 to 1550, `+0xc5c` `0x07 -> 0x0f`, `+0x480` = 1, items 39 to 40, prize Luck
  Sphere, override active and restored. Superseded.
- Lane B268 (2026-12-13), the way out. Choice 1 from the room at 1545: `239 -> 106`, `+0xc5c`
  `0x07 -> 0x0f`, room flag set, "Prize taken: Luck Sphere · Trial skipped". No offer at 1530.
  On build 153 the check failed with the offer shown at 1530. That was the bug.
- Lane B301 (2026-12-14, landed `1a4a3cd98`), two fixes. After the Seymour fight the offer did
  not show: a stale battle-window flag was read as an open menu. And `w35 e4` with done value
  1550 was wrong: the bridge breaking starts the trial. Live lines, the reviewer's and then the
  second test box's:
  - `prize ok: room 239->106 story 1550->1550 bits 0x07->0x0f`
  - `room 239->106 story 1545->1545`
- Native tests: `macalania_entry_pc_override_patches_verifies_and_restores_safely`
  (`cloister.rs:1882`), `macalania_entry_pc_override_restores_when_skip_stops_in_same_room`
  (`1940`), `maybe_restore_entry_patch_guards_relocation_and_non_ctrl0_context` (`2005`),
  `macalania_way_in_is_not_unfinished_and_way_out_is` (`2101`),
  `macalania_skips_from_both_1545_and_1550_via_great_hall_exit` (`2128`),
  `macalania_way_in_refuses_a_skip_and_leaves_no_record` (`2216`), and the dual-flag test
  (`1813`, Macalania case at `1830`).
- EditMode tests: `OfferShowsAfterBattleWithStaleBattleWindowAcrossAllSixCloisters` and
  `OfferFollowsLiveStateAcrossCutsceneNameEntryMenuAndF7` (`CloisterSkipTests.cs:269`, `316`).
- Owner checks 249 and 269 are open: no result yet. Check 35 (done, 2026-12-14) covers the Anima
  bit.

Notes that older sources give, and this page does not follow: lane B38's research table and lane
B33's brief (steps `w35 e4` then `w45 e4`, done 1550); lane B268's report table (done 1550, `w35 e4`
and `w44 e4`). The [ffx-wasm note](../upstream/ffx-wasm-cloister-skip.md) has been updated to mark
its B38 Macalania run superseded by B268/B301.

## Addresses

- Room flag: `g_SaveData + 0x480` (`0x0112cf10`, derived), u8, value 1.
- Anima bit: `g_SaveData + 0xc5c` bit `0x08`. Ice bridge: `g_SaveData + 0x486` (`0x0112cf16`,
  derived). Fade bytes: `+0x11`, `+0x12`.
- `AtelRegistSignal` `0x0086e990`. `Native_GetWorkerPos` `0x00856e20`.
- `0xd13b`, `0xd14a`, and `0xd159` are offsets into `mcyt0500`'s bytecode block, not FFX.exe VAs.
- Not listed: scene-only presentation natives (motion, sound).
