# Cloister of Trials skips: how each one works

This folder is the reference for FFXU's Cloister of Trials skip. It is written for porting the skip
to another port of the game (`ffx-wasm`) and to a standalone PC mod. You know FFX modding. You do
not need to know FFXU.

- One page per cloister: [Besaid](besaid.md), [Kilika](kilika.md), [Djose](djose.md),
  [Macalania](macalania.md), [Bevelle](bevelle.md), [Zanarkand](zanarkand.md).
- The `ffx-wasm` comparison note:
  [the lane B38/B268/B301/B321 note](../upstream/ffx-wasm-cloister-skip.md), kept in sync with
  this folder (section 12).

`cloister.rs:N` is line N of `native/ffx-unity-core/src/cloister.rs` at commit `325f00e73`
(2026-12-14). `CloisterRules.cs` and `CloisterView.cs` are in
`unity/FFXUnity/Assets/FFXU/Runtime/UI/Cloister/`. Addresses are FFX.exe virtual addresses from
`upstream/ffx-rust/symbols/ffx.sym`.

`w30 e5` means worker 30, entry 5 of the room's event script. A worker is one of the script's actors
or helpers; an entry is a function a signal can start.

## 1. What a skip is

A skip lets the player leave a Cloister of Trials without solving it. Afterwards the game is in the
state a solved trial leaves: the story value, the next room, and with the first choice the
Destruction Sphere's prize and the bit that counts for Anima at Baaj.

FFXU does not solve the puzzle and does not edit the save. It asks the room's own event script to
run the entries a solved trial runs (`cloister.rs:113-134`). The game's own code then writes its
save bytes. Two cloisters need a fallback that writes a few bytes itself (section 5).

The panel offers three choices (`CloisterRules.cs:14-17`):

| Choice | Label | What runs |
| --- | --- | --- |
| 1 | Skip it + Destruction Sphere | The chest entry, then the completion entries |
| 2 | Skip it | The completion entries only; the chest stays closed |
| 3 | Play it myself | Nothing; the panel closes for this visit |

Choice 1 is greyed, with a reason, when the room has no chest entry, when the chest is already
open, or when its request timed out in this visit (`CloisterRules.cs:78-97`). The cursor then
starts on choice 2 (`CloisterRules.cs:100`).

## 2. When the offer shows

All of these hold at once (`CloisterRules.cs:170-208`, `cloister.rs:451-454`):

- The setting is Ask (Settings › Game › "Cloister of Trials"). `--cloister-skip=ask|off` on the
  command line overrides the saved setting (`CloisterRules.cs:31-41`).
- The room number is one of the six trial rooms and `g_CurrentMapNo` equals it.
- The story value is in the room's window: `unsolved_from <= story < done_story`. One rule for
  every cloister; the offer, the start check and the status record all use it (`cloister.rs:446-454`).
- No skip is running, and the panel was not dismissed in this visit. A visit ends when the room
  number changes (`cloister.rs:850-858`).
- The player has control (`g_ScriptContext != 0 && (*g_ScriptContext & 2) != 0`, `cloister.rs:479`)
  and no message window is open, for 0.5 seconds (`CloisterRules.cs:25`).
- Nothing covers the screen: the trial room's scene is loaded and shown, no FFXU menu is open, no
  game menu or name entry is open (`CloisterRules.cs:47-73`).
- The safe rules hold (section 4) and no choice window is open.

The game does not pause while the panel is up (`CloisterView.cs:12-14`). Esc, the mouse's back
button, the pad's East button or the own-mode cancel key pick choice 3. Enter, C, Space, the pad's
South button or the own-mode confirm key pick the highlighted row (`CloisterView.cs:119-188`).

### Playing manually ("Play it myself") and the B139 stuck-input fix

Picking choice 3 ("Play it myself") or dismissing the panel calls `CloisterOfferState.Dismiss` for
the current visit, hides the panel, logs the choice, and sends nothing to the game
(`CloisterView.cs:199-209`, `CloisterRules.cs:151-156`). Leaving and re-entering the room starts a
new visit and shows the offer again if the trial is still unfinished.

Because the panel does not pause the game, `CloisterView.ReadInput` withholds the answering press
so it never leaks to the field: keyboard confirm/cancel/arrow keys call
`GameInput.WithholdUntilReleased(scan)`, and mouse clicks on the panel or gamepad buttons call
`GameInput.BlockHeldInput()` (`CloisterView.cs:142-186`, `GameInput.cs:56-61`).

