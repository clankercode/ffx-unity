review blitz-ui-s1: land with follow-ups
af466370

Independent review of B154 `blitz-ui` slice 1 (original commit `c5642cc1`, merged with `ffxu-dev` at `eede4788`). Five real bugs were found and fixed in one commit each (`eee87c3e`..`af466370`); all checks pass.

## Findings and fixes

1. **High — Blitzball holder tags still drew a full `.ui-panel` box** (`Runtime/UI/MessageView.cs:440,569,686`, `Runtime/UI/Resources/ffxu.uss:30-42`) — **Fixed in `6ef13145`**.
   - In `c5642cc1` (and `.scratch/blitz-ui-s1/lane-sheet-choices.png`), `w4`/`w5` (`a3`, `kind == 1` `yiWindowDrawPop`) kept `.ui-panel`'s dark background, borders, and 26 px vertical / 20 px right padding. That broke the owner's request ("no box around the player's name, just free text"), caused adjacent tags (`y=60` and `y=85`, 43.3 px apart at 720p) to overlap vertically, and hid the leading `HP` digits on the stat strips.
   - Fix: `MessageView.IsFreeText` matches blitzball `a3` pop windows (`kind` 1 or 2, 0 options) and toggles `.ui-free-text` (transparent background, zero border, `0 18px 4px 2px` padding to clear `HP` digits, bold white text with `1.5px` `#081822` outline and dark drop shadow). Verified readable over the pool in both Remastered and Classic looks; added EditMode tests.

2. **High — Shared `MessageView` applied corner anchors outside blitzball, and `a4` encounter log clipped the 5th Breakthrough option** (`Runtime/UI/MessageView.cs:400-426,565-568,740,780`) — **Fixed in `eee87c3e`**.
   - `c5642cc1` set `PointAnchor = frame.Anchor` for all non-battle windows, risking moving any non-blitzball field window with an unset/zero or corner anchor byte. Meanwhile, blitzball's `w6` encounter log (`at 38,343 a4`) fell back to `Anchor` (`y/448 - size.y - 16`), sitting ~170 px too high and cutting the 5th option of `Breakthrough` in half (`lane-sheet-choices.png` row 2 col 2).
   - Fix: gate `PointAnchor` on `IsBlitzEvent(snap.World.Event)` so non-blitzball windows never move; add `AnchorPoint` / `IsBlitzAnchor` (0..4) honouring `a4` centre on the 512x416 grid in blitzball; reset `PointAnchor`/`_tight` on `HideNow`; guard `IsBlank(null)`. Added EditMode tests across 4:3, 16:9, and 21:9.

3. **High — `OnePick` stayed latched across fast close and `MenuList` carried stale row intent across in-place menu swaps** (`Runtime/UI/MessageView.cs:449-478,554-560,598,675-678,743`) — **Fixed in `90229b8a`**.
   - When a window vanished straight to state 0 (`m.State == 0` / `HideNow`), `OnePick` never reset `_openText`, so reopening with identical text latched clicks for 1.5 s. When the game swapped rows in place on the same `m.Window` (e.g. Action Commands -> Pass Targets), `MenuList.Present(..., m.Window)` kept `_scope == m.Window` and left any pending `_intent` alive to click a stale row in the new menu.
   - Fix: `OnePick.Reset` on disappearance/hide, `OnePick.Opening` generation tracked before `Present`, and `w.Scope = (Id << 20) ^ (Pick.Opening & 0xFFFFF)`. Added EditMode tests for double click, click while opening (`state == 1`), close+reopen same text, in-place swap clearing intent, 1.5 s re-arm, and non-blitz `HoverSelects == true`.

4. **High — `BlitzSelfTest` 20 s stall check could never fire** (`Runtime/SelfTests/BlitzSelfTest.cs:33-47,75,113-116,245`) — **Fixed in `6a968e73`**.
   - Line 151 checked `if (now - lastChange > StallSeconds && s.Update == 0)`, which is always false once one update has run (allowing the test to hang for 172 s on `bltz0201`). Malformed `--blitz-warp=bad` also wrote `0` into `_warpMap` via `int.TryParse`.
   - Fix: remove `&& s.Update == 0`, check `host.Error` and `HasStalled` before skipping null snapshots, validate `ParseWarp` strictly (`map >= 0`), and log `k{Kind}` alongside `a{Anchor}`. Added EditMode tests.

5. **Medium — `BlitzSelfTest` falsely passed on the map 355 tutorial without reaching room 62** (`Runtime/SelfTests/BlitzSelfTest.cs:49-51,123-130,174`) — **Fixed in `af466370`**.
   - `bl/bltz0005` (map 355 tutorial) matched `inBltz`, setting `sawMatch = true`, dropping `--blitz-speed=8` back to `1x`, and letting `--blitz-probe` report `PASS (probe: room 62 seen (bltz event True))` while still in `lchb13` (map 72).
   - Fix: `IsInMatchRoom(map, ev)` requires `map == 62`; `sawMatch`, `sawBltz`, speed drop, and probe pass all require room 62. Added EditMode test.

## Checks

