# Kilika Cloister of Trials skip

Part of [the Cloister of Trials skip reference](README.md). The skip came with lane B33; the
chest and its Anima bit with lane B38 (landed `c142782`, 2026-12-05).

| Item | Value | Source |
| --- | --- | --- |
| Trial room (map) | 108 | `cloister.rs:271` |
| Event script | `klyt1000`; event name `kl/klyt1000` | `cloister.rs:2156`, `1828` |
| Offer window | Story 0 to 343 | `cloister.rs:273-274` |
| Completion step | `w37 e4`, no story wait | `cloister.rs:185-189` |
| Chest | `w7 e2`, Anima bit `0x02`, room flag `+0x2b8` bit `0x20` | `cloister.rs:276-285` |
| Fallback | None | `cloister.rs:286-287` |

## Rooms

| Map | Script | Role |
| --- | --- | --- |
| 108 | `klyt1000` | The Cloister of Trials |
| 45 | `klyt1100` | The next room; its script writes story 344, then the Ifrit scene |
| 96 | `klyt0500` | Where developer save 18 starts (story 333) |
| 44 | Not recorded | Between 96 and 108 on the devsave route |

Entrances: the skip lands at map 45, entrance 0. Developer save 18 (map 96, story 333) reaches the
room over map 44 (lane B38; `CloisterSites.cs:42`). The entrance number of room 108 is not
recorded.

## Preconditions

- The offer and the start need room 108, `g_CurrentMapNo` 108 and story 0 to 343.
- The first visit is at story 333 to 342 (`cloister.rs:2156-2158`).
- 344 and later: done, no offer (`cloister.rs:2159-2160`). Nothing else is special here.

The refusals are the common ones ([README](README.md), sections 2 and 4).

## Completion entry: `klyt1000 w37 e4`

Requested as `AtelRegistSignal(0xffff, 37, 0, 1, 4)`.

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `Native_ControlDisable` (0x005e) | `0x008567c0` | Control off |
| 2 | `req0` worker 0 entry 35 | Not looked up | A helper request |
| 3 | `reqe0` worker 25 entry 26 | Not looked up | A helper request |
| 4 | `Native_MapJump` (0x010b) (45, 0) | `0x00858460` | Map 45, entrance 0 |
| 5 | `end` | | |

No story write in this entry. The story is written in the next room: `klyt1100 w19 e7` sets story
344, hands over to worker 20 entry 2 and gives control back. Later entries there run the Ifrit
scene (346, then 348) and add Ifrit (lane B38).

The step has no story to wait for (`done_story: None`, `cloister.rs:188`), so the skip ends when
the room changes (`cloister.rs:1007-1024`).

## Destruction Sphere chest: `klyt1000 w7 e2`

Requested as `AtelRegistSignal(0, 7, 0, 2, 2)`. No position guard.

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `Native_ControlDisable` (0x005e) | `0x008567c0` | Control off |
| 2 | `req0` worker 0 entry 33; the open animation | Not looked up | The lid opens |
| 3 | `Native_015b_GiveEventReward` (0x015b) (1, 19) | `0x0085a8a0` | Takara 19: the Red Armlet |
| 4 | `req0` worker 0 entry 34 | Not looked up | A helper request |
| 5 | Opcode `0x79`: trigger-entry kind 0 to entry 6 | `0x00870d30` | The opened chest's entry |
| 6 | `Native_015e_MinimapSetForceDraw` (0x015e) 0 | `0x00857980` | Minimap |
| 7 | Bit `0x20` set in `g_SaveData + 0x2b8` | `0x0112cd48` (derived) | The room flag |
| 8 | Bit `0x02` set in `g_SaveData + 0xc5c` | `0x0112d6ec` (derived) | The Anima bit |
| 9 | `Native_ControlEnable` (0x005d) | `0x008566b0` | Control on |

The open animation is two motion calls, waits of 30 and 15 frames and two sound calls.

Order: reward, room flag, Anima bit. The room-load entry `w7 e1` reads `+0x2b8` bit `0x20`. When
it is set, the chest is drawn open and the trigger-entry table points at entry 6.

FFXU treats the chest as open only when the Anima bit and the room flag are both set
(`cloister.rs:507-516`; test `cloister.rs:1813`).

## Where it leaves you

Map 45, entrance 0. The story is 344 once `w19 e7` has run, then 346 to 348 in the Ifrit scene.
No battle starts on arrival (lane B38's runs). Result line with choice 1:
`Prize taken: Red Armlet · Trial skipped`.

## How it was verified

- Lane B38 (2026-12-05), from developer save 18, choice 1: room 108 to 45, `+0xc5c`
  `0x01 -> 0x03`, `+0x2b8` bit `0x20` set, prize Red Armlet, speed back to 1×
  ([note](../upstream/ffx-wasm-cloister-skip.md), section 1).
- Lane B301's review (2026-12-14), choice 2 from developer save 18:
  `room 108->45 story 340->340 bits 0x01`.
- The debug launcher's Cloisters tab runs "Warp + skip" here from save 18, with and without the
  sphere (lane B44; `docs/dev-tools.md`).
- Native tests: `dual_flag_chests_wait_for_both_anima_bit_and_room_load_flag`
  (`cloister.rs:1813`) and `all_six_cloisters_entry_state_table` (`cloister.rs:2149`).
- Owner check 35 (done, 2026-12-14): Kilika's prize counted for Anima at Baaj.

## Addresses

- Room flag: `g_SaveData + 0x2b8` (`0x0112cd48`, derived), u8, bit `0x20`.
- Anima bit: `g_SaveData + 0xc5c` bit `0x02`.
- `AtelRegistSignal` `0x0086e990`. The natives of the tables have their VAs in the tables.
- Unknown: the entrance number of room 108; the script name of map 44; the VAs of the natives
  marked "not looked up".