**Stuck-input bug (lane B139 `cloister-stuck`, landed `b8b67674`; follow-up B306 `c56322770`):**
on build 084, clicking the window and pressing arrows to pick "Play it myself" (or answering a
cloister sphere/pedestal choice window) left walking and pad `Start` working, while `Esc` (PC menu)
and `M` (room map) went dead. Two defects caused it:

1. UI Toolkit keyboard navigation moved focus onto hidden off-screen controls (`TextField`
   `pc-report-input` translated off screen at `-100000`, and hidden `ScrollView` sliders), making
   `FfxuKeys.TextFieldFocused()` true and blocking `Esc` and `M`.
2. `GameInput.BlockHeld()` also added FFXU's own keys (`OwnKey`, including `Escape`) to
   `_blockedKeys` until released.

Fix: `FfxuKeys` rejects and blurs focus on any control not visible on screen
(`ShouldRejectFocus`, `IsElementVisibleOnScreen`, `BlurHiddenFocus`; `FfxuKeys.cs:491-524`,
`658-690`), every hidden panel disables focus recursively (audited across field menu pages in
B306), and `BlockHeld()` skips `OwnKey`s (`GameInput.cs:709-722`). Verified live by
`--selftest-cloister-manual` (`CloisterManualSelfTest.cs`; `docs/dev-tools.md`). Any non-pausing
port overlay must withhold the answering press cleanly, release held-key blocks on every exit path,
and keep hidden UI controls unfocusable.

## 3. How a skip runs

1. The pick calls the native start (`CloisterView.cs:199-236`, `abi/cloister.rs:29-39`). On the
   game thread, at an update boundary, `Machine::start` reads the game again and checks the rule
   of section 2 and the safe rules (`cloister.rs:877-924`, `1479-1501`). A queue failure or
   `STOP_UNSAFE` refusal shows "Skip unavailable right now" (`CloisterView.cs:221-225`,
   `CloisterRules.cs:130`).
2. From then on, once per game update, `observe` reads the game, advances the state machine and
   runs at most one action (`cloister.rs:1530-1595`). It runs inside the game's own update
   (`game.rs:188-214`), so each request lands between two updates. Before an action it reads the
   game a second time and checks the safe rules again (`cloister.rs:1561-1576`).
3. Choice 1 only: one request to the room's chest entry. Then the skip waits until the chest reads
   as open and no message window is open for 300 ms (`cloister.rs:1125-1142`). If the chest has
   not opened 20 seconds after the request, the skip stops and the request is not sent again in
   this visit (`cloister.rs:63-64`, `1145-1168`).
4. The completion entries, one at a time. A step that names a `done_story` is followed by the next
   step only once the story has reached it (`cloister.rs:1186-1207`).
5. The skip ends when the room or map number changes. It is done if the last step was sent, the
   fallback ran, or the story reached the trial's done value. Otherwise the player left first and
   nothing was skipped (`cloister.rs:1004-1024`).

There are three kinds of action:

| Action | Call to the game | Sent for |
| --- | --- | --- |
| Step | `AtelRegistSignal(0xffff, worker, 0, 1, entry)` | Each completion entry (`cloister.rs:1635-1645`) |
| Chest | `AtelRegistSignal(0, worker, 0, 2, entry)` | The chest, once per visit (`cloister.rs:1599-1633`) |
| Fallback | `TkSetEventJump(map, entrance)` | Leaving after a verified stall (`cloister.rs:1646-1667`) |

`AtelRegistSignal` takes `(from, to, kind, level, entry)`. A step goes out with no sender and
signal level 1. A chest goes out with sender 0 and level 2, the level of the chests' check
entries. `TkSetEventJump` takes `(map, entrance)`. The scripts' own map changes end in the same
function.

While a skip runs, FFXU holds the game speed at ×8 and confirms plain dialogue boxes with Enter,
the rule of its cutscene skip (`CloisterView.cs:323-371`, `CutsceneSkip.cs:52`). Esc cancels the
skip (`CloisterView.cs:130-138`). The speed goes back when the skip ends (`CloisterView.cs:248-257`).

Then a result line shows for 5 seconds (`CloisterRules.cs:26`, `111-136`):

