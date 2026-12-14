# Zanarkand Cloister of Trials skip

Part of [the Cloister of Trials skip reference](README.md). The skip and the chest came with lane
B38 (2026-12-05). Lane B321 (landed `0c1f5f322`, 2026-12-14) moved its end from the Chamber of
the Fayth to the room before the Spectral Keeper fight.

| Item | Value | Source |
| --- | --- | --- |
| Trial room (map) | 320 | `cloister.rs:353` |
| Event script | `dome0700`; event name `do/dome0700` | `cloister.rs:221`, `2447` |
| Offer window | Story 0 to 2774 | `cloister.rs:355-356` |
| Completion steps | `w39 e46` (done at story 2775), then `w42 e4` | `cloister.rs:226-237` |
| Chest | `w32 e2`, Anima bit `0x20`, no room flag | `cloister.rs:358-365` |
| Stall | Story still 2767 and worker 39 not in entry 46 | `cloister.rs:366-370` |
| Fallback tail | Story 2775, map 317, entrance 0, no fade bytes | `cloister.rs:371-376` |

## Rooms

| Map | Script | Role |
| --- | --- | --- |
| 316 | `dome0100` | The dome's first room; developer save 98 starts here (story 2767) |
| 320 | `dome0700` | The Cloister of Trials |
| 317 | `dome0200` | The Spectral Keeper fight |
| 318 | `dome0300` | The Chamber of the Fayth |

Entrances (all scripts that jump to map 320):

- 316 to 320: `dome0100 w26 e4` calls `Native_MapChange(320, 3)` when story is 2775, else
  `Native_MapChange(320, 0)` (lane B321).
- 317 to 320: after Spectral Keeper, `dome0200 w11 e2` returns via `Native_MapJump(320, 1)`.
- 318 to 320: walking back out of the Chamber of the Fayth, `dome0300 w18 e4` calls
  `Native_MapChange(320, 1)`.
- The skip lands at map 317, entrance 0.

Arrival: `dome0100 w17 e4` plays the arrival scene and writes story 2767.

## Preconditions

- The offer and the start need room 320, `g_CurrentMapNo` 320 and story 0 to 2774. The first visit
  is at 2767 (`cloister.rs:2181`).
- 2775: the puzzle is done. No offer, even before the boss (`cloister.rs:2182`). 2780, 2785 and a
  revisit at 2970: no offer (`cloister.rs:2183-2185`).
- The fallback fires only while the story is exactly 2767. At another value in the window the
  skip would wait until the player leaves or presses Esc. In play 2767 is the only unsolved value.

The refusals are the common ones ([README](README.md), sections 2 and 4).

## Completion entries

Step 1 is `dome0700 w39 e46`, requested as `AtelRegistSignal(0xffff, 39, 0, 1, 46)`. It is the
entry the sixth solved pattern runs. It tests the script variable `v15`, the number of solved
patterns.

When `v15` is 6:

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | Camera, motion blur, waits of 40 and 100 frames | `0x0085c4e0` (wait) | Presentation |
| 2 | Sound 85074; `FpRun` calls; `WaitFrames` 120 | `0x0085c4e0` (wait) | Presentation |
| 3 | `req0` `w8 e9`; `reqe0` `w38 e7`, `w38 e27` | `0x00867230`, `0x008673d0` | Helper requests |
| 4 | `v15` = 7, `v8` = 6 | Script variables | Puzzle state |
| 5 | `Native_0133_WorkerTriggerSetActive` (0x0133) (54, 0) | `0x00860290` | Trigger 54 off |
| 6 | `reqe0` `w9 e11` (Save Sphere on), `w38 e12`, `w38 e13` | `0x008673d0` | Save Sphere + helpers |
| 7 | Story = 2775 | `g_SaveData + 0xbec` | The story value |

When `v15` is not 6, the entry runs `reqe0` `w38 e7`, `w38 e27`, `w38 e12`, resets its pattern
variables (`v19`, `v8`, `v16`, `v20` to `v23`) to 0, and ends with no story write. That is what a
request from the entrance does: nothing that moves the skip on.

Step 2 is `dome0700 w42 e4`, the doorway to the boss room, requested as
`AtelRegistSignal(0xffff, 42, 0, 1, 4)`. It acts only at story 2775:

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `Native_ControlDisable` (0x005e) | `0x008567c0` | Control off |
| 2 | `reqe0` worker 0 entry 10 | `0x008673d0` | Helper request (waited) |
| 3 | `Native_0132_WorkerTriggerSetActive` (0x0132) (43, 0) | `0x0085fe30` | Trigger 43 off |
| 4 | `req0` worker 0 entry 11 | `0x00867230` | Helper request |
| 5 | `Native_SetMapFadeFrames` (0x00bb) 15 | `0x008596b0` | `g_SaveData + 0x12 = 15` |
| 6 | `Native_SetMapFadeType` (0x00bc) 0 | `0x00859590` | `g_SaveData + 0x11 = 0` |
| 7 | `Native_MapChange` (0x0011) (317, 0) | `0x008581c0` | Map 317, entrance 0 |
| 8 | `end` | | |

At any other story the entry runs helper requests only and sets trigger 43 off and on again. No
map change. The second step waits for story 2775 (`cloister.rs:1188-1195`).

### The stall

With the puzzle unsolved, step 1 changes nothing and the story stays 2767. The stall rule
(`cloister.rs:636-644`): story exactly 2767, and worker 39 is not running entry 46. After the
waits of [README](README.md) section 5 the fallback runs (`cloister.rs:1646-1661`):
`TkSetEventJump(317, 0)`, then story 2775 because it is lower. No fade bytes. Step 2 is never
sent. The fallback is the normal path: the live runs recorded in the lane notes used it.

