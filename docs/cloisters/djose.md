# Djose Cloister of Trials skip

Part of [the Cloister of Trials skip reference](README.md). The skip came with lane B33; the
chest and its Anima bit with lane B38 (landed `c142782`, 2026-12-05).

| Item | Value | Source |
| --- | --- | --- |
| Trial room (map) | 214 | `cloister.rs:291` |
| Event script | `djyt0600`; event name `dj/djyt0600` | `cloister.rs:2161`, `1829` |
| Offer window | Story 0 to 997 | `cloister.rs:293-294` |
| Completion steps | `w6 e6` (done at story 998), then `w66 e4` | `cloister.rs:190-201` |
| Chest | `w24 e2`, Anima bit `0x04`, room flag `+0x47f` = 1 | `cloister.rs:296-305` |
| Fallback | None | `cloister.rs:306-307` |

## Rooms

| Map | Script | Role |
| --- | --- | --- |
| 214 | `djyt0600` | The Cloister of Trials |
| 90 | `djyt0700` | The next room; the story goes to 1000 there, then the Ixion scene |
| 82 | `djyt0100` | Where developer save 46 starts (story 971) |
| 81 | Not recorded | Between 82 and 214 on the devsave route |

Entrances: the skip lands at map 90, entrance 1. Developer save 46 (map 82, story 971) reaches
room 214 over map 81, at entrance 0 (lane B38; `CloisterSites.cs:43`).

## Preconditions

- The offer and the start need room 214, `g_CurrentMapNo` 214 and story 0 to 997.
- Entering the room raises a story below 995 to 995 (`cloister.rs:2161`). 971 and 995 are in the
  window, and so are 996 and 997 by the rule.
- 998: solved. No offer, even before leaving the room (`cloister.rs:2164`). 1000 and a revisit at
  2970: no offer (`cloister.rs:2165-2166`).

The refusals are the common ones ([README](README.md), sections 2 and 4).

## Completion entries

Step 1 is `djyt0600 w6 e6`, requested as `AtelRegistSignal(0xffff, 6, 0, 1, 6)`. One write:

| # | Call | Effect |
| --- | --- | --- |
| 1 | If story < 998: story = 998 | `g_SaveData + 0xbec` |

Step 2 is `djyt0600 w66 e4`, requested as `AtelRegistSignal(0xffff, 66, 0, 1, 4)`:

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `Native_MapChange` (0x0011) (90, 1) | `0x008581c0` | Map 90, entrance 1 |

The second step waits for the first: the story must be 998 or more (`cloister.rs:192-195`,
`1188-1195`).

In map 90, `djyt0700 w21 e1` leads on to story 1000 (`w21 e3`) and the Ixion scene, then map 91
(lane B38). The room's own script also writes `g_SaveData + 0x47a` on entry. The skip does not
touch it, and its meaning was not looked up.

## Destruction Sphere chest: `djyt0600 w24 e2`

Requested as `AtelRegistSignal(0, 24, 0, 2, 2)`.

Guard at the start: `Native_GetWorkerPos` (0x00a3, VA `0x00856e20`) on worker 0, then the test
`0 && (y < 75)`. The 0 makes the test false, so the entry always goes on. Lane B38 puts the test
at code offset `0xbad6`.

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `Native_ControlDisable` (0x005e) | `0x008567c0` | Control off |
| 2 | `req0` worker 0 entry 39; the open animation | Not looked up | The lid opens |
| 3 | Bit `0x04` set in `g_SaveData + 0xc5c` | `0x0112d6ec` (derived) | The Anima bit, before the reward |
| 4 | `Native_015b_GiveEventReward` (0x015b) (1, 484) | `0x0085a8a0` | Takara 484: the Magic Sphere |
| 5 | `req0` worker 0 entry 40 | Not looked up | A helper request |
| 6 | Opcode `0x79`: trigger-entry kind 0 to entry 6 | `0x00870d30` | The opened chest's entry |
| 7 | `Native_015e_MinimapSetForceDraw` (0x015e) 0 | `0x00857980` | Minimap |
| 8 | `g_SaveData + 0x47f` = 1 | `0x0112cf0f` (derived) | The room flag, after the reward |
| 9 | `Native_ControlEnable` (0x005d) | `0x008566b0` | Control on |

The open animation is two motion calls, waits of 30 and 15 frames and two sound calls.

Order: Anima bit, reward, room flag (`cloister.rs:296-297`). The room-load entry `w24 e0` reads
`+0x47f`; when it is 1 the chest is drawn open and the trigger-entry table points at entry 6.

The entry also holds two more branches, which cannot run from its start: it sets a variable to
69 and then compares it. The branch for 41 sets bit `0x08` instead of `0x04`, and a third branch
sets no bit. A port that jumps into the middle of this entry could pick the wrong one.

## Where it leaves you

Map 90, entrance 1; story 998. Then `w21 e1` runs: story 1000 and the Ixion scene. No battle
starts on arrival (lane B38's runs). Result line with choice 1:
`Prize taken: Magic Sphere · Trial skipped`.

## How it was verified

- Lane B38 (2026-12-05), from developer save 46, choice 1: room 214 to 90, story 995 to 998,
  `+0xc5c` `0x03 -> 0x07`, `+0x47f` = 1, items 27 to 28, prize Magic Sphere
  ([note](../upstream/ffx-wasm-cloister-skip.md), section 1).
- Lane B44: the debug launcher's "Warp + skip (no Destruction Sphere)" passed live in Djose.
- Native tests: `dual_flag_chests_wait_for_both_anima_bit_and_room_load_flag`
  (`cloister.rs:1813`, Djose case at `1829`), `all_six_cloisters_entry_state_table`
  (`cloister.rs:2149`), and the multi-step story wait in
  `choice_2_skips_chest_and_multi_step_waits_for_story_between_steps` (`cloister.rs:2344`).
- Owner check 35 (done, 2026-12-14): Djose's prize counted for Anima at Baaj.

## Addresses

- Room flag: `g_SaveData + 0x47f` (`0x0112cf0f`, derived), u8, value 1.
- Anima bit: `g_SaveData + 0xc5c` bit `0x04`.
- `AtelRegistSignal` `0x0086e990`. `Native_GetWorkerPos` `0x00856e20`.
- Unknown: the entrance number of room 214 from other rooms; the script name of map 81; what
  `g_SaveData + 0x47a` means; the VAs of the natives marked "not looked up".