| Result | Line |
| --- | --- |
| Done, prize taken | `Prize taken: <item> · Trial skipped` |
| Done | `Trial skipped` |
| Stopped | `Skip stopped: <reason>`, `Skip cancelled` or `Skip unavailable right now` |

## 4. Safe rules: what the game must not be doing

Every request is checked against these rules twice: when the state machine queues it and again on
the game thread just before it runs (`cloister.rs:747-771`, `1561-1576`). `safe_now`
(`cloister.rs:427-435`):

| The game must not be | Read from | Value needed |
| --- | --- | --- |
| Running another event controller | `g_ScriptContext` against `g_AtelCtrlWorks` | Equal |
| Changing map | `g_TkEventJumpRequest` | 0 |
| In battle, or about to be | `g_BtlStatus`, `g_BtlExe` | 0 and 0 |
| In a menu loop, or paused | `g_MovieFading`, `g_PauseOn` | 0 and 0 |
| Showing the Esc menu | `g_FFEscMenu` (`0x00ccc870`) | Null, or `*(+0x70)==0 && *(i32*)(+0xe4)<0` |

`safe_to_act` adds: the same room as when the skip started, `g_CurrentMapNo` equal to it, and the
same event script (`cloister.rs:439-444`). The script is the text after the last `/` of
`g_EventName` (`cloister.rs:554-571`). Every action also needs no choice window. The chest action
needs the same visit and a chest that is not open. The fallback needs the stall state.

A choice window is an open or opening window record in `g_AtelMsgWindows` (bank clamped from
`g_AtelMenuExecStatus` to `0..=1`, 8 windows of `0x2c` bytes) whose flags or mode say so
(`cloister.rs:490-504`): state (u16 at +0x14) 1 or 2, and `flags & 0x0f` nonzero, `flags >> 8`
nonzero or `mode & 0x62` nonzero (flags u16 at +0x16, mode u8 at +0x1d).

If a rule breaks between queueing and running, the action is not sent. The state machine offers
it again on a later update (`cloister.rs:1270-1280`, `1571-1576`).

## 5. What FFXU writes itself

On the normal path: nothing. Every save byte is written by the game's own script code.

Two cloisters have a fallback: Besaid and Zanarkand. In both, the first completion entry does not
bring the story forward when it is requested with the puzzle unsolved. When the skip sees the
trial's exact stall state, it sends the fallback (`cloister.rs:1058-1086`). The fallback executes
in this order (`cloister.rs:154-161`, `1646-1661`):

| # | Write | Besaid | Zanarkand |
| --- | --- | --- | --- |
| 1 | `TkSetEventJump(map, entrance)` | (103, 0) | (317, 0) |
| 2 | Story (`g_SaveData + 0xbec`), only if lower | 164 | 2775 |
| 3 | Map fade type and frames (`g_SaveData + 0x11`, `+0x12`) | 0, 0 | Not written |

The fallback fires only when all of these hold:

- At least one step was sent, and the skip is waiting for a step's story or has sent every step.
- Nothing moved for at least 1 second of wall time and 8 seconds of game time (480 `g_SgVCount`
  ticks) (`cloister.rs:32-33`, `57-60`). "Moved" means the story value, or the entry, signal level
  and code offset of a running worker, changed (`cloister.rs:648-669`).
- The trial's stall state is exact (`cloister.rs:627-646`). Besaid: worker 0 in entry 53 at level
  3 with code offset `0x9d8` (`Native_MoveWait`). Zanarkand: story still 2767 and worker 39 not in
  entry 46.
- It is safe to act.

## 6. Stops

State values (`cloister.rs:83-88`): 0 idle, 1 opening the chest, 2 stepping, 3 fallback, 4 done,
5 stopped. Stop reasons (`cloister.rs:91-99`):

| Reason | Value | When (`cloister.rs`) |
| --- | --- | --- |
| choice | 1 | A choice window opened while the skip ran (`1027-1032`) |
| battle | 2 | A battle began (`1033-1038`) |
| chest timeout | 3 | The chest did not open within 20 s (`1145-1168`) |
| timeout | 4 | 60 s passed with nothing requested yet (`1040-1050`) |
| cancelled | 5 | Esc, or the panel was disposed (`927-953`) |
| unsafe | 6 | Start refused, observer panic, or a failed action (`879-899`, `1530-1537`, `1588-1593`) |
| left | 7 | The player left before the completion entries were sent (`1004-1017`) |

