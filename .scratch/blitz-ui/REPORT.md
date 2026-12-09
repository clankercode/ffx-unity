ready 61941aed

# B154 blitz-ui slice 2: the match reader, the pool radar, bare cutscene lines, the whole story match

Slice 1 (the game's choice windows and name tags) landed at 044a415d. This slice adds the native read-only match
reader and the whole-pool radar. It also draws plateless game windows as bare text, adds the soft band behind
them in Remastered, and proves the story match end to end.

## Diagnosis (room 62, `bltz0000`)

- The game's own HUD does reach FFXU in the real match. Room 62 has 21-63 Ui2d draws a frame: TIME, the score box,
  the stat strips (HP/PH/PS/ST/CU) and the game's radar with the holder ring. With Confirm-only input the match plays
  to the results.
- Wrong before slice 1:
  - The choice windows (Breakthrough, Action Commands with HP costs, Pass targets) were unreadable while opening.
  - The holder-name windows (w4/w5) were boxed and covered the stat strips.
  - The encounter log (w6) showed as an empty box.
- Still missing after slice 1, done here:
  - The game's radar shows only the holder's surroundings; there was no view of the whole pool.
  - Halftime (`bltz0200` room 347, `bltz0201` room 212) and the return to the story were not proved.
- In the tutorial (`bltz0005`, room 355) the game draws no 2D layer at all, so there FFXU's radar is the only map.
- Keyboard and pad were never blocked. Confirm answers windows, and the tutorial's "Press [V]" prompt is Triangle (V).

## Match state (where it is read)

- `native/ffx-unity-core/src/blitz.rs` → `ffxu_blitz_state`, record "FXBZ" v1, 384 bytes (`native/include/ffx_unity_blitz.h`,
  `Interop/FfxGame.Blitz.cs`, `UI/Blitz/BlitzState.cs`).
- What the record holds:
  - score, clock, half;
  - the holder;
  - the decision bytes (menu up, half end);
  - the 16 swimmers' and the ball's positions;
  - four stat rows;
  - flags for later matches and for the tutorial.
- How it reads them:
  - It reads the event script's variables through the script block's own variable table, as `AtelGetRealVarAdrs`
    does. So `bltz0000`, `bltz0002` (shifted table) and `bltz0005` (own table, six swimmers, no score/clock) all work.
  - Every guest read has a bounds guard. It never writes.
  - Outside a `bltz` event it reads one flag byte (`g_AtelEventBltzFlag` `0x01327100`) and returns 0.

## HUD

- `UI/Blitz/BlitzRadar.cs`: a top-down radar of the whole pool, beside the game's own HUD. It is drawn in both
  looks.
  - Our team is blue and the opponents orange.
  - Keepers are squares; each swimmer has a heading arrowhead from its movement.
  - It shows the ball and a gold ring on the holder.
  - The score and the half's clock sit above it.
  - It shows the pool's full extent from the start, and grows if a swimmer goes past it.
  - It takes no picking, so the mouse passes through.
- The game's windows (slice 1, kept):
  - The choice windows keep the script's anchor corner.
  - The name tags and the encounter log draw bare.
  - Blitz windows are placed in the 16:9 frame of the game's stat strips (0ed35282), so the names line up with the
    rows at 4:3 and 21:9.
- Cutscene lines are now plateless (game style 1). See the section below.

## Inputs

- Keyboard and pad go to the game unchanged; Manual A/B movement stays the game's stick.
- In `bltz` events hover never moves the game's cursor.
- A click walks the game's cursor with taps and then confirms (MenuList). One pick per opening: a click latches
  until the game reopens or changes the window, and re-arms after 1.5 s if the game drops it.
- Back works as the game does.

## Match recipe

- Story match, end to end: `--devsave=28 --assume-focus --mute --selftest-blitz '--blitz-talk=72@-102.39;-3.96;-6.46'
  --blitz-speed=8 --blitz-seconds=1700`. Story steps, from all 370 event scripts:
  1. lchb13, story 518. Worker 33 is a type-3 area trigger at game point (-102.39, -3.96, -6.46), not a talk
     target, so the step walks the leader into that point with click-to-move (no Confirm). The walk restarts until
     the trigger takes control (the walk's stuck timer is wall-clock; on a busy box at 2-3 fps one walk gives up).
     The scene sets 530 and goes to room 250.
  2. lchb0601 sets 535 and goes to room 124.
  3. The tutorial's results room (`bltz0201`) sets 540.
  4. lchb13 worker 24 e9 sets 560 and goes to room 347, the setup menu (`bltz0200`).
  5. The match `bltz0000` in room 62 (it requires 575 for the story match) sets 562/565.
  6. Halftime, then results in room 212 (`bltz0201`).
  7. lchb0601 sets 570; lchb13 e10 sets 575 and goes to room 124; story 583.
- Quick match only (exhibition rules, no story return): `--devsave=24 --blitz-warp=62,0 --blitz-warp-story=440
  --blitz-speed=8`.
- Result, whole match (devsave 24, x-boss headless, 0834266c, match24b, ~3 min at match speed ×4): **PASS**.
  Room 62 first half, room 212 half-time score, room 347 half-time set-up menu (`bltz0200`), room 62 second half,
  room 212 results (`bltz0201`), then field control back. The radar read 0-0, 0-1, 0-2. The self-test line:
  "warped match: room 62 played, room 212 shown 2x (half-time + results), field control back in room 0". The warp
  skips the story set-up, so the game hands control back in grid00 (room 0) instead of room 124.
  - The tutorial needs `--blitz-drill=0` (end it at once). With drill 3 (the default) the game waits for [Z] to open an
    Action Command, which the self-test doesn't press; the first try stalled there (match24).
- Result, story chain from devsave 28: **follow-up**. The walk into lchb13's area trigger stops about 20 units short.
  The path is fine (5 corners to the trigger). After the walk skips the first held corner (7f2eb393) the leader
  reaches (-94, 12.5), 19.9 units from the trigger. From there every walk south to (-92, 1.5) is held back, with no
  character within 12 units, so something on the dock blocks it that the walk mesh doesn't show. Story 518 never
  became 530. The match itself is proved by the devsave-24 run above.

## Cases checked

- Whole match on devsave 24 (x-boss, match24b): first half, half-time score (room 212), half-time set-up menu (room
  347), second half, results (room 212), field control back. PASS.
- Tutorial (`bltz0005`, room 355): the reader's own table (six swimmers, no score or clock); the radar is the only
  map there. With drill 3 the game waits for [Z]; `--blitz-drill=0` ends it (follow-up for the self-test).
- Choice windows in the match (Breakthrough, Action Commands, Pass): readable while opening, one pick per opening
  (MessageView one-pick tests; 52 choice pictures in match24b).
- Name tags and encounter log: bare, beside the stat strips at 4:3, 16:9 and 21:9 (slice 1 pictures; 21:9 and
  1440p again in sizes24 below).
- Bare cutscene lines outside blitzball: devsaves 6 and 22 (bright beach and dock) measured in both looks; devsaves
  7, 15 and 27 for the brief's non-blitz pictures (see Cutscene lines and Pictures).
- Bright snow: devsaves 91 (Gagazet, `mtgz0100`) and 61 (Macalania). These and 7 load into field control with no
  line spoken, so every contrast save shows the self-test's `--blitz-test-line` (a real bare line, band included, at
  the game's subtitle point). That replaces the devsave 56 sample, which had no line on screen for 480 s.
- Outside a `bltz` event: the reader returns 0 after one flag read; the radar is hidden (cost below).
- Story chain from devsave 28: blocked on the self-test's walk to the lchb13 trigger (follow-up, see Match recipe).
- Classic look: radar and windows drawn the same; bare lines stay bare (no band).

## Cutscene lines now plateless (game style 1)

- `MsgSetStyle(w, 1)` selects `yiWindowDrawPop`, which sets a scissor and draws no plate. It is the game's subtitle
  style. FFXU used to draw every field window with a plate.
- Census of all 370 event scripts:
  - 316 use style 1, in 20,280 calls.
  - Style 2 is never used.
  - Kinds 6/7/8 appear only in the test rooms test02/test14.
  - Heaviest users: bltz0000/0002/0201, nagi0000, bvyt1100, bsvr0000/0200 (344 calls), lchb0806 and lchb1300 (166).
- Rule (`MessageView.IsBare`): a kind 1/2 window with no rows, outside battle, in every room, draws as bare text.
  The text is #f4f5ec with a 1.5 px dark outline and a shadow. Bare lines shown together are pushed apart.
- Did any box lose a plate it should keep? No:
  - Talk boxes, shops, save prompts and every menu use style 0 and keep their plates.
  - Choice windows (with rows) keep their plates whatever the style.
  - Battle keeps B47's windows.
- Bright scenes: the bare outline alone measured 1.00-1.01:1 against the background in the worst case (white text
  on a bright sky or dock). So Remastered now draws a soft dark band behind bare lines: a 9-sliced texture whose
  feather (smoothstep) is a fixed 28 px on every side, lying wholly in the margin 40 px past the text left and
  right and 32 px above and below (at 720p), so the text always sits on the full-strength middle; no edges or box.
  At its middle it keeps 28% of the scene's sRGB value (the approved 0.72 look).
  The project draws in linear colour, so the texture carries the matching linear alpha, 1 - (1 - 0.72 s)^2.2
  (94% at the middle); a plain 0.72 alpha kept 28% of the light, not of the sRGB value, and measured only 2.9:1 on
  the brightest close-ups. Classic stays bare, as the game draws it.
- Two band bugs found while measuring, both fixed in c34c2b96:
  - The band did not follow F7 while the game was paused (the window was not updated), so Classic pictures showed
    it. The band now follows `LiveLook.Changed` (MessageView subscribes; Ui disposes it).
  - The old feather (14% of the width, 22% of the height) reached into the text on long lines, so Gagazet measured
    3.99:1. The fixed 28 px feather stays outside the text.
- How it is measured (12db07c5): the self-test holds the game still, shoots the picture only when the bare line is
  fully open, hides the glyphs for one frame, and shoots the same frame again (`-under.png`; band kept). Contrast is
  #f4f5ec against the p95 luminance of that twin inside the text box (WCAG). If the line moved or closed between the
  two shots, the twin is dropped. Runs before 12db07c5 measured a live or closing line and are not used.
- Worst contrast per save, with `--blitz-test-line` (and the real lines on 6 and 22), 16:9 and 4:3, build20
  (12db07c5), on x-boss (Radeon 8060S, RADV; a different GPU from x-left, judged against 4.5:1):

  | Save | Room | Lines | Remastered (band) | Classic (bare) |
  | --- | --- | --- | --- | --- |
  | 91 Gagazet snow | 244 `mtgz0100` | test | 9.32:1 (was 3.99:1 with the old feather) | 1.02:1 |
  | 61 Macalania snow | 54 | test | 15.90:1 | 4.24:1 |
  | 6 Besaid beach | 70 | 13 incl. test | 9.91:1 | 1.57:1 |
  | 22 dock | 267 | 24 incl. test | 9.15:1 | 1.26:1 |
  | 7 | 70 `bsil0000` | test | 9.57:1 | 1.06:1 |
  | 15 | 18 | test | 12.56:1 | 2.11:1 |
  | 27 | 123 | test | 9.71:1 | 1.12:1 |

  Every Remastered picture is at least 9.15:1. All 7 runs PASS; 52 twins were taken and none were dropped.
- Known: Classic stays bare, as the game draws it, so bright scenes read badly there (Gagazet 1.02:1, the worst).
  This is by design: Classic adds nothing the game does not draw.

## Resize: places kept relative to their anchors

- Found in the size pictures (sizes24c, 12db07c5): after a 4:3 → 16:9/21:9 resize with the game held, the holder's
  name tag stayed ~180 px (1080p) below its stat strip. Cause: bare lines pushed apart (`SeparateBare`) kept an
  absolute top worked out at the old size; re-anchoring on the root's geometry change moved the anchor but the
  override won. 4:3 itself and 720p in play were right (the next game update re-placed them).
- Fix (MessageView): the push is kept as a shift from the anchored place (`SeparationShift`), and the separation is
  redone after a resize from the new places (root `GeometryChangedEvent`, scheduled after the windows' own
  `Place`), so it holds while the game is held too. Test `SeparatedNameTagFollowsItsAnchorThroughAResize`.
- Every position in the lane's layout, checked for the same fault (a place worked out once at one size):
  - Game windows (choices, name tags, encounter log, halftime set-up menu room 347, results rows room 212,
    subtitles): `Window.Place` re-anchors from the script's point / anchor / TO rectangle on each root and panel
    geometry change; nothing stored but the script's numbers. Only the bare-line push was absolute (fixed).
  - Band: offsets and 9-slice in px relative to its own panel; no screen position.
  - Radar: USS percentages (`right 1.5%`, `top 38%`, `width 18%`, min/max px); the plot's square height follows its
    own width (GeometryChanged); drawing uses `contentRect` each repaint. Nothing kept across sizes.
  - Title menu and battle party rect (not lane code, read only): USS/percent and live `layout` reads.
- The size pictures now also resize with the game running (`-running` pictures, the look the run is in) after the
  held pairs in both looks.

## Pictures

All local only (nothing of the game committed); folders under `.scratch/xleft/`.

- Match sizes, build21 74c4d65c, x-boss (`shots-sizes24d`, run sizes24d PASS: warped match, half-time + results,
  field control back). Mid-play (8+ swimmers placed, name tags drawn), the game held, both looks:
  - 4:3 1440×1080: `002` Remastered, `003` Classic.
  - 16:9 1920×1080: `004`, `005`.
  - 21:9 2560×1080: `006`, `007`.
  - 1440p 2560×1440: `008`, `009`.
  - The same four sizes resized with the game running: `010`-`013` (`-running`).
  - In every picture each name tag sits on its own stat strip (4:3 strips are lower in the 16:9 frame); the
    whole-pool radar shows the placed swimmers with headings (8+ by the picture's own check), both keepers, the ball and the holder ring, the score
    and clock above. Before the fix (sizes24c, 12db07c5) the 16:9/21:9/1440p tags sat ~180 px (1080p) under
    their strips.
  - Two tags the script places 4 PS2 px apart (`013`, 1440p running) are pushed one tag apart; the second reads
    beside the second row's left edge. Kept as is (the game draws them overlapping).
- Whole match, halftime and results: match24b (0834266c, x-boss): 52 choice pictures, half-time score (room 212),
  set-up menu (room 347), results (room 212). Breakthrough / Pass / Action Command windows readable while opening.
- Bare cutscene lines with the band, both looks, 16:9 and 4:3 (build20 12db07c5, x-boss): `shots-re91`, `-re61`,
  `-re6`, `-re22`, `-re7`, `-re15`, `-re27`, each with its `-under.png` twin (see Contrast).
- Non-blitz rooms from devsaves 7, 15 and 27: the sweep pictures (`.scratch/sweep`) and `shots-re7/15/27`.

## Cost

x-left (Radeon), `--exclusive`, player built from 61941aed (product code as 74c4d65c; the commit only moves the
self-test's cost window into room 62). Run fcost25: devsave 24, `--blitz-warp=62,0 --blitz-drill=0 --blitz-speed=8
--blitz-match-speed=4 --blitz-cost=20`, probe PASS, log-scan 0 errors. Main = main-thread work (sleeps and waits
excluded), render = render thread, GPU = GPU frame time. ms, mean / p95 (p99).

| Window | Frames | Radar shown | Main | Render | GPU | Radar (FFXU's own work) |
|---|---|---|---|---|---|---|
| Outside: lchb13 (map 72), before the match | 2880 | 0 | 3.27 / 6.11 (19.63) | 0.72 / 1.21 | 1.85 / 4.62 | 0.0000 / 0.0005 |
| Match: room 62 (`bltz0000`), open play | 5366 | 5366 | 3.54 / 4.62 (7.36) | 0.80 / 1.05 | 2.48 / 3.19 | 0.0013 / 0.0000 (p99 0.056) |

- The radar and the match's UI cost 0.0013 ms mean on the main thread while the match runs, and 0 outside it (the
  radar is not built or updated outside a bltz event; 0.0005 ms p95 is measuring noise).
- The whole-frame difference (main +0.27 ms, GPU +0.62 ms mean) is the match room itself: the game's own match
  scripting, the stadium and both teams, which the game draws whether or not FFXU's radar is up. Its p95 is
  lower than outside, where room loads and the warp fall in the window.
- GPU note: another client (a headless Chrome) used 8.3% of the GPU on average during fcost25 (11.0% at most), so
  the GPU column may read a little high. The earlier run on 74c4d65c (fcost24d, others 0.5%) had the same outside
  numbers within 0.5 ms (main 2.75 / 5.12, render 0.69 / 1.19, GPU 1.78 / 4.42, radar 0); its "match" window ran in
  the tutorial room 355 (radar shown 6668 / 7000: main 2.65 / 3.34, render 0.74 / 0.98, GPU 1.97 / 3.04, radar
  0.0007 mean), which is why 61941aed moved the window.
- x-boss (RADV 8060S, a different GPU) took no cost numbers; its runs were pictures and contrast only.

## Files

- Native: `native/ffx-unity-core/src/blitz.rs` (new), `src/abi/blitz.rs`, `abi/mod.rs`, `game.rs`, `lib.rs`;
  `native/include/ffx_unity_blitz.h`.
- C#:
  - `Interop/FfxGame.Blitz.cs`;
  - `Runtime/UI/Blitz/BlitzState.cs`, `BlitzRadar.cs`;
  - `Runtime/UI/MessageView.cs` (bare windows, band and its look listener, blitz anchors, one pick per opening, the
    bare lines' push kept as a shift and redone after a resize);
  - `Runtime/UI/Resources/ffxu.uss`;
  - `Runtime/UI/Ui.cs`;
  - `Runtime/SelfTests/BlitzSelfTest.cs`.
- Tests: `Tests/EditMode/BlitzTests.cs`, `MessageTextTests.cs`.
- Self-test only: `--blitz-test-line=TEXT` draws one bare line (band included) at the game's subtitle point once
  the room is in control, for contrast in rooms where no line is spoken (MessageView.ShowForTest `bare`).
- Docs: `docs/dev-tools.md` (Blitzball section: the reader, `--selftest-blitz` flags, `--blitz-talk`, the story
  recipe, bare lines and band).

## Tests

- Full EditMode on the merged tree (1a09b9c6): 2224/2234 passed, 0 failed, 10 skipped (20.1 s). Shared MessageView
  changed, so the full suite ran once; the ModdingTests flake did not occur.
- Filtered `Blitz|FieldMenu|MessageView|MessageText` during the slice: 82/82 (band fade, talk-list parser, bare rule,
  anchors, one-pick, stall).
- Native after the ffxu-dev merge: build + install + test 381 passed, 0 failed, 3 ignored; clippy clean on the reader.
  After the 24c16f1a merge (it brought an fxevents.rs change): rebuilt, installed and tested again, 382/0/3.
- After the linear band fix (b5389c14): `Blitz|MessageView|MessageText` 51/51; `Blitz` 15/15 after the walk changes.
- After the ffxu-dev merge 2cea15da (B160 battle-fixes, an fxevents.rs change): native rebuilt, installed and tested,
  385/0/3; `Blitz|MessageView|MessageText` 51/51.
- `tools/unity.sh build linux64`: Succeeded (0 errors) at 1a09b9c6, 24c16f1a, f7503ab0, 8431c615, 7f2eb393, 0834266c
  and 2cea15da (merged); build18 at 3e2a4364 (test line). Touched EditMode at 3e2a4364: 51/51.
- After the band fixes (c34c2b96: band follows F7 while paused, fixed fall-off) and the held-frame capture
  (12db07c5): compile ok, `Blitz|MessageView|MessageText|ButtonPrompt|LiveLook` 77/77 (new:
  `BareBandFollowsTheLookWithoutAWindowUpdate`, `BareBandFallOffStaysOutsideTheText`). build20 at 12db07c5: Succeeded.
- After the resize fix (74c4d65c): compile ok, the same filter 78/78 (new: `SeparatedNameTagFollowsItsAnchorThroughAResize`).
  build21 at 74c4d65c: Succeeded.
- 61941aed (self-test only, `BlitzSelfTest.cs` +4/-2): the match cost window waits for room 62 with a bltz event;
  before it, the window fired on any bltz event and measured the tutorial room 355. No product code changed after
  74c4d65c, so the size pictures and the sweep below, taken on 74c4d65c, stand. Compile ok, `Blitz` 15/15.
- Sweep on x-left, `tools/xleft.sh sweep 7 15 27`, player built from 74c4d65c (after c34c2b96, so the shipping
  band and the resize fix are in it; the later commit changes the self-test only): 3/3 self-checks PASS, 3 exact
  map/update matches, 3/3 within 12/255; mean RGB difference 7: 9.208, 15: 6.896, 27: 6.667 (0-255). The earlier
  sweep on 12db07c5 gave the same (9.377 / 6.897 / 6.669).

## Owner save

- Deleted the owner save copy `ffx_132` on x-left (`/data/shared/ffxu-runs/blitz-ui/owner-save/ffx_132` and its
  folder, 01:2x). x-boss had no copy (no `owner-save` folder, no `ffx_132*` file under the lane's run folder).
- Both boxes' run folders (which hold only developer-save slots) are removed by `clean --all` at the end.

## Notes for later

- Story walk into lchb13's area trigger (devsave 28, story 518): the dock blocks the click-to-move walk about 20
  units short (see Match recipe). The game's own trigger works; this is the self-test's walk only.
- The tutorial's drill 3 waits for [Z] (open the Action Command); the self-test presses only Confirm, Down and [V].
- Half-time set-up menu (room 347): FFXU's player list keeps its own row pitch (~49 px at 720p) while the game's Lv
  column beside it uses ~28 px, so only the first name lines up with its Lv. Outside battle FFXU places windows at
  the script's point and does not use the game's window rectangle; matching the game's row pitch there is the fix.
- Results (room 212): the game's score digits draw over FFXU's team-name rows ("ルカ・ゴワ2ズー"), the same row-pitch
  cause. Both are readable; neither blocks play.
- "Rebuild blitzball to be fun": everything is in the script's variables (storage 6), reachable through the event's
  variable table. A rebuild could drive the same variables. Multiplayer blitzball stays with ffx-multiplayer.
- The game's own radar shows only the holder's neighbourhood. FFXU's whole-pool radar sits beside it, not over it.

## Owner check

Play the Luca match. Load your locker-room save, or `--devsave=28` and walk to the far end of the Luca dock room
(lchb13) until the scene before the match starts (it is an area you walk into, not someone you talk to). Check these:

- The whole-pool radar shows both teams, the ball and the holder ring, with the score and clock above it.
- The name tags sit beside the stat rows with no box, at your window size.
- Breakthrough / Action Commands / Pass windows are readable, and one click picks once.
- Halftime and the results screens come and go, and the story continues in the locker room.
- Cutscene lines (anywhere, e.g. Besaid beach) are drawn without a box. In Remastered a soft dark band sits behind
  them and they stay readable on bright scenes; in Classic they are bare.
