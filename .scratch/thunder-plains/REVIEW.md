land with follow-ups
reviewed head 6d0e07692

# B248 thunder-plains: review (Opus, high)

The lane said: items 2, 5 and 6 are fixed, item 4 is the game's own rule, item 3's reader is wrong, and item 1 was not
found. This review fixed item 3 and the cause of item 1. It checked items 2, 4, 5 and 6, and ran 1, 3, 5 and 6 live.

Review commits on top of the lane (3f4e4373c):

- 635e859fe, 93c759052: item 3, the reader and the event.
- d48fb5760: item 5, one allocation per frame removed.
- 1fd288966, 412f42833: item 1, the census and the effect-draw dump.
- f7bb81f9f, 7a6663a35, 6d0e07692: item 1, the fixes.
- 509812fd8: merge of ffxu-dev.

## 1. Colour-bar flashes after battles: fixed (cause found by measurement)

- **Cause.** The bars come from the kami00 mist sheets: effects D159F8/D15B78 and D2C0E8/D2A628, texture 13824. When
  the game grows one of these effect draws (16 → 32 or 736 → 768 vertices), the capture sometimes holds the new slots
  before the game has written them. The vertices are placed, but their UVs and colours are leftover memory:
  - (a) whole-number UVs such as -584 or 1454;
  - (b) colours that look valid, such as (0, 1, 0.25, 1), with UVs inside 0..1, so they pass every per-vertex check.

  Drawn, these were green and purple quads across the screen for one frame, after battles and in the field. One update
  later the same slots hold the mist. The lane's idea, a render texture read before its first write, was ruled out: the
  census logged 143 new textures and 0 re-made, and no sampled render texture was unwritten.