Flags in the status record (`cloister.rs:102-111`): bit 0 prize taken, 1 fallback used, 2 chest
request in flight, 3 chest timed out, 4 player control, 5 a message window is open, 6 a choice
window is open, 7 the chest's room flag is set (or its Anima bit where the room uses the bit).

## 7. Anima at Baaj

Each chest entry sets one bit of the byte at `g_SaveData + 0xc5c`:

| Cloister | Bit | Cloister | Bit |
| --- | --- | --- | --- |
| Besaid | `0x01` | Macalania | `0x08` |
| Kilika | `0x02` | Bevelle | `0x10` |
| Djose | `0x04` | Zanarkand | `0x20` |

The six bits are distinct and together cover `0x3f` (`cloister.rs:1797-1806`). Baaj Temple's script
(`bjyt1000`, map 196) reads only this byte. Six entries, `w33 e2` (Besaid), `w30 e2` (Kilika),
`w31 e2` (Djose), `w34 e2` (Macalania), `w32 e2` (Bevelle) and `w35 e2` (Zanarkand), each test
their bit, light one statue and add one to a counter. When the counter reaches 6, the script sets
bit `0x40` of the same byte and takes the barrier down. No per-room flag is read there (verified in
`bjyt1000.asm`; lane B38).

The owner confirmed it on 2026-12-14: skipping with the Destruction Sphere in every cloister gets
Anima at Baaj (`docs/lanes/OWNER-CHECKS.md`, item 35).

Choice 2 leaves the bit unset. At Bevelle that cannot be made up: the cloister cannot be revisited
and the chest stands on the way out
([note](../upstream/ffx-wasm-cloister-skip.md), section 3).

## 8. The six at a glance

"Ends at" is the map and entrance the skip lands at, then the story there.

| Cloister | Room, script | Offer: story | Steps in order | Chest, Anima bit | Room flag | Ends at | Fallback |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Besaid | 122 `bsyt0100` | 0 to 163 | `w30 e5` | `w16 e2`, `0x01` | none | 103/0, 164 | yes |
| Kilika | 108 `klyt1000` | 0 to 343 | `w37 e4` | `w7 e2`, `0x02` | `+0x2b8` `0x20` | 45/0, 344 | no |
| Djose | 214 `djyt0600` | 0 to 997 | `w6 e6`, `w66 e4` | `w24 e2`, `0x04` | `+0x47f` = 1 | 90/1, 998 | no |
| Macalania | 239 `mcyt0500` | 1542 to 1556 | `w44 e4` | `w19 e2`, `0x08` | `+0x480` = 1 | 106/1, kept | no |
| Bevelle | 306 `bvyt1100` | 0 to 2144 | `w56 e4` | `w16 e8`, `0x10` | none | 226/0, 2145 | no |
| Zanarkand | 320 `dome0700` | 0 to 2774 | `w39 e46`, `w42 e4` | `w32 e2`, `0x20` | none | 317/0, 2775 | yes |

Kilika and Bevelle: the next room's script writes the story after the skip has ended. Macalania:
the story does not change in the cloister. Zanarkand: the fallback is the normal path, and a boss
fight starts in the room the skip lands in.

## 9. Save offsets and FFX.exe addresses

All offsets are from `g_SaveData` (`0x0112ca90`, `cloister.rs:26`).

| Offset | Size | Meaning | Read at |
| --- | --- | --- | --- |
| `+0` | u16 | Room (map) number | `cloister.rs:462` |
| `+0x11`, `+0x12` | u8, u8 | Map fade type, fade frames | `cloister.rs:27`, `1658-1661` |
| `+0x2b8` | u8 | Bit `0x20`: Kilika's chest is open | `cloister.rs:283` |
| `+0x47a` | u8 | Djose in-room first-door flag (unused by skip) | [Djose](djose.md) |
| `+0x47f` | u8 | 1: Djose's chest is open | `cloister.rs:303` |
| `+0x480` | u8 | 1: Macalania's chest is open | `cloister.rs:327` |
| `+0x486` | u8 | Macalania's ice bridge is rebuilt; a real solve writes 1 | `cloister.rs:204-205` |
| `+0xbec` | u16 | Story progress (`g_SaveScenario`) | `cloister.rs:28`, `464` |
| `+0xc5c` | u8 | Bits 0 to 5: the six prizes; `0x40`: Baaj opened Anima | `cloister.rs:29`, `465` |

