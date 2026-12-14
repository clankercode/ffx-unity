# Besaid Cloister of Trials skip

Part of [the Cloister of Trials skip reference](README.md). Built by lane B33 (landed `e130387`,
2026-12-05, build 038). The Anima bit rule came with lane B38.

| Item | Value | Source |
| --- | --- | --- |
| Trial room (map) | 122 | `cloister.rs:243` |
| Event script | `bsyt0100`; event name `bs/bsyt0100` | `cloister.rs:2152`, `2089` |
| Offer window | Story 0 to 163 | `cloister.rs:245-246` |
| Completion step | `w30 e5`, done at story 164 | `cloister.rs:180-184` |
| Chest | `w16 e2`, Anima bit `0x01`, no room flag | `cloister.rs:248-255` |
| Stall | Worker 0 in entry 53 at level 3, code offset `0x9d8` | `cloister.rs:256-261` |
| Fallback tail | Story 164, map 103, entrance 0, fade 0 and 0 | `cloister.rs:262-267` |

## Rooms

| Map | Script | Role |
| --- | --- | --- |
| 42 | `bsyt0000` | Besaid Temple Great Hall; enters room 122 at entrance 0 (`w34 e2`, `w51 e4`) |
| 84 | `bsyt0001` | Alternate Great Hall event; enters room 122 at entrance 0 (`w31 e4`) |
| 122 | `bsyt0100` | The Cloister of Trials |
| 103 | `bsyt0500` | The next room (Antechamber); Valefor joins (`Native_PartyAdd`), story 170 |

Entrances: room 122 is entered at entrance 0 from map 42 and map 84. The skip lands at map 103,
entrance 0. (Map 103 is `bsyt0500` in `eventid.bin`; `bsyt0300`, named in an older lane note, is
map 146.)

## Preconditions

- The offer and the start need room 122, `g_CurrentMapNo` 122 and story 0 to 163.
- In play the first visit is at story 162 (`cloister.rs:2152`). The save the owner used for the
  check was at 162 too.
- No offer in other rooms, whatever the story: not in room 42 at story 154 (lane B33). No offer
  on a revisit at story 2970 (`cloister.rs:2155`).
- Developer saves 8 and 9 are at story 134 and 200. The room is reached from story 154 to 163, so
  no walk from a devsave reaches it. A test needs a save pack made in the room
  (`CloisterSites.cs:12-13`, `41`).

The refusals are the common ones ([README](README.md), sections 2 and 4).

## Completion entry: `bsyt0100 w30 e5`

Requested as `AtelRegistSignal(0xffff, 30, 0, 1, 5)`. Calls that change game state, in order:

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `Native_ControlDisable` (0x005e) | `0x008567c0` | Control off |
| 2 | `Native_0132_WorkerTriggerSetActive` (0x0132) (48, 0) | `0x0085fe30` | Trigger 48 off |
| 3 | `Native_00be_CtrlSetBit7` (0x00be) 0 | `0x00859950` | Clears control flag bit 7 |
| 4 | Scene (`req0` `w0 e53` lv 3, `op_77` wait) | `0x00867230`, `0x00863570` | Ride-down; no save write |
| 5 | `Native_FadeOut` (0x4005) 30 | `0x00a77da0` | Fade to black, 30 frames |
| 6 | `Native_WaitFrames_0000` (0x0000) 30 | `0x0085c4e0` | Wait 30 frames |
| 7 | Story = 164 | `g_SaveData + 0xbec` | The story value |
| 8 | `Native_00be_CtrlSetBit7` (0x00be) 1 | `0x00859950` | Sets control flag bit 7 |
| 9 | `Native_SetMapFadeFrames` (0x00bb) 0 | `0x008596b0` | `g_SaveData + 0x12 = 0` |
| 10 | `Native_SetMapFadeType` (0x00bc) 0 | `0x00859590` | `g_SaveData + 0x11 = 0` |
| 11 | `Native_MapJump` (0x010b) (103, 0) | `0x00858460` | Map 103, entrance 0 |

`Native_MapJump` and `Native_MapChange` both end in `TkSetEventJump` (`0x0088ea60`), the function
the fallback calls too.

### The stall

Requested while the puzzle is unsolved, `w30 e5` queues `w0 e53` at level 3 (`req0`) and waits on
it (`op_77`). `w0 e53` (starts at code offset `0x975`) turns off ground mode, places Tidus at
`(-19.15, 174.24, -150.49)`, sets arrive radius `0.0`, starts a 117-frame move down to
`(-19.15, 209.15, -150.49)` (`Native_MoveStart`, `0x0018`, at `0x9d5`), and blocks at code offset
`0x9d8` on `Native_MoveWait` (`0x001a`, VA `0x008579a0`). Without the solved pedestal state the
move never finishes, so worker 0 stays in entry 53 at level 3, `pc = 0x9d8` (`cloister.rs:256-261`)
and `w30 e5` never reaches step 5.