- `tools/unity.sh check`: **PASS** (`FFXU compile ok`) before (`eede4788`) and after (`af466370`).
- `tools/unity.sh test EditMode "MessageText|MessageView|MenuList|Shop|Tutorial"`: **48/48 PASS** before fixes; **53/53 PASS** after fixes (`af466370`, 0 failed, 5.89 s).
- Full EditMode suite (`tools/unity.sh test EditMode`): **2173/2183 PASS**, 0 failed, 10 skipped (`6a968e73`, 27.38 s; only `BlitzSelfTest.cs` + `MessageTextTests.cs` changed in `af466370`, verified by 53/53 filtered run).
- `tools/unity.sh build linux64`: **PASS** (`Succeeded (0 errors)`) at `af466370`.
- `tools/xleft.sh sweep 7 15 27` (on x-left): **3/3 PASS exact** (`7: mean=9.333`, `15: mean=6.897`, `27: mean=6.667`; 3 exact map/update matches, 3/3 within 12/255).
- Live `--selftest-blitz` on x-boss hidden (`--devsave=24 --language=en --assume-focus --mute --blitz-warp=62,0 --blitz-warp-story=440 --blitz-speed=8 --blitz-probe --blitz-seconds=110`):
  - Remastered 16:9 (`1280x720`): **PASS**, `0` exceptions/errors (`u691..u2632` in room 62 `bl/bltz0000`, `a0 k0` choices, `a3 k1` free-text names, `a4 k1` encounter log).
  - Classic 16:9 (`--look=classic`, `1280x720`): **PASS**, `0` exceptions/errors.
  - Remastered 4:3 (`1024x768`): **PASS**, `0` exceptions/errors.
  - Remastered 21:9 (`2560x1080`): **PASS**, `0` exceptions/errors.
  - Note: x-left GPU picture runs were cancelled per lead direction due to a ~20–25 min exclusive benchmark queue; x-boss Radeon/Vulkan hidden runs cover 16:9, 4:3, 21:9, and both looks.
- Non-blitzball message self-tests on x-boss hidden:
  - `--selftest-message-fade --language=en --assume-focus --mute` (New Game choice prompts): **PASS** (`4 choice window(s) opened and closed; largest opacity step 0.16`, `0` exceptions/errors).
  - `--selftest-tutorial-text --devsave=24 --tutorial-watch=20 --language=en --assume-focus --mute` (field dialogue in `lchb13`): **PASS**, `panel=(500.0,605.0,280.0x99.0)` on `1280x720` (exact unchanged `Anchor` placement), `0` exceptions/errors.
- IL2CPP & C# 9 audit: clean (no runtime reflection/emit, no P/Invoke delegates added, C# 9 syntax only, zero per-frame allocations in `MessageView.Tick` and `MenuList.Pump`).
- Privacy check: `python3 -I tools/check-privacy.py` clean on every commit.

## Pictures kept under `.scratch/`

- `.scratch/blitz-ui-s1/lane-sheet-choices.png` (pre-fix reference sheet from `c5642cc1`)
- `.scratch/blitz-ui-s1/shots/remastered-16x9-breakthrough.png` (free-text `Datto`/`Doram`, Breakthrough menu, bottom-left encounter log)
- `.scratch/blitz-ui-s1/shots/remastered-16x9-action.png` (Action Commands, free-text `Doram` over radar ring)
- `.scratch/blitz-ui-s1/shots/remastered-16x9-pass.png` (Pass targets, free-text `Datto`/`Tidus` aligned left of `82HP`/`132HP`)
- `.scratch/blitz-ui-s1/shots/classic-16x9-breakthrough.png` (Classic look, Breakthrough + free-text names + encounter log)
- `.scratch/blitz-ui-s1/shots/classic-16x9-swim.png` (Classic look, free-text `Abus` left of `128HP` + encounter log)
- `.scratch/blitz-ui-s1/shots/remastered-4x3-breakthrough.png` and `remastered-4x3-pass.png` (4:3 `1024x768`, no clipping)
- `.scratch/blitz-ui-s1/shots/remastered-21x9-breakthrough.png` and `remastered-21x9-pass.png` (21:9 `2560x1080`, no clipping)

## Owner-check text

Play the Luca blitzball match (e.g. from your locker-room save, or `--devsave=24` into the match): confirm Breakthrough, Action Commands, and Pass target windows are crisp and unclipped in the top-left, the encounter log sits cleanly in the bottom-left without covering the choice rows, player names beside the right-hand stat bars render as outlined free text with no box around them (in both Remastered and Classic looks), hovering a blitzball choice row does not move the game's cursor, and clicking confirms once without double-picking into the next menu.

## Notes for slice 2 and follow-ups

- **4:3 and 21:9 alignment with the game's 2D stat strips**: `Ui2dOverlayPass` projects the game's 2D stat strips inside a centred 16:9 design frame, whereas `MessageView` anchors across full `SafeArea` width/height. At 4:3 the free-text names sit slightly above the stat strip rows, and at 21:9 they shift rightward over `HP`/`EN` (still readable without a box). Slice 2's native blitzball HUD drawn in `SafeArea` resolves this cleanly.
- **Halftime (`map 212`, `bl/bltz0201`)**: `bltz0201` opens `w0` with `mode 0x0` and no `choice` flag; `BlitzSelfTest` now fails cleanly after 20 s there instead of hanging. Slice 2 should handle halftime, second half, results, and return to room 124.
- **1440p scaling**: `SafeArea` uses `ScaleWithScreenSize` at 1280x720 reference (`Expand`), so 1440p has identical logical layout (`1280x720` / `1707x720`) at 2x SDF DPI; slice 2 can still add a 1440p shot when capturing final HUD stills.