Globals and functions from `upstream/ffx-rust/symbols/ffx.sym`:

| Name | VA | Used for |
| --- | --- | --- |
| `g_SaveData` | `0x0112ca90` | The save block |
| `g_SaveScenario` | `0x0112d67c` | Story, `g_SaveData + 0xbec` |
| `g_CurrentMapNo` | `0x012fbc40` | The map shown |
| `g_SgVCount` | `0x012fb7f0` | Game time, 60 per second |
| `g_AtelCtrlWorks` | `0x01325ba0` | Event controller work 0 |
| `g_ScriptContext` | `0x01326b28` | Current controller (`*ctx & 2` = player control) |
| `g_AtelMenuExecStatus`, `g_AtelMsgWindows` | `0x01326b82`, `0x01326d70` | Message and choice windows |
| `g_TkEventJumpRequest` | `0x0133084c` | A map change is pending |
| `g_BtlStatus`, `g_BtlExe` | `0x0112a8e0`, `0x0112a8e2` | In battle, battle pending |
| `g_MovieFading`, `g_PauseOn` | `0x01340824`, `0x01340828` | Menu loop, pause |
| `g_FFEscMenu` | `0x00ccc870` | The PC Esc menu pointer |
| `g_EventName` | `0x023cbc60` | The running event's name |
| `AtelRegistSignal` | `0x0086e990` | Steps and chests |
| `TkSetEventJump` | `0x0088ea60` | The fallback's map jump |
| `AtelSetEventJump2` | `0x0086ff40` | What the scripts' map changes call |
| `Native_MapChange` (0x0011) | `0x008581c0` | Script map change (with fade) |
| `Native_MapJump` (0x010b) | `0x00858460` | Script map jump |
| `Native_010c_MapChangeDefault` (0x010c) | `0x00858610` | Script map jump (default fade) |
| `Native_ControlEnable`, `Disable` (0x005d, 0x005e) | `0x008566b0`, `0x008567c0` | Player control |
| `Native_015b_GiveEventReward` (0x015b) | `0x0085a8a0` | Reward; poll `0x0085af70`, result `0x0085b4c0` |
| `Native_SetMapFadeType`, `Frames` (0x00bc, 0x00bb) | `0x00859590`, `0x008596b0` | Fade at a map change |
| `Native_00be_CtrlSetBit7` (0x00be) | `0x00859950` | Besaid's completion entry |
| `Native_0132_`, `0133_WorkerTriggerSetActive` | `0x0085fe30`, `0x00860290` | Triggers off and on |
| `Native_GetWorkerPos` (0x00a3) | `0x00856e20` | The chest height guards |
| `Native_MoveStart`, `MoveWait` (0x0018, 0x001a) | `0x00856c30`, `0x008579a0` | Besaid `w0 e53` stall (`0x9d8`) |
| `Native_015e_MinimapSetForceDraw` (0x015e) | `0x00857980` | Chest minimap hide/show |
| `Native_MapSpriteWait` (0x8004) | `0x0091af60` | Chest effect wait (Besaid, Bevelle) |
| `Native_4006_FadeInWhite` (0x4006) | `0x00a77dc0` | Bevelle chest fade |
| `Native_ChrHide` (0x5008) | `0x00a78ac0` | Bevelle chest hide |
| `Script_OpReq` (0x36), `ReqEw` (0x38) | `0x00867230`, `0x008673d0` | VM `req0`, `reqe0` (`ReqSw` `0x00867570`) |
| `Script_Op79` (opcode 0x79) | `0x00870d30` | Sets worker trigger-entry table |
| `AtelIsSignalQueued` (opcode 0x77) | `0x00863570` | Wait for a queued request |
| `AtelFetchStackInteger` (opcode 0x2b) | `0x0086a000` | Peeks top stack int (index reuse in `v[0] \|= m`) |
| `Native_7002_BtlLabelExe` (0x7002) | `0x007a3530` | Starts a battle |
| `Native_014a_SetBattleEndStatus` (0x014a) | `0x00858740` | What follows a battle |
| `CT_401D_init`, `Native_MenuOpen_Result` (0x401d) | `0x00a78210`, `0x00a782a0` | Game menu open / result |
| `Native_FadeOut` (0x4005) | `0x00a77da0` | Fade to black |
| `Native_WaitFrames_0000` (0x0000) | `0x0085c4e0` | Frame wait |

