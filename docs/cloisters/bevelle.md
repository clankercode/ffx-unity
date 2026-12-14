# Bevelle Cloister of Trials skip

Part of [the Cloister of Trials skip reference](README.md). The skip came with lane B33; the
chest and its Anima bit with lane B38 (landed `c142782`, 2026-12-05).

| Item | Value | Source |
| --- | --- | --- |
| Trial room (map) | 306 | `cloister.rs:335` |
| Event script | `bvyt1100`; event name `bv/bvyt1100` | `eventid.bin`, VBF |
| Offer window | Story 0 to 2144 | `cloister.rs:337-338` |
| Completion step | `w56 e4`, no story wait | `cloister.rs:216-220` |
| Chest | `w16 e8`, Anima bit `0x10`, no room flag | `cloister.rs:340-347` |
| Fallback | None | `cloister.rs:348-349` |

## Rooms

| Map | Script | Role |
| --- | --- | --- |
| 182 | `bvyt0400` | Where developer save 71 starts (story 2135); `w15 e4` enters 306 ent 0 |
| 306 | `bvyt1100` | The Cloister of Trials |
| 226 | `bvyt1200` | The next room (Antechamber); `w22 e1` writes story 2145 -> map 227 |
| 227 | `bvyt1300` | Chamber of the Fayth (Bahamut scene follows) |

Entrances: map 182 (`bvyt0400`) is entered at entrance 0 from `bvyt0300 w12 e4` (and returned to
at entrance 1 from `bvyt1100 w55 e4`). Room 306 is entered at entrance 0 from `bvyt0400 w15 e4`
(developer save 71, story 2135; lane B38, `CloisterSites.cs:45`). The skip lands at map 226,
entrance 0. The cloister cannot be entered again later in normal play (lane B38).

## Preconditions

- The offer and the start need room 306, `g_CurrentMapNo` 306 and story 0 to 2144. The first visit
  is at 2135 (`cloister.rs:2177`).
- 2145 and later: done, no offer (`cloister.rs:2178`).
- Choice 2 is final here. The chest is on the way out and the room cannot be entered again. So
  "Skip it" leaves the Anima bit unset for the rest of the save
  ([note](../upstream/ffx-wasm-cloister-skip.md), section 3).

The refusals are the common ones ([README](README.md), sections 2 and 4).

## Completion entry: `bvyt1100 w56 e4`

Requested as `AtelRegistSignal(0xffff, 56, 0, 1, 4)`. Calls that change game state, in order:

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `req0` worker 0 entry 15 | `0x00867230` | Helper request |
| 2 | `Native_FadeOut` (0x4005) 30 | `0x00a77da0` | Fade to black, 30 frames |
| 3 | `Native_WaitFrames_0000` (0x0000) 45 | `0x0085c4e0` | Wait 45 frames |
| 4 | `Native_00e0_SndSepStop` (0x00e0) | `0x00855f60` | Stop sound effect |
| 5 | `Native_WaitFrames_0000` (0x0000) 1 | `0x0085c4e0` | Wait 1 frame |
| 6 | `Native_SetMapFadeFrames` (0x00bb) 0 | `0x008596b0` | `g_SaveData + 0x12 = 0` |
| 7 | `Native_SetMapFadeType` (0x00bc) 0 | `0x00859590` | `g_SaveData + 0x11 = 0` |
| 8 | `Native_MapJump` (0x010b) (226, 0) | `0x00858460` | Map 226, entrance 0 |
| 9 | `end` | | |

No story write. In map 226, `bvyt1200 w22 e1` runs its first-visit branch (`story < 2145`): a
scene, then story 2145, fade bytes `0, 0`, and `Native_010c_MapChangeDefault(227, 0)` into map
227 (`bvyt1300`). Later scenes there advance the story (`2150 -> 2155`) and give Bahamut (lane
B38, lane B321). (A separate later branch at the end of `w22 e1` handles an endgame revisit at
story 2970 and jumps to map 255 `hiku0801`.)

## Destruction Sphere chest: `bvyt1100 w16 e8`

Requested as `AtelRegistSignal(0, 16, 0, 2, 8)`. No guard.

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `Native_015e_MinimapSetForceDraw` (0x015e) 1 | `0x00857980` | Minimap |
| 2 | `req0` worker 0 entry 13; open animation | `0x00867230` (`req0`) | Lid opens |
| 3 | `Native_015b_GiveEventReward` (0x015b) (1, 217) | `0x0085a8a0` | Takara 217 (`0x2055`): HP Sphere |
| 4 | `req0` worker 0 entry 14 | `0x00867230` | Helper request |
| 5 | Opcode `0x79`: trigger-entry kind 0 to entry 6 | `0x00870d30` | Opened chest's entry |
| 6 | `Native_015e_MinimapSetForceDraw` 0; `Native_MapSpriteWait` 83 | `0x00857980`, `0x0091af60` | Minimap; wait |
| 7 | Bit `0x10` set in `g_SaveData + 0xc5c` | `0x0112d6ec` (derived) | Anima bit, after reward |
| 8 | `Native_4006_FadeInWhite` (0x4006) 30 | `0x00a77dc0` | White fade, 30 frames |
| 9 | Sound; `Native_ChrHide` (0x5008) 1 | `0x00a78ac0` | Model 1 hidden |
| 10 | `end` | | |

The open animation is two motion calls, waits of 30 and 15 frames and two sound calls. Takara 217
has `kind=2` (item), `amount=1`, item ID `0x2055` (HP Sphere).

Order: reward, Anima bit. There is no room flag, and the room-load entry does not read the bit
(lane B38). FFXU reads "open" from the Anima bit alone (`cloister.rs:510`). The entry does not
give control back itself.

The room has a second chest, `w17 e7`: takara 102 (`kind=5`, `buki_get #33`, `0x0021`, Kimahri
weapon: Knight Lance). It sets no Anima bit, and the skip does not touch it.

## Where it leaves you

Map 226 (`bvyt1200`), entrance 0. Story 2135 on arrival, 2145 after `w22 e1` (which jumps to map
227 `bvyt1300`). No battle starts on arrival (`docs/dev-tools.md`: "room 306->226, no battle").
Result line with choice 1: `Prize taken: HP Sphere · Trial skipped`.

## How it was verified

- Lane B38 (2026-12-05). Choice 1: room 306 to 226, `+0xc5c` `0x0f -> 0x1f`, HP Sphere, items 49
  to 50. Choice 2: room 306 to 226, `+0xc5c` `0x0f -> 0x0f`
  ([note](../upstream/ffx-wasm-cloister-skip.md), section 3).
- Self-test (`docs/dev-tools.md`):

  ```
  --devsave=71 --selftest-cloister=skip --cloister-walk=306 --cloister-expect-room=226
  ```
- Native tests: `all_six_cloisters_entry_state_table` (`cloister.rs:2149`).
- Owner check 35 (done, 2026-12-14): Bevelle's prize counted for Anima at Baaj.

## Addresses

- Anima bit: `g_SaveData + 0xc5c` bit `0x10`. Fade bytes: `+0x11`, `+0x12`.
- `AtelRegistSignal` `0x0086e990`. `Native_010c_MapChangeDefault` (0x010c) `0x00858610`.
- Not listed: scene-only presentation natives (motion, sound).