Known gaps (lane B321):

- No save point between the skip and the boss. The room's Save Sphere (`w9`) is switched on by
  `w9 e11` on a real solve; the fallback path does not run it. (Players can save at `dome0100`'s
  Save Sphere `w15` right outside, or via anywhere-saves.)
- The fallback's cut to map 317 has no fade-out, because `w42 e4` did not run.

## Destruction Sphere chest: `dome0700 w32 e2`

Requested as `AtelRegistSignal(0, 32, 0, 2, 2)`. No guard.

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `Native_ControlDisable` (0x005e) | `0x008567c0` | Control off |
| 2 | `reqe0` `w39 e40`; wait 30; `MinimapSetForceDraw` (0x015e) 1 | `0x008673d0`, `0x00857980` | Helper, minimap |
| 3 | `req0` worker 0 entry 28; open animation | `0x00867230` (`req0`) | Lid opens |
| 4 | `Native_015b_GiveEventReward` (0x015b) (1, 209) | `0x0085a8a0` | Takara 209 (`buki_get #60`): Magistral Rod |
| 5 | `req0` worker 0 entry 29 | `0x00867230` | Helper request |
| 6 | Opcode `0x79`: trigger-entry kind 0 to entry 6 | `0x00870d30` | Opened chest's entry |
| 7 | `Native_015e_MinimapSetForceDraw` (0x015e) 0 | `0x00857980` | Minimap |
| 8 | Bit `0x20` set in `g_SaveData + 0xc5c` | `0x0112d6ec` (derived) | Anima bit, after reward |
| 9 | Wait 20; `reqe0` worker 39 entry 7 | `0x0085c4e0`, `0x008673d0` | Helper request |
| 10 | `Native_ControlEnable` (0x005d) | `0x008566b0` | Control on |

The open animation is two motion calls, waits of 30 and 15 frames and two sound calls. Takara 209
has `kind=5` (equipment), `amount=1`, `buki_get` index `60` (`0x003c`, Yuna weapon: Magistral Rod).

The room-load entry `w32 e0` reads the bit and sets the trigger-entry table to entry 6. No room
flag.

## Where it leaves you

Map 317 (`dome0200`), entrance 0; story 2775. The skip ends when the room changes, before the
battle (`cloister.rs:1007-1024`). Then:

1. `dome0200 w11 e1` (story 2775) runs `w11 e2`: a scene, then
   `Native_014a_SetBattleEndStatus(1281, 0, 20)` and `Native_7002_BtlLabelExe(0x02050000, 1)`.
   That is battle field 517 (`dome02`), formation `dome02_00`: Spectral Keeper (`m129`,
   52,000 HP) and six `m146` (lane B321).
2. After the win: story 2780 and `Native_MapJump(320, 1)`.
3. `dome0700 w33 e1` (story 2780) runs `w33 e2`: the lift scene, the battle results
   (`CT_401D_init` / `Native_MenuOpen_Result`), story 2785, `Native_MapJump(318, 0)`.
4. `dome0300 w12 e1` and `w12 e2` write 2790.

The scene after the win fades to black and opens the battle results. The player presses Confirm,
and the scene goes on to the Chamber of the Fayth. The skip is not offered again.

## How it was verified

- Lane B38 (2026-12-05), with the old skip (step 2 `w33 e2`, fallback to map 318 at story 2785):
  `320 -> 318`, `+0xc5c` `0x1f -> 0x3f`. That skipped the boss. Superseded.
- Lane B321 (2026-12-14), from developer save 98. Live lines:
  - `skip ok: room 320->317 story 2767->2775 bits 0x1f fallback=True result='Trial skipped'`;
  - the battle started in room 317 at story 2775 on `/map/dome/dome02/`, one log entry with
    52,000 HP;
  - choice 1: `+0xc5c` `0x1f -> 0x3f`, the Magistral Rod.
- Self-test (`docs/dev-tools.md`):

  ```
  --devsave=98 --selftest-cloister=skip --cloister-walk=320 --cloister-expect-room=317
  --cloister-expect-story=2775 --cloister-max-story=2779 --cloister-expect-battle=60
  ```

  With `--battle-win` and `--cloister-menu-confirm`: `room 320->318 story 2780->2785`.
- Native tests: `zanarkand_stall_fallback_stops_at_boss_room_317_story_2775`
  (`cloister.rs:2446`), `zanarkand_steps_enter_boss_room_317_and_preserve_prize` (`2490`),
  `zanarkand_stall_needs_a_readable_worker_table` (`2605`).
- EditMode tests: `PostSkipTargetRejectsChamberOfTheFaythAndAcceptsBossRoom`,
  `CheckFlagsRefuseValuesThatWouldOtherwisePassAsNoCheck` and
  `MenuConfirmTapIsDueOnlyWhileAGameMenuOrTheGridIsOpen` (`CloisterSkipTests.cs:371`, `385`,
  `403`).
- Owner check 291 (done, 2026-12-14): "the skip takes you to the Spectral Keeper fight".
- Owner check 35 (done, 2026-12-14): Zanarkand's prize counted for Anima at Baaj.

## Addresses

- Anima bit: `g_SaveData + 0xc5c` bit `0x20`. Fade bytes: `+0x11`, `+0x12`.
- `AtelRegistSignal` `0x0086e990`. `TkSetEventJump` `0x0088ea60`.
- `Native_7002_BtlLabelExe` (0x7002) `0x007a3530`. `Native_014a_SetBattleEndStatus` (0x014a)
  `0x00858740`. `CT_401D_init` (0x401d start) `0x00a78210`; `Native_MenuOpen_Result` `0x00a782a0`.
- Not listed: scene-only presentation natives (camera, motion, sound).