Derived and non-FFX.exe addresses:

- `ffx.sym` names only `g_SaveData` and `g_SaveScenario` of the save bytes. The other addresses
  are sums: chest bits `0x0112d6ec`, Kilika flag `0x0112cd48`, Djose in-room flag `0x0112cf0a`,
  Djose chest flag `0x0112cf0f`, Macalania chest flag `0x0112cf10`, Macalania ice bridge
  `0x0112cf16`, fade bytes `0x0112caa1` and `0x0112caa2`.
- Script bytecode offsets such as `0x9d8`, `0xbad6`, `0xd13b` and `0xd159` are relative to the
  loaded script's code block in memory, not FFX.exe VAs.
- Presentation-only natives (camera, model, motion, sound, message formatting) are not listed.

## 10. Pitfalls for any port

1. Write order. Djose and Macalania set the Anima bit before the reward call and their room flag
   after it (`cloister.rs:296-297`, `319-321`). The reward call opens a window and waits. A port
   that polls the bit alone moves on while the chest script is still waiting. FFXU needs the bit
   and the room flag, then 300 ms with no message window (`cloister.rs:1125-1142`).
2. Per-room opened flags. Kilika, Djose and Macalania keep a second flag that the room-load entry
   reads to draw the chest open. Besaid, Bevelle and Zanarkand read the Anima bit itself
   (`cloister.rs:109-111`, `507-516`). Setting only the bit leaves a closed chest in the first
   three.
3. Macalania's second quirk: its chest entry starts with a floor test (`y < 75`) and ends at once
   when Tidus is above the chest ([Macalania](macalania.md)). Djose has the same test with a
   constant 0 in front of it, so it never ends there ([Djose](djose.md)).
4. Re-entry. The chest is requested once per visit to the room (`cloister.rs:63-64`,
   `850-866`). A request that timed out is not repeated in that visit. After the room is left and
   entered again, choice 1 is offered again, and greyed if the chest reads as open.
5. Story windows. Macalania is not offered on the way in to Seymour (story 1541 and below) and
   is offered at 1545 and 1550. Its old done value 1550 was wrong: `w35 e4` sets 1550 when the
   ice bridge breaks, which starts the trial (`cloister.rs:202-210`).
6. Zanarkand. The first completion entry needs six solved patterns; with the puzzle unsolved it
   only resets its variables ([Zanarkand](zanarkand.md)). The skip must stop in the boss room
   (317) at story 2775, not in the Chamber of the Fayth (318).
7. Besaid. The completion entry requests `w0 e53`, which blocks at `0x9d8` (`Native_MoveWait`)
   when the puzzle is unsolved ([Besaid](besaid.md)).
8. Story waits. Djose's first step writes the story and its second step changes the map. The
   second must wait for the first (`cloister.rs:190-201`, `1188-1195`).
9. Offer timing. The offer waits for half a second of control with no message window. After a
   battle the game leaves `BTL_WINDOW_OPEN` set. A port must not read that flag as an open menu
   outside battle (`CutsceneSkip.cs:202-208`).
10. Manual play and overlay input (B139). A non-pausing offer panel must withhold the answering
    press cleanly without trapping host hotkeys (`Esc`, `M`) or letting hidden controls steal focus.
11. Choices and battles belong to the player. A choice window or a battle stops the skip.
12. Requests go in between two updates, never during one, and only while the safe rules hold.

## 11. Port checklist: how to verify a port

Compare the game's state after Choice 1 ("Skip it + Destruction Sphere") against this table:

| Cloister | `+0xc5c` bit | Room/ent | Story | Room flag | Prize (`takara` / ID) |
| --- | --- | --- | --- | --- | --- |
| Besaid | `0x00 -> 0x01` | 122 to 103/0 | 162 to 164 | none | `#15`, `buki_get #5` Rod of Wisdom |
| Kilika | `0x01 -> 0x03` | 108 to 45/0 | Kept; room 45 writes 344 | `+0x2b8 & 0x20` | `#19`, `buki_get #6` Red Armlet |
| Djose | `0x03 -> 0x07` | 214 to 90/1 | 995 to 998 | `+0x47f == 1` | `#484`, item `0x2059` Magic Sphere |
| Macalania | `0x07 -> 0x0f` | 239 to 106/1 | Kept (1545 or 1550) | `+0x480 == 1` | `#485`, item `0x205e` Luck Sphere |
| Bevelle | `0x0f -> 0x1f` | 306 to 226/0 | 2135; next room writes 2145 | none | `#217`, item `0x2055` HP Sphere |
| Zanarkand | `0x1f -> 0x3f` | 320 to 317/0 | 2767 to 2775 | none | `#209`, `buki_get #60` Magistral Rod |

