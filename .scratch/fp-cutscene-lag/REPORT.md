ready 99d43b53

The owner's slow cutscene in the Great Hall (guad06, the two 14:05 reports) did not come back in the
lane's runs, and at both reports the game's camera was drawing: First person had given way. What the
lane changes was measured on the first talk scene only and is said as that (section 5): in a scene the
own cameras no longer pose and clothe the characters the game's camera culled, so First person costs
the Game camera +0.21 ms and Third person +0.78 ms (limit 1 ms) where First person cost 1.0 to 1.1 ms
over.

Evidence: `.scratch/fp-cutscene-lag/logs/`, with `NOTES.md` beside this file. Numbers are main-thread
work a frame (mean / p95 / p99, worst frame), the game's updates a second (60 is full speed at ×2) and
Unity's frames a second. Every run: the owner's Q-68 save copy, Remastered, hidden players.

**1. The hall's door is closed by the story**
(`door15aexits.log`, `door15bexits.log` on x-boss; `door13*.log` on x-left)
- From Q-68 the room is guad06: map 8d (141), story 1104, event `gu/guad0600`. Its map data has one
  exit, a point trigger at (0, -124) that leads to map 0xa3 (163, the corridor the owner came in by).
- Walk mesh: 281 triangles, 269 open, kinds `0:269/30:12`. 253 of the 269 open triangles join the
  leader's triangle (214). The exit's triangle 119 is an island, behind the 12 triangles of kind 0x30.
  Log (`door15aexits.log:1622`): `no path over the walk mesh (253 of 269 open triangles (the mesh has
  281; kinds 0:269/30:12) are joined to the leader's triangle 214; the exit's triangle 119: an island)`.
- Walking straight at it with the game's stick, ×2: the room stops the leader 9 units short at (1, -115)
  in First person (`door15aexits.log:1644`) and 7 to 9 units short at (1, -116) in Third, on both boxes.
  25 units past it: 31 units short. Main-thread work on the way: First 3.61 to 4.71 ms against Game
  4.11 to 4.86 ms on x-boss, 6.14 to 6.91 against 5.69 to 6.69 ms on x-left.
- Map, story and event never changed: every `now` line reads `guad06 (map 8d, story 1104, event
  gu/guad0600)`. Arrow routes to the north, south, east and west walls (13 s each) changed nothing too.
- Exits tried: exit 0, to map 163, at story 1104. So no exit starts a scene from Q-68. The hall's
  scenes start by talking to the characters in it.

**2. The owner's reports: the game's camera drew, First person had given way**
- 14:05, event frame 7468: "some parts here are lagging hard. like 3fps. and opening up the bug report
  thing (which pauses) seems to fix it." 14:05 again, frame 7664: "yeah the cutscene parts here are now
  SUPER slow". Both reports: "Camera: mode First", "Leader: none found in the snapshot", speed 2×.
  14:06, frame 9001: better once the owner had switched First person off; `mode Game asked` from there.
- The owner's log tail covers the whole stay in guad06 up to the first lag report. After the room
  change (its line 802) First person never draws: `mode First person asked`, `drawing Game (First
  waits: settling)`, `First person gives way to the game's camera: no leader`, `drawing Game (First
  waits: no leader)`; the same again with the camera lock on, then off; `gives way: menu` at each
  report. (Line 758, in guad05, the room before, is where First person drew.) So the slow part was not
  First person's: it had nothing to draw.
- The game's own loop was healthy: 217 `Framerate = 29.9x fps` lines in the tail (60 updates/s at ×2),
  4 low ones (20.5, 28.5, 12.0, 14.4 fps), each right after a character-load hitch of 400 to 604 ms
  (`Ch_Allocate2 <- Script_Run <- AtelExecCtrlEventInit`).
