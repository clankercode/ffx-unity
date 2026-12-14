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
| 82 | `djyt0100` | Where developer save 46 starts (story 971); `w40 e4` jumps to map 81 ent 0 |
| 81 | `djyt0300` | Djose Temple Great Hall; `w40 e4` jumps to room 214 entrance 0 |
| 214 | `djyt0600` | The Cloister of Trials |
| 90 | `djyt0700` | The next room (Antechamber); story goes to 1000 (`w21 e3`), then Ixion |

Entrances: room 214 is entered only at entrance 0 from map 81 (`djyt0300 w40 e4`). Developer save
46 (map 82, story 971) reaches room 214 via map 81 (`CloisterSites.cs:43`, lane B38). The skip
lands at map 90, entrance 1.

## Preconditions

- The offer and the start need room 214, `g_CurrentMapNo` 214 and story 0 to 997.
- Entering the room raises a story below 995 to 995 (`cloister.rs:2161`). 971 and 995 are in the
  window, and so are 996 and 997 by the rule.
- 998: solved. No offer, even before leaving the room (`cloister.rs:2164`). 1000 and a revisit at
  2970: no offer (`cloister.rs:2165-2166`).

The refusals are the common ones ([README](README.md), sections 2 and 4).

## Completion entries

Step 1 is `djyt0600 w6 e6`, requested as `AtelRegistSignal(0xffff, 6, 0, 1, 6)`. One save write:

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `Native_ChrSetBodyHit` (0x500f) 0; `Native_ChrFadeAlpha` (0x5033) | `0x00a78da0`, `0x00a79ea0` | Pedestal visual |
| 2 | If story < 998: story = 998 | `g_SaveData + 0xbec` | The story value |

Step 2 is `djyt0600 w66 e4`, requested as `AtelRegistSignal(0xffff, 66, 0, 1, 4)`:

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `Native_0100_SndSepVolumeTranslate` (0x0100) | `0x00860460` | Sound fade |
| 2 | `Native_SetMapFadeFrames` (0x00bb) 15 | `0x008596b0` | `g_SaveData + 0x12 = 15` |
| 3 | `Native_SetMapFadeType` (0x00bc) 0 | `0x00859590` | `g_SaveData + 0x11 = 0` |
| 4 | `Native_MapChange` (0x0011) (90, 1) | `0x008581c0` | Map 90, entrance 1 |

The second step waits for the first: the story must be 998 or more (`cloister.rs:192-195`,
`1188-1195`).

In map 90, `djyt0700 w21 e1` leads on to story 1000 (`w21 e3`, label `l5`) and the Ixion scene,
then map 91 (`djyt0800`, lane B38).

Note on `g_SaveData + 0x47a` (`st0 +0x28e`, `v3` in `djyt0600`): `djyt0600` is the only script in
`dj/` that references this byte. `w0 e0` clears it to `0` on room entry (non-zero debug branches
set it to `1`); during normal puzzle play `w44 e5` sets it to `1` when opening the first-room door,
and workers `w22`, `w50`, and `w51` read it to disable the first-room pedestal triggers. No other
script reads it, so the skip leaves it untouched.

## Destruction Sphere chest: `djyt0600 w24 e2`

Requested as `AtelRegistSignal(0, 24, 0, 2, 2)`.

Guard at the start (verified in `djyt0600.ebp` bytecode): entry starts at code offset `0xbac7`,
calling `Native_GetWorkerPos` (0x00a3, VA `0x00856e20`) on worker 0 (`0xbac7..0xbad5`), followed at
`0xbad6..0xbae4` by `0 && (y < 75)`. The constant `0` makes the test always false, so `popa_jz`
always jumps to `0xbae5` and runs the chest body.

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `Native_ControlDisable` (0x005e) | `0x008567c0` | Control off |
| 2 | `req0` worker 0 entry 39; open animation | `0x00867230` (`req0`) | Lid opens |
| 3 | Bit `0x04` set in `g_SaveData + 0xc5c` | `0x0112d6ec` (derived) | Anima bit, before reward |
| 4 | `Native_015b_GiveEventReward` (0x015b) (1, 484) | `0x0085a8a0` | Takara 484 (`0x2059`): Magic Sphere |
| 5 | `req0` worker 0 entry 40 | `0x00867230` | Helper request |
| 6 | Opcode `0x79`: trigger-entry kind 0 to entry 6 | `0x00870d30` | Opened chest's entry |
| 7 | `Native_015e_MinimapSetForceDraw` (0x015e) 0 | `0x00857980` | Minimap |
| 8 | `g_SaveData + 0x47f` = 1 | `0x0112cf0f` (derived) | Room flag, after reward |
| 9 | `Native_ControlEnable` (0x005d) | `0x008566b0` | Control on |

The open animation is two motion calls, waits of 30 and 15 frames and two sound calls. Takara 484
has `kind=2` (item), `amount=1`, item ID `0x2059` (Magic Sphere).

Order: Anima bit, reward, room flag (`cloister.rs:296-297`). The room-load entry `w24 e0` reads
`+0x47f`; when it is 1 the chest is drawn open and the trigger-entry table points at entry 6.

The entry shares a three-branch template with Macalania (`popb` loaded with `69` here): branch `69`
sets bit `0x04`, unused branch `41` sets bit `0x08`, and a third unused branch sets no bit. A port
that jumps into the middle of this entry instead of running from its start could pick the wrong
branch.

## Where it leaves you

Map 90 (`djyt0700`), entrance 1; story 998. Then `w21 e1` runs: story 1000 and the Ixion scene. No
battle starts on arrival (lane B38's runs). Result line with choice 1:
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
- In-room door flag (unused by skip): `g_SaveData + 0x47a` (`0x0112cf0a`, derived), u8.
- Anima bit: `g_SaveData + 0xc5c` bit `0x04`. Fade bytes: `+0x11`, `+0x12`.
- `AtelRegistSignal` `0x0086e990`. `Native_GetWorkerPos` `0x00856e20`.
- `0xbac7`, `0xbad6`, and `0xbae5` are offsets into `djyt0600`'s bytecode block, not FFX.exe VAs.
- Not listed: scene-only presentation natives (motion, sound).