The bit values assume earlier cloisters were skipped with Choice 1 (Besaid and Zanarkand use the
stall fallback; Macalania restores entry slot `w19 e2` from `0xd159` back to `0xd13b`). Check all
of these:

1. Choice 1: room, entrance, story, `+0xc5c` bit, room flag, prize added once, game speed restored.
2. Choice 2: same room, entrance and story as Choice 1, `+0xc5c` and room flag unchanged.
3. Choice 3 ("Play it myself"): nothing changes, panel stays hidden for this visit, and host
   hotkeys (`Esc`, `M`) and game controls keep working (B139).
4. Setting Off, or `--cloister-skip=off`: no offer.
5. No offer outside the window: at or above `done_story`, and at Macalania story 1530 (way in).
6. Post-battle offer: after winning a fight (e.g. Seymour), stale `BTL_WINDOW_OPEN` does not hide
   the offer (B301).
7. Re-entering the room after Choice 1: choice 1 is greyed and the prize is not given twice.
8. Zanarkand: ends in room 317 at story 2775 and Spectral Keeper starts; after winning, `w33 e2`
   advances to 2785 and room 318 without re-offering the skip.
9. All six bits: `+0xc5c` is `0x3f`. At Baaj (`bjyt1000`, map 196), all six statues light and the
   script sets `0x40` to lower the barrier to Anima.

## 12. Sources and superseded notes

- Code: `cloister.rs` (table at `240-378`, tests from `1732`), `abi/cloister.rs`,
  `CloisterRules.cs`, `CloisterView.cs`, `CloisterSelfTest.cs`, `CloisterManualSelfTest.cs`,
  `CloisterSites.cs`, `CloisterSkipTests.cs`, `FfxuKeys.cs`, `GameInput.cs`, `CutsceneSkip.cs`.
- Script and data facts: event scripts (`*.ebp` / `ffx-script` disassembly), `eventid.bin`, and
  kernel tables (`takara`, `buki_get`, `item`) from the shipped PC archive, plus `ffx.sym`.
  Presentation-only calls (camera, model, motion, sound, message formatting) are summarised. Every
  save write, fade write, and map change is listed.
- Lane briefs in `docs/lanes/briefs/`: `B33-cloister-skip.md`, `B38-cloister-all.md`,
  `B139-cloister-stuck.md`, `B268-macalania-cloister.md`, `B301-cloister-shiva.md`,
  `B306-cloister-followups.md`, `B321-zanarkand-cloister.md`. Their reports and logs are in
  `.scratch/landed/<lane>/` (not in git).
- The owner's results: `docs/lanes/OWNER-CHECKS.md`, items 28, 35, 131, 249, 269, 280 and 291.
- How to run the checks: `docs/dev-tools.md`, the cloister lines.

Superseded statements in older lane notes that this folder corrects:

- Macalania's steps `w35 e4` then `w45 e4` with done value 1550 (lane B38's research, lane B268's
  report table, lane B33's brief). Now `w44 e4` only, and the window ends at 1557 (lanes B268 and
  B301). `docs/upstream/ffx-wasm-cloister-skip.md` has been updated to mark its B38 Macalania run
  superseded.
- Zanarkand's second step `w33 e2` and a fallback to map 318 at story 2785 (lane B38, lane B301's
  table). That skipped Spectral Keeper. Now `w42 e4` and a fallback to map 317 at 2775 (lane B321).
- Besaid's map 103 script named `bsyt0300` in lane B321's research table; `eventid.bin` and the
  disassemblies confirm map 103 is `bsyt0500` (`bsyt0300` is map 146).
- Lane B301's review calls `op_79` "disabling the chest trigger". The opcode sets the worker's
  trigger-entry table (`ffx.sym`, `Script_Op79`); the chest then uses entry 6, its opened entry.

FFXU words: a lane is one unit of work on its own branch. Landed means merged. A devsave is one of
the game's built-in developer saves, by number. A self-test is a dev-build run that plays by
itself and prints PASS or FAIL. A progress build is a build the owner tries.