- **Fix (one class, three steps):**
  - f7bb81f9f: a vertex with |UV| ≥ 64 is not drawn (the same limit as R10's falling water). Over 4 runs, 60,376
    drawn vertices had |UV| < 64 and 1,489 were over (1,459 whole numbers). The largest real scrolling UV was about 33.
  - 7a6663a35, `GrowthHold`: a draw that grew since the last update (same key, same n-th draw of it, same texture)
    draws only the vertices it had then, for that one update. A rebuild of the same capture holds the same draws.
  - 6d0e07692: the blend for speeds above 1× kept the whole capture, held slots included. So on the next update (same
    size, matched) the new slots were blended in from their stale colours, one more bar frame at weight 0.196.
    `EffectBlend.Withhold` now marks held slots as never blended from.
- **Live evidence** (owner's Q-72 save q0004, 3440×1440 (21:9), Remastered, 4 battle returns per run, census of
  saturated frames with effect-draw dumps):

  | Run | Rules in the build | Bar frames |
  | --- | --- | --- |
  | census 1-6 | none | 7, 8, 15, 7, 7, 3 |
  | census 7 | UV rule | 6 |
  | census 8 | + GrowthHold | 1 (dump: D2C0E8/D2A628, blend start 0..0.75/0..1/0.25..1, growthHeld=1) |
  | census 9 | + Withhold | 0 |
  | census 10 | + Withhold | 0 |

  Every run: self-test PASS, 4/4 battles, 0 shown loading frames, 0 log errors. I looked at the frames from censuses
  1-8 (`review-pics/`, flipped); each is the mist sheet as bars at the left and right of the cave mouth. Census 9 and
  10 have no flagged frame to look at.
- **Tests:**
  - `UvSet` test, `ADrawsNewVerticesWaitOneUpdate`, `HeldVerticesAreNotBlendedFromByTheNextCapture`.
  - Each fails with its rule removed: 1/1, 1/1 and 1/1 ("withheld vertex 8 starts at its own place").
  - Effects filter "FxCaptureCost|GameFrames|EffectDraw|FallingWater|Underwater": 142/142.
- **Follow-ups:**
  - (a) always-1x (AtOne) draws bypass Build's hold. No bars were seen from them, but they share the class.
  - (b) one D0FD58 UV of 128.58 is dropped by the 64 limit; it looks like a stale slot too, but this was not shown.
  - (c) the hold costs one update (33 ms) of the new part of a growing sheet. It fades in from alpha 0.01, so it
    should not be seen.

## 2. Lightning dodge keeps the speed: fixed (lane), rule checked

- **Review.**
  - Native gives the dodge its own reason, 10 (`minigame.rs`).
  - `MinigameSpeed.Effective` turns reason 10 into "none" unless Settings › Game › "Lightning dodge: Player's
    speed / x1" is set to x1 (default: Player's speed).
  - kami0000 has three raw-pad loops (kami0300 has one); only the dodge loop gets reason 10.
  - The other timed scenes keep their reasons and rules (Jecht Shot, Overdrive, boosters, clocks, conveyor).
- **Tests:** MinigameSpeedTests pass inside the 236/236 run below. Spot-check: with the reason-10 rule broken, its
  tests fail.
- **Not run live:** a bolt does not land reliably within a run's time, and there is no self-test for it. This goes to
  the owner check.

## 3. Dodge counter under the minimap: finished (635e859fe, 93c759052)

- **Cause** (lane): the reader took `*0x0112a0a4`, the message system's pointer, as the event's variables.
- **Fix:**
  - The counters are u16s in the save's script area at +0x210, +0x212 and +0x214 (storage 0), plus a storage-6 run
    word.
  - Each event numbers them its own way: kami0000 v15/16/17/31, kami0300 v17/18/19/30, kami0100 v34/35/36.
  - The reader resolves them through the running event's variable table, as `AtelGetRealVarAdrs` does. Native tests
    use fake memory, and a game-gated test runs against the three event files.
  - The bundled mod read `ffxu.state` on every update: about 530 B a frame, 382 KB per 600 frames. It now gets a
    `lightning` event (mod API 9) that fires only when a counter changes.
  - The window moved below the place-name pill; before, it sat on it.
- **Live:** owner save 2356 in kami00. The window sits under the place name and shows 2/0/2/5. The mods allocate
  0 B over 600 frames once the window is shown (`--mods-alloc-log`). Pictures: `live/item3-*.png`.
- **Checks:** native 537/0/2, clippy 0 warnings, ModdingTests 110/110.
- **Follow-up:** kami0100 is covered by the reader test only; it was not run live.

## 4. Guard targets only Auron: the game's own rule (finding for the owner)

- I read the Guard record in the game's kernel file myself: target flag 0x8d, bits 2-3 = 3.
- `TOBtlMakeTargetGroupBit` (0x00898490) maps that to "the cursor's character alone".
  `TOBtlMakeTargetTargetBit` builds a list of one.
- FFXU shows that list untouched (`battle.rs` and `BattleModel.cs` narrow nothing).
- The same flag is on Defend, Sentinel, Shield, Boost and others, all self-only. Mighty Guard is 0x05 (the party).
- No change. This is a finding for the owner.

## 5. Follow labels stay inside the picture: fixed (lane), live-checked; one fix (d48fb5760)

- **Live:** save 51, `--battle=34,0,0`, at 1440×1080, 1920×1080 and 2520×1080 (`live/item5-battle-*.png`). The Gold
  Element's label stays inside the top edge, and the Larva's sits over its own monster.
- **Fix d48fb5760:** the off-screen pin mark made a new string (`char.ToString()`) every frame. It now picks one of
  four constant strings.
- **Tests:** FollowPlacement 6/6 in the 236/236 run, and they fail with the clamp broken.

## 6. Multi-page messages: fixed (lane), live-checked

- **Live:** a test line through the message window (`--selftest-button-prompt --prompt-line`), 1920×1080, both
  looks, 3 devices each (`item6/`).
  - `"Press {0b:32} to read on.{01}"`, a page with more after it: the down-pointing mark is in the window's lower
    right. Classic shows it in 3/3 pictures. Remastered shows it in run 3 but not in runs 1-2: each run's three
    pictures fall in one 0.4 s blink phase, and the mark code has no look branch, so that is the blink.
  - `"Page one, {0b:32}.{01}The last page."`, the last page: the break becomes a new line and no mark is shown in
    either look (0 mark pixels in 6/6 pictures).
  - Self-test PASS in all 6 runs.
- **Checks:** "MessagePages|MessageText|GameUi|FollowPlacement|MinigameSpeed|Modding|FxCaptureCost|GameFrames":
  236/236 at head. The B216/B200 subtitle tests are in MessageText and GameUi and pass. Native message_text passes
  inside native 537/0/2.
- **Follow-up:** the Agency counter itself (owner save 0019) was not run. The line test goes through the same
  `SetMore`/`Tick` path, but the game's own paging was not seen live.

## Checks (head 6d0e07692)

- `tools/unity.sh check`: compile ok.
- EditMode, the filters touched:
  - 236/236 (above);
  - effects 142/142;
  - lane UI filter 255/255 at 7a6663a35.
- Native workspace 626 passed / 0 failed / 4 ignored (ffx-unity-core unit tests 537/0/2), clippy exit 0 with no warnings (no native change since).
- Spot-check:
  - 3 of the lane's rules broken: 7 of their 18 tests fail.
  - The three item 1 tests each fail with their rule broken.
- `xleft.sh sweep 7 15 27` on 6d0e07692: 3/3 self-checks PASS, 3/3 exact map/update matches, mean RGB difference
  6.92 / 9.22 (all within 12/255).
- Boxes: owner save copies (q0004, q0006, q2356) deleted. x-left cleaned (546 MB) and x-boss cleaned (332 MB). The
  local `live/saves` copy deleted.

## Owner checks

1. **Colour bars:** Thunder Plains (kami00), the owner's Q-72 save, 21:9 Remastered. Fight a few battles and watch
   the first second after each return to the field, and walk by the mist at the cave mouth: no green or purple bars.
2. **Lightning dodge:** Thunder Plains at ×2 or ×4 (save 0003). When a bolt falls and the dodge prompt shows, the
   speed stays. With Settings › Game › "Lightning dodge" set to x1, it drops to ×1.
3. **Dodge counter:** kami00 (save 2356). Under the minimap's place name, the dodges, the best run and the total.
   They go up after a dodge.
4. **Guard:** in battle, Auron's Guard lists only Auron, as in the original game (kernel rule). Nothing to change.
5. **HP labels:** a tall or far monster (save 51, `--battle=34,0,0`, or your own case), at 16:9 and 21:9. The HP label
   stays inside the picture; an off-screen monster gets a pin at the edge.
6. **Multi-page messages:** the Thunder Plains Agency counter (save 0019), both looks. One page at a time, a
   blinking down mark while more follows, and no mark on the last page.