When the stall rule fires ([README](README.md), section 5), FFXU executes the fallback tail in
order (`cloister.rs:1646-1661`): `TkSetEventJump(103, 0)`, then writes story 164 (only if lower),
then writes fade bytes `0, 0` (`g_SaveData + 0x11`, `+0x12`). The fallback is the normal path:
every run recorded in the lane notes used it.

## Destruction Sphere chest: `bsyt0100 w16 e2`

Requested as `AtelRegistSignal(0, 16, 0, 2, 2)`. No position guard.

| # | Call | VA | Effect |
| --- | --- | --- | --- |
| 1 | `Native_ControlDisable` (0x005e) | `0x008567c0` | Control off |
| 2 | `req0` `w19 e32`, `w0 e25`, `w0 e58`; open animation | `0x00867230` (`req0`) | Walk-up, lid |
| 3 | `Native_015b_GiveEventReward` (0x015b) (1, 15) | `0x0085a8a0` | Takara 15 (`buki_get #5`): Rod of Wisdom |
| 4 | `req0` worker 0 entry 59 | `0x00867230` | Helper request |
| 5 | Opcode `0x79`: trigger-entry kind 0 to entry 6 | `0x00870d30` | Opened chest's entry |
| 6 | `Native_015e_MinimapSetForceDraw` (0x015e) 0 | `0x00857980` | Minimap |
| 7 | Bit `0x01` set in `g_SaveData + 0xc5c` | `0x0112d6ec` (derived) | The Anima bit |
| 8 | `Native_MapSpriteWait` (0x8004) 48; `req0` `w19 e33` | `0x0091af60`, `0x00867230` | Effect wait, short scene |
| 9 | `Native_ControlEnable` (0x005d) | `0x008566b0` | Control on |

The open animation is two motion calls, waits of 5, 30 and 15 frames and two sound calls. Takara
15 has `kind=5` (equipment), `amount=1`, `buki_get` index `5` (`0x0005`, Yuna weapon: Rod of
Wisdom).

Order: the bit is written after the reward call. There is no room flag. The room-load entry,
`w16 e0`, reads the bit itself and then sets the trigger-entry table to entry 6. So FFXU reads
"open" from the Anima bit alone (`cloister.rs:510`).

## Where it leaves you

Map 103 (`bsyt0500`), entrance 0; story 164. No battle starts on arrival (lane B33's runs). The
Valefor scene plays in that room, adds Valefor (`Native_PartyAdd`), writes story 170, and jumps to
map 42 (`bsyt0000`, entrance 1). Result line: `Prize taken: Rod of Wisdom · Trial skipped` with
choice 1, `Trial skipped` with choice 2.

## How it was verified

- Lane B33 (2026-12-05, build 038), on the owner's save `ffx_008-in-cloister` (room 122, story
  162), each choice from a fresh load:
  - choice 1: `+0xc5c` `0x00 -> 0x01`, room 122 to 103, story 162 to 164, the Rod of Wisdom in
    the items, the fallback used;
  - choice 2: `+0xc5c` stays `0x00`, room 103, story 164;
  - choice 3: room 122, story 162, nothing changed;
  - `--cloister-skip=off`: no panel.
- Self-test: `--selftest-cloister=prize|skip|manual|none` (dev builds only;
  `Runtime/UI/Cloister/CloisterSelfTest.cs`). Besaid needs a save pack of the room, or a kept pack
  through the debug launcher's Cloisters tab (`docs/dev-tools.md`).
- Native tests: `room_table_has_all_six_cloisters_and_exact_steps` (`cloister.rs:1738`) and
  `besaid_stall_fallback_triggers_only_on_exact_worker_entry_level_pc` (`cloister.rs:2396`).
- Lane B268 (2026-12-13) ran it again as a stand-in: `122 -> 103`, story 162 to 164, fallback used.
- Owner check 28 (build 038) is open: no result yet. Check 35 (done, 2026-12-14) covers Besaid's
  Anima bit.

## Addresses

- `g_SaveData` `0x0112ca90`. Story: `g_SaveData + 0xbec`, `g_SaveScenario` `0x0112d67c`. Chest
  bits: `g_SaveData + 0xc5c` = `0x0112d6ec` (derived). Fade bytes: `+0x11`, `+0x12`.
- `AtelRegistSignal` `0x0086e990`. `TkSetEventJump` `0x0088ea60`. `Native_MoveStart` `0x00856c30`.
  `Native_MoveWait` `0x008579a0`. The other natives have their VAs in the tables and in
  [README](README.md), section 9.
- `0x975`, `0x9d5`, and `0x9d8` are offsets into `bsyt0100`'s bytecode block, not FFX.exe VAs.
- Not listed: scene-only presentation natives (camera, model, motion, sound, message).
