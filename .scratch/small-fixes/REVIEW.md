review small-fixes: land with follow-ups
4ba36e4d

# B163 small-fixes: independent review (Opus high)

The review covers `lane/small-fixes` at ready 37b4572b and report fab88a14, with ffxu-dev merged in (cf38c94e, B160).
The merge, 4ba36e4d, is the reviewed head. The merge was clean. I made no code fixes: none of the checks below found a
real bug in the lane's code. All pictures and logs are in `.scratch/small-fixes/review/` and are not in git.

## Findings

1. **Thunder Plains plays at ×1 for the whole walk, not only during the lightning dodges.** This is a scope
   question for the owner, not a code fault.
   - Live, x-boss, devsave 52 `--speed=2`, warped to kami00 (140) and kami03 (162).
   - The hold starts as the room loads: "ffx minigame: x1 for a raw-pad loop (state 0x000c0001)". It lasts until
     the player leaves: "over, speed back to x2". kami03 is the same (state 0x00120001).
   - Cause: kami00 worker 30 (entry 1) polls the pad every frame for as long as the room is open:
     `while v18==0 { if PadIsPressedRaw(5) {v23=45; wait 45; v23=0}; wait 1; while v24>0 wait 1 }`.
   - The rule does what the code says (`minigame.rs` raw-pad loop), but it covers the whole area.
   - Follow-up: if the owner wants ×2 between strikes, key the hold on the strike window (the worker's v23/v24, or
     the lightning state).
2. **Some timed mini-games are not detected:** chocobo races (Calm Lands, Remiem), the butterfly hunt and the
   cactuar/aeon rides.
   - The lane's own census found no raw-pad loop in them.
   - ffx-rust has no general mini-game timer marker: the only timers are TOBtl's limit timers and
     TOMenuDrawTimer's play time.
   - Detected, and seen live or in tests:
     - the Jecht Shot (tests; no developer save reaches it);
     - Thunder Plains (live);
     - blitzball, as a booster map (live, below);
     - Overdrive windows (native tests).
   - Follow-up: one marker per mini-game, from each one's own worker or state.
3. **False positives: none seen at ×2.**
   - Besaid walk (devsave 11, `--bench=besaid-walk`, 30 s): 0 hold lines.
   - Garuda auto-battle (devsave 7, `--battle=8,0,4 --bench-auto-battle`, 40 s): 0 hold lines.
   - The Luca, lchb13 and lchb02 runs: 0 hold lines.
4. **The speed comes back as the player set it.**
   - `MinigameSpeed.Tick` gives the speed back only if it is still ×1 after the hold. A speed the player changed
     mid-game is kept, and the setting is never written.
   - Load-anywhere, F7 and a room change mid-game: a room change does not reset the hold. The game keeps running,
     and the hold ends 2 s after the marker clears.
   - The look (F7) does not touch the speed.
   - When the game stops, `Reset` forgets the hold without giving anything back. GameHost then applies the saved
     speed on the next start.
   - ×4 and ×8 go through the same path: `_saved` holds any speed above 1.
   - Classic: the rule is look-independent, since PauseView runs in both looks.
5. **Live blitzball proof.** x-boss, devsave 24 `--speed=2 --selftest-blitz`.
   - Entering the blitzball menu (map 355): "x1 for a booster map (state 0x00000003), player speed x2 kept".
   - Back in lchb13: "over, speed back to x2". The self-test itself later stalled in lchb13; that is a separate,
     known self-test issue.
6. **The observer is cheap.** It does one native read per update. The cached loop map holds at most 32 entries and
   the workers Vec is reused. After warm-up it allocates only on the first parse of each script block.
7. **Near plane.**
   - The 0.5 floor and the guards are right: NaN, 0, negative and over 1e4 give 1 (unknown), and anything else is
     clamped to [0.5, 100].
   - The native side returns −1 when the value is unusable.
   - The own camera modes call `ResetProjectionMatrix` (CameraModes.cs:708) after StateView3D, at order 120 against
     100. They use `nearClipPlane`, which StateView3D sets to OwnModeNear 0.5 for those modes.
   - No other hard-coded 0.5 remains in the render code. PyreSmoke and Water read `camera.nearClipPlane`, and
     SSAO/SSR read the projection.
