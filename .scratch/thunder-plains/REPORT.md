ready e89a572df

# B248 thunder-plains: report

Branch `lane/thunder-plains`, 5 commits on eebff4f53: e4d7b8cca (item 2), 39c451dd3 (item 5),
e05fcc90d (item 6), ccb4163ee (clippy), e89a572df (item 3). Fixed: 2, 5, 6. Finding, no change: 4.
Partly done, not working live yet: 3. Not fixed: 1.

## Per item

| # | Item | State | Cause |
| --- | --- | --- | --- |
| 1 | Colour-bar texture flashes (0004, 0006) | not fixed | not found |
| 2 | Lightning dodge drops speed to x1 (0003) | fixed | B163 held x1 for every raw-pad loop |
| 3 | Dodged-strikes counter under the minimap (2356) | partly: UI and API in, reader wrong | see below |
| 4 | Auron's Guard targets only Auron (2354) | the game's own rule | kernel target flag 0x8d |
| 5 | HP label off the top (2357) | fixed | follow labels were never clamped |
| 6 | Multi-part messages run together (0019) | fixed | FFXU ignored code 01 |

### 1. Colour-bar flashes: not fixed
The report says coloured bars "like a test texture" for one frame, often after a battle, at the screen's
edge. Reading only (no pictures were opened): the renderer has no placeholder or debug texture; the
field's animated frames are created and uploaded in one call with a size check
(`Runtime/TextureAnimations.cs:421-426`), and the smooth blend target is always blitted before it is
bound (`TextureAnimations.cs:312-329`). So the class is most likely a texture or render texture that a
draw samples before its first write after a battle return, at 21:9 where more of the map is visible.
What would: a per-draw census in the player (every sampled texture of a frame after a battle return,
with "written since created" tracked at each creation site), run on the owner's Q-72 save.

### 2. Lightning dodge keeps the player's speed: fixed
Cause: `MinigameSpeed` dropped the speed for every raw-pad loop, the dodge included.
Setting `UserSettings.LightningDodgeAtOne` (Settings > Game, "Lightning dodge", default off,
`--lightning-dodge-1x=on|off`); `MinigameSpeed.Effective` (`Runtime/UI/MinigameSpeed.cs:48`) turns
reason 10 into none while it is off. Native gives the dodge its own reason
(`native/ffx-unity-core/src/minigame.rs:104`, `abi/minigame.rs:16`). Other timed scenes on the rule:
raw-pad loops (the Jecht Shot), Overdrive windows, booster maps and magic, game clocks, challenge
loops, patrols, the Bevelle conveyor; blitzball is out since B190 (docs/dev-tools.md:1367-1427).
Proof: `MinigameSpeedTests` (8 tests). Not run live (needs a bolt in the run's time).

### 3. Dodge counter: partly done
In: `crate::lightning` (`native/ffx-unity-core/src/lightning.rs:38`), `ffxu_lightning_record`
(`abi/lightning.rs:13`), `FfxGame.Lightning()` (`Interop/FfxGame.Lightning.cs:28`), mod API 9
(`ffxu.state.lightning`, anchor `under_minimap`; `Runtime/Modding/ModHost.Api9.cs:15`,
`ModHost.cs:528,968`, `ModWindows.cs:96,162-190,204`), the bundled mod
`StreamingAssets/mods/lightning-dodges` (window in kami00 and kami03 only, redrawn on change) and
docs/modding.md (API version 9). Tests: native 3/3; EditMode ModdingTests 109/109 (3 new).
Live (x-boss hidden, developer save 51, 110 s, `--mods` with a probe mod): both mods load, no
exception, but `known` stays false in kami00. So the reader is wrong: it reads `*0x0112a0a4 + 4N`,
the message system's pointer, which is not the event's variables while no message is open. The event's
`v15/v16/v17/v31` live in the Atel storage the script declares them in (`AtelGetRealVarAdrs`:
storage 0 is the save's script area, others the worker's). The mod is inert until then (it shows no
window). What would: resolve the four variables' storage and offset from the running event's script
block (one native function and its test), then rerun the probe. GC not measured.

### 4. Guard: the game's own rule, no change
The kernel's Guard record has target flag 0x8d (bits 2-3 = 3). The game's `TOBtlMakeTargetGroupBit`
(0x0089_8490) maps that to "the cursor's character alone", and `TOBtlMakeTargetTargetBit` builds a
one-entry list. FFXU shows that list untouched (`native/ffx-unity-core/src/battle.rs:119-126,1020`,
`Runtime/UI/Battle/BattleModel.cs:591-598`), so it narrows nothing. Census of the kernel's 320
commands: the same flag is on Defend, Guard, Sentinel, Copycat, Shield, Boost, Dismiss, Gil, Fight!
and Defense! (all self-only); Mighty Guard is 0x05 (the party). No live run.

### 5. Follow labels stay inside the picture: fixed
`Runtime/Modding/FollowPlacement.cs:46,60` clamps every per-monster label into the safe layer, puts
it below the head when there is no room above, and marks the side with a pin when the monster is
off-screen (a 10 % band at the edge still counts as on). Used by `ModWindows.Follow/PlacePin/HidePin`
(`ModWindows.cs:476,505,533`). Proof: FollowPlacement tests 6/6. Not run live.

### 6. Multi-page messages: fixed
FFXU drew code 01 as nothing. Now `message_text.rs` captures the page the game is on
(`shown_page`, `page_is_whole`: lines 551, 575, used at 800) and `MessageView` starts a new line at
a break inside a text and shows a blinking down-pointing mark when another page follows
(`HasMorePages`, `SetMore`, `ShowMore`). Census: 482 tables, 21,051 messages; 01 in 1,197; `0101`
117; starting with 01: 329. Proof: native message_text 32 tests, EditMode MessagePagesTests 3/3.
Not run live.

## Checks
`tools/unity.sh check` ok at e89a572df; clippy clean; native lightning 3/3; ModdingTests 109/109.
Player built (e89a572df), three x-boss hidden runs (saves 52 and 51): 0 exceptions.
Not run: sweep 7 15 27, full EditMode, live checks for items 5 and 6.

## Owner checks
1. Not fixed. If it shows again, a short clip of it helps most.
2. Thunder Plains at x2 or x4: the speed stays when a bolt falls.
3. Not yet visible: the window is in the build but stays closed.
4. Guard lists only its user, as in the game.
5. A tall or far monster (save 51, `--battle=34,0,0`): the HP label stays inside the picture.
6. Thunder Plains Agency, the counter: one page at a time, a blinking mark while more follows.