- The machine's load average then (32 threads, `sar`): 44 at 13:40, 25 at 13:50, 8 at 14:00 and 14:10.
- Not in the logs: Unity's own frame rate at the report (the snapshot has no frame times).
- Seen, not explained: both 14:05 snapshots give the camera drawn as (-23.5, 15.5, 14.7), turned
  (3.8, 123.7, 0.0)°, the same to 0.1, while the game's camera channel moved from eye (24.7, -17.3,
  89.5) to eye (-19, -10, -9). In the 14:06 and 14:08 snapshots the camera drawn is the game's
  ((-20.5, 13.5, -11.3) against the channel's eye (-20.5, -13.4, -11.3)). Around the first lag report
  Unity's camera stayed where it was.

**3. The hall event with Confirm tapped, ×2**
(`talk1x-boss-game`, `talk1x-boss-first`, `talk1x-left-mix`, `talk1x-left-third`)
The self-test walks up from the save and taps Confirm 5 times a second: 300 s of 2-s windows, 12 talks
in the Game camera's run and 13 in First person's on x-boss, 6 (Game and First) and 3 (Game and Third)
on x-left, event frames 355 to 18172. Story stayed 1104 and the event `gu/guad0600`: the proposal
scene and the FMV (story 1118, `gu/guad0601`, the owner's 14:08 and 14:11 reports) were not reached.

| box, window size | camera | updates/s a window | game update ms | scene work mean / p95 / p99 (worst) | Unity fps |
|---|---|---|---|---|---|
| x-boss, 3440×1440, load 7-12 | Game | 59.6 to 60.2 (60.1) | 5.28 (6.1) | 4.50 / 5.34 / 5.98 (9.6) | 60.2 |
| same | First + lock | 58.4 to 60.2 (60.0) | 5.20 (12.5) | 4.11 / 4.96 / 6.31 (14.2) | 60.2 |
| x-left (4 cores), 1280×720 | Game | 39.8 to 45.8 (43.1) | 12.52 (13.4) | 6.59 / 9.42 / 10.10 (13.1) | 60.3 |
| same, same run | First + lock | 42.3 to 46.4 (44.7) | 12.25 (13.9) | 6.81 / 9.55 / 10.29 (13.3) | 60.3 |
| x-left, second run | Game | 40.3 to 45.8 (43.6) | 12.35 (14.1) | 6.64 / 9.46 / 10.16 (13.8) | 60.3 |
| same, same run | Third + lock | 41.8 to 46.3 (44.7) | 12.26 (13.3) | 7.42 / 10.24 / 11.11 (16.0) | 60.3 |

- x-boss, the owner's machine at the owner's window size: nothing is slow at ×2, in the Game camera
  and in First person. By event step: every talk and every gap between talks ran at 59.6 updates/s or
  more. One window is lower in First person: event frames 8909 to 9395 (the gap before talk 7), 58.4
  updates/s, work 7.24 ms mean, worst frame 23.9 ms. No window's mean work is over 10 ms; the worst
  frame is 14.2 ms. Third person at the event on x-boss: not run (it ran there in the field, section 4).
- x-left: every window of the event is under 60 updates/s in all three cameras, 39.8 to 46.4, and no
  window's mean work is over 10 ms (highest 7.97; p95 up to 10.66, p99 up to 11.95). The game's own
  update costs 12.3 to 12.5 ms there against 5.2 ms on x-boss, with the Game camera as with the others:
  four cores do not hold this hall at ×2 (its field runs 48 to 54 updates/s there). Not the camera.
- Each run starts with one hitch of about 0.6 s while the event loads its characters (update 142 or
  143: `CdReadSync <- Ch_ReadSync <- Sg_EventjumpCacheChrs <- Sg_EventjumpInit`), in every camera.
- Earlier today under the lanes' load (load average 54 to 130) the same hall ran the game at 2 to 20
  updates/s in every camera, and a hold (the bug report's) set the loop going again: `discount_hold`
  gives the first update after a hold one tick instead of the backlog. That is the shape of the owner's
  report, but at 14:00 the load was 8, where the hall holds 60.

**4. The hall with control, ×2: nothing slow**
(`tour1atourfirst`, `tour1atourthird` on x-boss at 3440×1440; `tour1btour*` on x-left)
- Looking around from the start (12 steps of 30°) and from the door: First 3.61 to 5.14 ms, Third 4.81
  to 5.14 ms, Game 4.11 to 4.86 ms on x-boss; 5.87 to 8.51 ms against 5.69 to 6.69 ms on x-left.
- A tour of 8 places × 4 directions: x-boss First median 4.43 ms (highest 5.40), Third 4.58 (4.97);
  x-left First 6.99 (8.34), Third 7.46 (8.43), Game 7.19 to 7.33. Unity 60 fps everywhere; the game
  60 updates/s on x-boss, 48 to 54 on x-left.

**5. The First person fix: measured on the first talk scene only**
The first talk scene the self-test walks into from Q-68. The rule line compares the scene frames of the
own camera with the Game camera's (limit 1 ms).

| run | Game camera | First + lock | First person over Game |
|---|---|---|---|
| before, x-left 1280×720 ×1 (`mix1`) | 5.03 ms | 6.03 ms | +1.00 over: FAIL |
| after, same (`mix1b`) | 5.30 | 5.61 | +0.31 within |
| before, x-boss 3440×1440 ×2, load 54-73 (`mix3440`) | 9.94 | 11.06 | +1.12 over: FAIL |
| after, same size, load 120 falling to 24 (`mix3440b`) | 7.18 | 7.20 | +0.03 within |
| before, x-left ×2 (`game2`, `first2`) | 6.56 | 6.96 | +0.40 |
| after, x-left ×2 (`mix2l`) | 6.65 | 6.87 | +0.22 |
| before, x-boss 1280×720 ×2, quiet (`mix2`) | 4.86 | 5.43 | +0.57 within |
| after, same, load 120-130, the loop at 22 updates/s (`mix2b`) | 9.13 | 10.46 | +1.33 over |

- Where the extra went before (BenchProbe, `walk_first` against `walk_game`): pose 1.99 against 0.38 ms,
  bones 1.31 against 0.29, `fx.build-all` 1.39 against 0.63; 8 characters shown against 4. After: 6.0
  on x-left, 5.0 on x-boss.
- The whole event today, x-left ×2: First person +0.21 ms (6.81 against 6.59, 5404 scene frames), Third
  person +0.78 ms (7.42 against 6.64). On x-boss First person's event ran at 4.11 ms and the Game
  camera's at 4.50 ms, in two runs.
- Left as it is: with load 120-130 and the game's loop collapsed, First person is 1.33 ms over.
- This does not fix what the owner saw: First person was not drawing then. Who holds the camera is not
  changed: an own camera already gives way when the game hides the party or it has no leader, and after
  the change it costs no more than the Game camera when it does draw.

**6. Other rooms, First person** (census; x-left, ×1, 40 s, a walk with taps; `devc*.log` at 99d43b53)
- 18 (klyt05, story 333): a scene comes by walking right. First person 4.27 ms against Game 4.19 (734
  and 841 scene frames): +0.08 within (before the fix +0.49 within, 4.99 against 4.51).
- 16 and 19 (klyt00, Kilika, stories 315 and 360): the field with control, no scene on the walk. First
  person 4.84 and 4.69 ms against Game 4.07 (before the fix 6.57 and 5.80 against 4.41 and 4.21).
- 22, 29, 30, 72 (lchb02, lchb08, luca01, bvyt05): First person never drew (no leader 16 times, a 2D
  room once, a battle 3 times). Game 4.57, 5.41, 4.05 and 3.47 ms in the scene; the game 30.2, 23.7
  (a battle), 28.8 and 30.1 updates/s.

**7. Checks** at 99d43b53 (ffxu-dev e5452066 merged into the lane, no conflict)
- `tools/unity.sh check`: compile ok (`check13.log`). `tools/unity.sh build linux64`: succeeded, 0
  errors (`build9.log`).
- `tools/unity.sh test EditMode "Camera|ThirdPerson|FirstPerson|CameraCutscene"`: 573 passed, 0 failed
  at 86b70217 (`editmode-12`); 585 passed, 0 failed, 0 skipped at 99d43b53 (`editmode-13`).
- The self-test line, first talk scene, x-left 1280×720 ×1: before `+1.00 ms (limit 1.00) over` and
  `ffx selftest: FAIL` (`mix1`); after `+0.31 ms (limit 1.00) within` and `ffx selftest: PASS`
  (`mix1b`); at 99d43b53 `the scene in First person (658 frames) costs 5.92 ms of main-thread work a
  frame against the Game camera's 5.33 ms (1366 frames): +0.58 ms (limit 1.00) within` (`mix1c`).
- The whole event on x-left at ×2: `ffx selftest: PASS`, `+0.21 ms (limit 1.00) within` for First
  person (`talk1x-left-mix`) and `+0.78 ms (limit 1.00) within` for Third (`talk1x-left-third`).
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, means 9.225 / 6.895 / 6.681 ms
  (before the merge 9.222 / 6.895 / 6.681).
- A run with the own camera alone (First person only, as `talk1x-boss-first`) prints `not checked` and
  `ffx selftest: FAIL`, by design: the rule needs 30 scene frames in both cameras.

**8. Changes** (99d43b53; base 1e88905a; 9 files, 1057 lines added, 4 removed)
- `Runtime/GameStateView.cs`: the rule `ShowsInOwnCamera` at 620-629 (a character the game's camera
  culled is posed and clothed by an own camera only inside the drawn camera's frustum, or followed);
  `OwnCameraShowsAll` at 636 (`--own-camera-shows-all` keeps the rule of before the lane, for A/B);
  the three-argument `Shows` stays for it (doc 603-606); in `Actors()` 714-715 and 725 the drawn
  camera's planes once a frame, 752 the use. B159's four-argument `Shows` (615-616) is untouched.
- `Tests/EditMode/CameraCutsceneTests.cs` (+ `.meta`): 2 tests for `CameraMath.ParseMode`, 5 for the rule.
- `SelfTests/CameraCutsceneSelfTest.cs` (+ `.meta`): `--selftest-camera-cutscene`, its walk, the exits,
  the tour and the look-around stages.
- `Runtime/Cameras/CameraModes.cs:182-185`, `Runtime/GameSettings.cs:75-77`: the `--camera=` and
  `--camera-lock` start arguments.
- `docs/dev-tools.md:98-100`: the self-test and its arguments.
- Lane commits: 2fb87b09, 315bc481, da792c46, ab33bd6f, 826dddc3, 86b70217; merge 99d43b53.

**Not run:** Third person at the event on x-boss; any run of the hall at ×1 other than `mix1c` (the
first talk scene); the proposal scene and the FMV; the owner's live window (a focused FullScreenWindow,
the minimap, FSR, FXAA, the Lua mod) against hidden runs; a Classic run; the look of First person in a
scene (no picture was judged).

**Owner check:** from Q-68 in the Great Hall, play the hall's scene at ×2 with the camera in First, in
Third and in Game. If a part still crawls, send a bug report at that moment (it keeps the log around it).

**Suggested follow-up (one run):** the hall event at ×1 at 3440×1440 on the owner's machine, from Q-68
through the proposal scene and the FMV, Game, First and Third, with the work of each event step; and
frame times (fps, work, render, GPU, worst frame of the last second) added to the bug report's
snapshot, so the next report says which side is slow. The hall has 18 Remastered fires; the fire screen
measured the same 6 of them in the owner's log and in the lane's runs.

**Clean-up:** done. Run folders removed on both boxes by `tools/xleft.sh clean --all` (x-left 1.1 GB,
x-boss 449 MB), the save pack `guad06-q68` with them; the local save copy is deleted. Left in
`.scratch/fp-cutscene-lag/`: this file, `NOTES.md`, `PROMPT.md`, the scripts and `logs/` (27 MB).