8. **Texture video lifecycle.**
   - From devsave 22 the game opens `save22_480.webm` in luca08 ("open 2"), it decodes (ready, 640×480, 14.8 s),
     and it closes with the room ("closed by the game").
   - A room-warp loop from devsave 7 (luca08↔bsil00 ×7) opened no movie. At that point in the story the game's
     script does not open one, so the room's own screen mesh shows white, as in the stock data. This is not a lane
     bug.
   - The 20-room-change leak loop could not be completed from a developer save, because devsave 22 is a cutscene
     without control. In code, `Open` closes any earlier movie, `Close` stops the player and clears the URL, and a
     stopped game closes it. There is one VideoPlayer, made once in MovieView.Awake.
   - The video pauses with the game and the world pause, and follows the game speed, clamped to 0.1-8.
   - Minimized or off screen it still decodes: there is no visibility gate. Follow-up, small: about 0.02 ms.
   - Licences: Unity's built-in VideoPlayer (APIOnly) is used; no new third-party code.
9. **Shop yes/no.**
   - The live weapon shop passes at O'aka (devsave 55, actor 8410) at 1280×720 and at 4:3 (1024×768).
   - Both looks were checked, the purchase was made by mouse, and the sell was verified. Gil went 66,320 →
     54,220 → 54,988.
   - The confirm picture (4:3) shows Yes stacked over No on the right, with No selected (cursor 1), as the game
     starts it.
   - Esc and back go to the game's own cancel (ShopDriver ScanCancel); the game's `TOMenuCtrlYesNoWindow` treats
     that as No.
   - 21:9 was not run live: the layout is a right-aligned column, so it does not depend on width.

## Checks

| Check | Result |
|---|---|
| `tools/native.sh clippy` | exit 0 |
| `tools/native.sh test` | core 376 passed, 0 failed, 2 ignored; other crates green; game-gated tests ran |
| `tools/unity.sh check` | compile ok |
| `tools/unity.sh test EditMode "Minigame\|Shop\|EquipmentPage\|TextureVideo\|Underwater\|StateView\|Pause"` | 151/151, exit 0 |
| `tools/xleft.sh sweep 7 15 27` (x-left) | exact 3/3, median/worst 6.897/9.384 of 255 |
| lchb13 pictures | Classic and Remastered: no teal sheet, Tidus close to the camera not clipped (devsave 24, update 400) |
| luca08 pictures | Classic and Remastered: the screen plays the movie (devsave 22, update 1905) |
| Shop, live | weapon PASS at 16:9 and 4:3, both looks |
| Mini-game, live | Thunder Plains ×1 → ×2, blitzball booster-map ×1 → ×2 |
| ×2 false positives | none in field or battle |
| Video cost, luca08 | see the table below |

luca08 video cost: x-left, `--exclusive`, `--bench=field --bench-map=377`, 8 s at 1861×1024 in Remastered. Values are
ms, mean/p95/p99.

| | Video off | Video on | Difference |
|---|---|---|---|
| Main thread (work) | 2.56/3.53/4.04 | 2.58/3.48/3.90 | +0.02 mean, within noise |
| Render thread | 0.62/0.82/0.89 | 0.63/0.82/0.88 | +0.01 mean |
| GPU | 1.71/1.74/1.75 | 1.74/1.78/1.80 | +0.03 mean |
| GC a frame | 2.3 KB | 2.3 KB | none |
| Draws | 218 | 219 | +1 |

"Video off" used a temporary `--no-texture-video` flag in a separate build. That edit was reverted and never
committed.

## Follow-ups

1. Thunder Plains: hold ×1 only during a strike window, not the whole area (an owner decision).
2. Chocobo races, the butterfly hunt, Remiem and the cactuar/aeon rides need their own markers.
3. A live Jecht Shot check at ×2 needs a developer save on the S.S. Winno deck.
4. A 20-room-change texture-video leak check needs a developer save in luca08 or lchb01 with player control.
5. TextureVideo: skip the decode while minimized or when the screen is off view (cost is small).
