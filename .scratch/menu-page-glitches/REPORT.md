ready 94765f735

# B373 menu-page-glitches

## Causes
- **2249 (Status, bigger box for one frame).** The game sets `InSubPage` only at the Status control's waits (4-16 even). On ctrl 7/9/11/13, between two pages, `StatusPage` drew the main Status body: 470 px, against the sub-page's 142-328 px.
- **2251 (Aeons tab strays).** The Aeons window focus lags the control. The driver took a stale place as ready, and its commit hold ended on any change of control, so taps landed between the game's waits. A stray Cancel closed Aeons, and a stray Confirm reached "not enough items". Every stray was a driver re-send.

## Fixes
- `3039195b6`: Aeons taps go out only at the game's own waits (`AeonWaits`). The commit hold ends only on a settled wait. Styled pages hold their last frame (at most 0.25 s) between the game's places.
- `1b6e72764`: `StatusOverdriveState.Settled`. Status keeps the outgoing page until the next wait.
- `94765f735`: self-tests for Next Page (height per frame) and a 20-click tab storm (taps logged with their control).

## Tests that failed first (6 of 11 red, then all green)
`NextPageKeepsTheSubPageOnTheGamesInBetweenStates`, `StatusPanelKeepsItsSizeOnEveryFrameAcrossNextPage`, `TheAeonPlacesTakeInputOnlyAtTheGamesWaitStates`, `TwentyFastTabSwitchesSendNoInputTheGameDoesntWaitFor(6,1)`, `…(6,3)`, `TheAeonsPageKeepsItsLastFrameWhileTheGameMovesBetweenPlaces`.

## Census (every Triangle page)
- (a) Size: Status and Aeons fixed. Overdrive was OK (its bar cursor persists; now pinned by a test). Items, Abilities, Equipment, Customize and Arena draw only settled state.
- (b) Input gates: Status, Items, Equipment and Overdrive use InputReady, Abilities its control, Customize KaizouState, Arena Ready. Only Aeons was broken.

## Live (x-left, devsave 109)
- Status ×1/×3: before FAIL (in-between frames 471/492 px vs 278→328); after PASS, 0 odd frames.
- Aeons storm ×1/×3: before FAIL (10/24, 3/25 taps stray); after PASS (0/23, 0/27).

Pictures (checked myself): before, the Next Page frames show the main body, then an oversized panel. After, each page keeps its own size, and Aeons stays open on Attributes with no notice.

## Cost
One early return per held frame; no allocation, no extra layout.

## Checks
- `tools/unity.sh check`: compile ok.
- EditMode `FieldMenu|StatusOverdrive|AeonsPage|StatusPage|AeonPage|Input|TriangleHeader|ExtraMenus|Overdrive|CharacterRename`: 255/255.
- Sweep `7 15 27`: 3/3 PASS, exact.
- Boxes cleaned.

## Why C#
The bugs sit in the page core (`ExtraStyledPage`, `StatusPage`) and the input driver (`ExtraMenusDriver`). Both read native control state each frame and decide when a tap reaches the game. That timing has to stay in the same frame as the read, so Lua isn't the right place for it.
