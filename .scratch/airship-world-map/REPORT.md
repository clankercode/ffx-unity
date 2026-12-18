ready bf63d6d87

# B463a airship-world-map (tech lane) — report

bf63d6d87 is the lane's code head (the last ffxu-dev merge); this REPORT commit sits on top of it and changes nothing
else.

Model: muse-wonder-full-1.0 for METHOD, greybox and step 3, then Opus (owner switch, muse quota) from b46e3cde9 on,
same brief and worktree.

## What changed (commits on lane/airship-world-map)

| commit | step |
|---|---|
| f46f59712 | METHOD: how the game's destination list works and how the 3D screen rides the same seams |
| b46e3cde9 | METHOD: Spira's real shape read at run time from the map 382 meshes, never saved (owner change) |
| 8ea910fae | greybox map, look seam (B463b owns `Look/`), rule tests, self-test |
| 45ab4efc6 | ship the stage shader (players strip URP `Shader.Find`), fail fast in players |
| acf15d612 | board flow and list lock-step seams (step 3) |
| ef9d6298d | destinations (26 list ids, bits, maps), board host, arrow probe, cost (3b) |
| 96c3569a1 | live-run fixes: back-buffer under-floor pass (Rooms3D), still-pointer hover, board-frame terrain, `--airship-map-mask` |
| 808f0c71e | census logs every label rect in one frame |
| 0432e4d39 | step H (WIP commit before green): stage texture over the game UI, labels in panel units, fit-all overview census, land from triangles |
| dfc98d31f | step I: one place table (API-17 catalog built from Runtime's), `order:` reasons on the two layer moves |
| f03551fb8 | merge ffxu-dev (B400 landed: `FfxGame.CompletionNavMap`) |
| 30b7a8279 | step J: B400's NavMap read wired (`NavMapRead.Parse` + `ReadGame`), rank-order label placement, labels without the theme margin, live lock-step self-test |
| 892cf8a34 | step K: no NavMap read while the game's question (layer 29) is up |
| 5d31dddf9 | step L: the lock-step learns from and acts on the list's own length only; the board comes back only on the list's read |
| d7d424f49 | step M: taps at the input's pace (no tap asked for while one is in flight); a drive ends on a stall or a move cap, never on a fixed time |
| bf63d6d87 | merge ffxu-dev (213 commits, native/ among them: plug-in rebuilt and installed) |

Step N (no code change; `step-n.sh`, output `step-n.out`, rc=0): merged ffxu-dev (bf63d6d87, 213 commits with
`native/` among them), `tools/native.sh build linux` + `install-unity linux`, `nm -D` on the installed plug-in (347
`ffxu_` exports, `ffxu_completion_navmap` among them), compile check (`check27.log`), the EditMode filter (`green-N`),
the player build (`build9.log`, 0 errors), `nm -D` on the player's own copy of the plug-in, then live chain 9 on x-boss
and the x-left clip + cost runs (`live-xleft.sh`), one after the other (both write `.scratch/xleft/latest.stamp`).

Step M, from live-chain-8 ("search_2: the game's cursor did not reach destination 17", row 14 of 23 after 8 s). The
cursor moves on the first update of a tap's hold, so the lock-step saw the row change and asked for the next tap the
next frame, while the last tap was still held or in its release gap; `TapUpdatesIfIdle` refused it, but the lock-step
had already marked it pending and then waited its whole `RetapSeconds` (0.6 s) before asking again. Every row cost
0.6 s, and the fixed 8 s drive limit ran out at row 14 (8 / 0.6 ≈ 13 rows). Two fixes, both the class rather than this
list: (1) the frame's facts carry `KeysFree` (neither Up nor Down queued, held or releasing, read from `GameInput`), and
the lock-step asks for no tap while the keys are busy, so no tap is refused and no retap wait starts: a row costs one
tap's hold and gap (4 game updates), not 0.6 s. (2) The drive no longer ends on a fixed time: it ends when the list's
cursor has not moved for `DriveStallSeconds` (3 s; the game took its input away or dropped every tap) or has moved more
rows than down to the end and back up (`MaxDriveMoves`, 2 × rows, i.e. 2 × last row + 2 of slack; a cursor that bounces), each with the same refusal
text. The self-test's wait is `DriveBoundSeconds(last row)` + the ask wait. Tests: `ABusyKeyHoldsTheNextTapWithoutStartingTheRetapWait`,
`ALongListIsDrivenAtTheInputsPace` (24 rows, 4-update taps: 21 rows with 21 taps, 0 refused, well under 21 × 0.6 / 2 s),
`ASlowButMovingCursorIsNotGivenUpOn` (0.45 s a row: over 8 s and still reaches row 23), `ACursorThatStopsMovingIsGivenUpOn`
(given up DriveStallSeconds after the last move, not before; a cursor that never moves too),
`ACursorThatMovesButNeverArrivesIsGivenUpOn` (bounces 0↔1: ended within 2 × 24 + 3 taps),
`TheArrowKeysAreFreeOnlyWithNoTapOfEitherInFlight` (on a real `GameInput`: queued, held, release gap, free).

Step L, from live-chain-7 ("search_1: the lock-step forgot row 1 while the game asked"). The board drove the list to the
right row (list cursor row 1 of last 23, destination 1) and the game asked about it 0.11 s after Confirm, but for those
frames the read was already the question's (row 0 of last 1) while layer 29 was not yet in the snapshot, so step K's
gate let it through and the lock-step's old rule "a list of another length is another list" wiped every learned row.
The same rule had a worse twin: on such a read row 0 names the list's first destination, so a pick of that destination
looked on target and the board could have tapped Confirm on the question's cursor (`AQuestionReadNeverConfirms` failed
at frame 0 on the old code). Fix (the class, not the frame): the list's length is fixed by the first read after a
Reset, a read of another length is not this list (`IsThisList`): `Observe` learns nothing from it and `Step` neither
taps nor confirms on it. The flow starts a list afresh only with nothing in flight (Off, Board), never mid-pick, and
after the question it comes back to the board only on the list's own read (else Off after `AskWaitSeconds`). The board
log line now carries the read's row and last row.

Step K, from live-chain-6 ("search_1: the game asks about destination 16, the board picked 1"): while the game's Yes/No
question (layer 29) is up, the script's cursor variables hold its two answers (row 0, last row 1), so v18[row] names
the list's first row. The host takes no read while layer 29 shows (`WhileTheGameAsksTheReadIsNotTheList`), and the
self-test checks the list cursor's last read before the question, not the read during it.

Step J, from live-chain-4 (5/5 runs FAILED on step I's build; all census rechecks agreed with the self-test):
1. "label X is drawn 3.4 px from where the layout put it" (offline 1280x720, wide 1680x720, live382-some): the default
   UI Toolkit theme puts a margin on `Label`, and an absolutely placed element's box starts after its margin, so every
   label was drawn 3.4 px off its layout rect. Fix: `AirshipMapView.MakePlaceLabel` sets all four margins to 0 inline
   (as FrameTelemetryView does). Test: `PlaceLabelsCarryNoThemeMargin` (red step `label-margin`).
2. "1 unresolved label overlaps" (live382 and live382-wide, all 9 found): two Idle labels of equal priority
   (search_4/search_5) overlapped, and the old rule let equal priorities pass through each other; it also checked a
   label against another label's place before that label had moved. Fix: `ResolveOverlaps` places labels one at a time
   in rank order (priority, then index); each moves below every readable label already placed, up to the shift budget,
   else it is crowded (faded) and no obstacle for later ones. Tests: `EqualPriorityLabelsAreSeparatedByIndex`,
   `ALabelIsPlacedAfterEveryLabelThatOutranksIt`, and a 200-round property test
   `NoTwoLabelsAreLeftOverlappingUnlessOneIsCrowded` (random rects, n 2-26: 0 unresolved pairs, top label never moves,
   offsets within the budget). Red steps `overlap-index-order`, `overlap-equal-pass` (the old rule).
3. B400 landed (merged f03551fb8): `NavMapReader` defaults to `ReadGame`, which calls B400's one native read
   `FfxGame.CompletionNavMap` into one reused 20-byte buffer and parses it with `NavMapRead.Parse` (u32 active @0,
   row @4, last row @8, destination id @12; inactive, short, row past the last row or an id outside 1..26 read as no
   read). No second native read was added. Tests: `TheNavMapRecordIsReadAtB400sOffsets`,
   `AnInactiveShortOrInconsistentRecordIsNoRead`, `TheHostReadsTheGameByDefault` (red steps `reader-offsets`,
   `reader-loose`, `reader-unwired`).
4. `--airship-map-lockstep` (with `--airship-map-board`, warped to 382): the self-test opens the game's own list with
   the game's Confirm, lets the board take it over, then picks every found place on the board (active place +
   Confirm, as a player does) and requires the game's own question (layer 29) with the read on the picked
   destination id; each question is answered No (Cancel), so nothing travels.

Step H, from the step-G live runs (all PASS, but the pictures and numbers showed four problems):
1. Label rects were measured in screen pixels and written straight into a UI Toolkit panel that is scaled (panel
   units ≠ pixels), so on the stills the labels sat away from their pins. Fix: `AirshipMapMath.ScreenToPanelRect` on
   write; the self-test reads every drawn label back (`worldBound` → screen) and fails above 3 px from the layout.
2. The census ran on the close-up of the selected place: only 2/7 (offline) and 4/9 (live) found labels were on
   screen, and the self-test still passed. Fix: the screen opens on a fit-all overview (`FitDistance`: every pin and its
   label on screen, two passes because label scale depends on distance); the census runs there and fails unless every
   found label is on screen. Tab / Home / pad North return to it.
3. The game's own help line showed through the map. Fix: the stage camera draws into a screen-size texture shown as
   the layer's opaque background (through `LivePicture`, so a lost texture hides rather than shows stale), and the
   layer is kept each frame above the safe area (the game's windows) and below the front tier (Esc menu, toasts, bug
   report) by `PlaceOverGameUi`. The stage takes the pointer, so a click never reaches the hidden list.
4. The land came out in fragments and only 3/6 search places were on land: heights came from vertices only, and the sea
   was a fixed share of the height range. Fix: the map-382 triangles are rasterised onto the board grid
   (`SampleBoardMesh`), and the sea is the board plane's own height (`BoardPlaneY` → `SeaFromBoard`).

Step G, from the live runs on x-boss (before the fix):
1. `RoomUnderFloor` (Rooms3D, shared, queued on every camera) read the colour descriptor of a camera that draws
   straight to the back buffer; the render graph threw and URP dropped the stage camera's frame (985 / 912 exceptions
   per run, no stage). Census: it is the only every-camera pass that reads the active colour descriptor
   (TalkHoverOutline, BattleTargetOutline, ActorFadeDepth's depth pass queue only for the classic camera; its clear
   pass imports its own targets). Fix: back-buffer cameras are sized from their own target, the colour never read.
2. The live terrain read framed on all points (board plane + the 240-wide sea plane) and `SearchToUv` ran v the wrong
   way: the land sat in a corner and the labels over the sea. Fix: flat planes are not terrain (`IsTerrainPart`), the
   heights are sampled on the game's 80-square board (`SampleBoard`), and Search Y maps to field −z.
3. A resting mouse pointer took the hover back every frame (the hover never settled). Fix: only a moving pointer hovers
   (`PointerHover`).
4. `--airship-map-mask=0xNNN` (developer-only clear, then unlock, run memory only) gives the some-found still from
   developer save 108.
5. `--airship-map-clip=S` records with the runtime's shared `FrameClip` (lanes B28/B455), each frame asked for right
   after the end of frame. My first two step-G attempts used `BossBarsSelfTest.FrameClip` (short name, then full
   name), which lives in FFXU.Modding, an assembly Runtime cannot reference: both stopped at a compile error (CS0246,
   then CS0234) and left no result XML. The third uses `UI.Battle.Overdrive.FrameClip`.

## Tests (EditMode, filter `AirshipMap|Airship|NavMap|WorldMap|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests` [+ `|Rooms3D|FrameClip` from step G])

Every step ran its planted faults first (red) from the result XML, then green:

| step | red (planted faults) | green |
|---|---|---|
| A greybox rules | 21/26 (5 failed: mask, ease ×2, overlap ×2) | — |
| B ease fix check | 25/26 (1: EaseIsFrameRateIndependent) | 98/98 |
| C lock-step | 7/10 (3 lock-step tests) | — |
| D board flow | 5/8 (3 board-flow tests) | 116/116 |
| E shipped shader | 116/119 (2 stage tests failed, 1 inconclusive) | 119/119 |
| F destinations / host / probe | 124/132 (8 failed) | 132/132 |
| G live-run fixes (attempts 1-2: compile errors, no XML) | 161/170 (9 failed: AirshipMap ×7, Rooms3D ×1, FrameClip ×1) | 170/170 |
| H stage texture / panel units / overview / triangles | 172/179 (7 failed: the 6 planted + `UiOrderTests` rule) | 178/179 (`UiOrderTests` rule: a real defect, see below) |
| I one place table + `order:` reasons | 178/179 (1 failed: `Api17CatalogIsBuiltFromTheOnePlaceTable`, planted) | 179/179 |
| J run 1 (index-order, label-margin, reader-offsets, reader-unwired) | 182/188 (6 failed: the 6 named tests; `reader-offsets` also fails `AnInactiveShortOrInconsistentRecordIsNoRead`, as id 382 is out of 1..26) | — |
| J run 2 (old equal-priority rule, no range check) | 183/188 (5 failed: `EqualPriorityLabelsAreSeparatedByIndex`, `NoTwoLabels…`, `AnInactiveShort…`, and two older overlap tests `LabelIsCrowdedWhenTheShiftBudgetRunsOut`, `LowerPriorityLabelShiftsClearOfHigher` the planted `j > i` also breaks) | 188/188 |
| K read while the question is up (`host-ask-read`) | 188/190 (2 failed: `WhileTheGameAsksTheReadIsNotTheList`, `TheQuestionDoesNotUnlearnTheList`) | 190/190 |
| L1 new tests on the unchanged runtime (nothing planted) | 190/195 (5 failed: `AReadOfAnotherLengthIsNotThisList`, `TheQuestionsReadBeforeItShowsDoesNotUnlearnTheList`, `TheBoardComesBackOnlyOnTheListsOwnRead`, `AQuestionReadNeverConfirms`, `TheQuestionDoesNotUnlearnTheList`) | — |
| L2-L6 each fault planted alone after the fix | `lock-length-learn` 194/195, `lock-length-step` 193/195, `board-back-any-read` 194/195, `board-learn-in-flight` 191/195 (also fails `TheBoardComesBackOnlyOnTheListsOwnRead`), `board-never-relearn` 193/195; every named test failed | 195/195 |
| M1 new tests on step L's runtime (nothing planted) | 196/201 (5 failed: exactly the 5 new tests; see the note below) | — |
| M2-M8 each fault planted alone after the fix | `lock-busy-tap` 199/201 (2: `ABusyKeyHolds…`, `ALongListIsDrivenAtTheInputsPace`), `board-ignore-keysfree` 200/201 (`ALongList…`), `host-keys-always-free` 200/201 and `host-facts-drop-keys` 200/201 (`TheArrowKeysAreFreeOnly…`), `board-fixed-limit` 198/201 (`ASlowButMoving…`, `ACursorThatStops…`, and `ACursorThatMovesButNeverArrives…`: the bouncing cursor sent more taps than a walk down and back before 8 s ran out), `board-stall-from-pick` 199/201 (`ASlowButMoving…`, and `ACursorThatStops…` "not before the stall time": the clock ran from the pick, not the last move), `board-no-move-cap` 200/201 (`ACursorThatMovesButNeverArrives…`); every named test failed | 201/201 |
| N merged tree (bf63d6d87, plug-in rebuilt + installed, `nm -D` shows `ffxu_completion_navmap`, 347 `ffxu_` exports) | — | 202/202 test cases passed, 0 failed (see the note below) |

Step N's run, plainly: `green-N.xml` has 202/202 test cases passed and 0 failed, but its run result is
`Failed(Child)`: the `RealDataIsolation` set-up fixture's TearDown went Inconclusive because "the real data folder
changed while a live FFXU player was active on it". The one changed file was
`mod-data/smart-autobattle/logs/session-….jsonl`, written by the live player PID 3191551 (started 11:56 from a
`linux64` folder outside this worktree; not mine, not stopped). No test of this lane writes mod data; the guard did
what it is for. (One more test than step M: the merge brought
`UiOrderTests.AModLayerOverTheBattleHudSitsOverGameUiAndUnderFeedbackScanAndTheFrontTier` into the filter; it passes.)

Step M's runs, plainly: the first try of step-m1.sh stopped at the compile check with Unity's build backend crashing
("Request cancelled while reading the binlog", no CS error; log kept as `check24-backend-crash.log`); the unchanged
rerun compiled. Its red run then gave 196/201 with exactly the 5 new tests failing, but the script's last line said
"STEP FAIL red-M1: 0 failures": my count used `grep -c '^FAILED'` while xml-summary indents its FAILED lines. The XML
(`red-M1.xml`: failed=5) is the record; step-m2.sh reads `failed=N` instead.

Step H's green run was not all green: `UiOrderTests.NoRuntimeCodeMovesALayerUnconditionally` failed in both red and
green. It is a real defect, not a flake: `PlaceOverGameUi` called `BringToFront` / `PlaceBehind` without the `order:`
reason the rule asks for. UiOrder has no "over the safe area, under the front tier" move (`PlaceUnderFront` only moves
a layer that sits after the first front layer), so the two moves stay, each guarded (moves only when not already in
place), with their reason on the line. Step I reruns the filter with that fix.

Step I (lead's design note): one place table. The 9 places' facts moved into Runtime (`AirshipMapData.Destinations`,
now also message index, macrodic key, suffix); the API-17 catalog `ModAirshipDestinations.All` is built from it
(`FromRuntimeTable`). The second table and its field-by-field pin test are gone; `Api17CatalogIsBuiltFromTheOnePlaceTable`
checks every field carries across (red step `catalog-no-suffix`). `ModdingApi17Tests` (in the filter via `Airship`)
covers the Lua side unchanged.

Step G's red step plants 8 faults at once (red-step.py: frame-own-range, search-v-up, flat-is-terrain,
hover-every-frame, onland-passwords, floor-reads-bb, mask-all-bits, clip-before-end). `Rooms3D` is in the filter
because `RoomUnderFloor` changed; `FrameClip` because the self-test now records with the shared FrameClip and
`FrameClipTests` holds every clip in the source to the end-of-frame rule.

Not run: the full EditMode suite (RULES: Rooms3D is not on the shared-code list; the filter gained `Rooms3D|FrameClip`).

## Live (x-boss hidden, developer save 108)

Every chain: `tools/xleft.sh --host x-boss`, `--devsave=108 --mute`, logs in `.scratch/airship-world-map/live-chain-N.log`
and `live/<label>.player.log`.

| chain | build | result |
|---|---|---|
| 2 | step G | 3/3 FAIL "stalled waiting for label search_1 to settle Hover" (the resting-pointer hover bug, fixed in G) |
| 3 | step G fixes | 7/7 PASS (offline 7 found procedural-fallback, live382 9 found terrain=game, some-found 4, wide) |
| 4 | step I | 5/5 FAIL: labels drawn 3.4 px off (theme margin) and 1 unresolved overlap (equal-priority rule): step J |
| 5 | step J | greybox 7/7 PASS; lock-step FAIL "the board never took the game's list": read inactive, because I had not rebuilt the native plug-in after merging B400 (my slip, see below) |
| 6 | J + plug-in rebuilt | lock-step FAIL "search_1: the game asks about destination 16, the board picked 1": the read during the question is its answers: step K |
| 7 | step K | lock-step FAIL "search_1: the lock-step forgot row 1 while the game asked": the answers' read shows before layer 29: step L |
| 8 | step L | search_1 PASS (asked after 0.11 s on list row 1 of 23, dest 1; the answers' read ignored; board back on the list's read); search_2 FAIL "the game's cursor did not reach destination 17" at row 14 after 8 s: step M |
| 9 | step M + ffxu-dev merge (bf63d6d87, plug-in rebuilt, both plug-ins checked with `nm -D`) | **PASS** "lock-step: 9 of 9 board picks brought the game's own cursor to their destination (the game asked about each; each answered No)", 0 exceptions |

Chain 9, each pick (list of 24 rows, last row 23; "asked after" is from the pick on the board to the game's own
question; while asking, every read was the answers' row 0 of last 1 and was ignored):

| place | destination | list cursor row when the game asked | asked after |
|---|---|---|---|
| search_1 | 1 | 1 | 0.11 s |
| search_2 | 17 | 21 | 2.63 s (chain 8 gave up on this one at row 14 after 8 s) |
| search_3 | 22 | 5 | 2.10 s |
| search_4 | 23 | 9 | 0.49 s |
| search_5 | 24 | 11 | 0.23 s |
| search_6 | 25 | 18 | 0.90 s |
| password_1 | 21 | 10 | 1.03 s |
| password_2 | 19 | 3 | 0.90 s |
| password_3 | 20 | 4 | 0.09 s |

Log: `live/live382-lockstep-9.player.log`.

## Cost (x-left --exclusive)

x-left, `--exclusive --timeout 290`, room 382 warped from developer save 108, 1861x1024 windowed, `--airship-map-cost=20`:
20 s with the game's list closed, then 20 s with the 3D screen open (the active place stepped once a second, so the
camera and labels keep moving). Main is main-thread work less the present and frame-limit waits (Unity's recorders);
render is the render thread; GPU is the GPU frame time. Lines from `live/xleft-cost.player.log` (stamp
20261218-120918-3731987), table by `cost-table.py`:

| ms (frames) | closed (7329) | open (4505) | open − closed |
|---|---|---|---|
| main mean | 2.565 | 4.265 | +1.700 |
| main p95 | 3.577 | 5.412 | +1.835 |
| main p99 | 3.884 | 5.896 | +2.012 |
| render mean | 0.721 | 0.720 | −0.001 |
| render p99 | 1.004 | 0.977 | −0.027 |
| GPU mean | 1.925 | 3.061 | +1.136 |
| GPU p95 | 2.333 | 4.190 | +1.857 |
| GPU p99 | 2.880 | 4.228 | +1.348 |
| frame gap mean (beside it only) | 2.729 | 4.440 | +1.711 |
| frame gap p99 (beside it only) | 3.984 | 5.993 | +2.009 |

The open screen costs about +1.7 ms main and +1.1 ms GPU on the mean (+2.0 / +1.3 at p99); the render thread is flat.
The brief names no ms budget. Where it goes was not profiled in this lane: the stage camera draws the board into its
own screen-size MSAA 4× texture (B10G11R11) every frame, and the labels are laid out each frame. The render line has
no p95 (the self-test logs mean and p99 for it); I did not change the self-test to add it after the run.

Pictures (x-left, stamp 20261218-120845-3708447, run PASS, census agrees 9/9 on screen, 0 unresolved, worst label
0.5 px from its layout): `live/xleft-clip/airship-map-overview.png`, `airship-map-hover.png`, `airship-map-selected.png`
and `airship-map-60fps.mp4` (10 s, 600 frames, 0 skipped, gap median 16.7 ms; 1860x1024 because the encode crops
x-left's odd 1861 width). The script's own encode failed on the odd width; I made the mp4 again from the fetched frames
with an even crop and fixed `live-xleft.sh`.

## Slips (plainly)

- After merging ffxu-dev for B400 (f03551fb8) I did not run `tools/native.sh build linux` + `install-unity linux`
  before the player build, so live-chain-5's lock-step run used a plug-in without `ffxu_completion_navmap` and read
  inactive. RULES says to rebuild after a `native/` merge; chains 6+ check the export with `nm -D` before building.
- While starting live-chain-8 I ran `pgrep -n -f "live-chain-8.sh"` to find its PID. Read-only, nothing stopped, but
  the brief says never `pgrep -f`. From then on only `$!` and `tail --pid`.
- `live-xleft.sh`'s mp4 encode used `format=yuv420p` without an even crop; x-left's window is 1861 wide, so libx264
  refused it ("Invalid argument") and step N's first clip had frames but no mp4. Remade from the fetched frames
  (`mp4-n.log`), script fixed (`crop=trunc(iw/2)*2:trunc(ih/2)*2`).
- My first draft of this report said search_2's uv "comes from the place table, not from a measured position". That
  was wrong: it is the game's Search trigger box through `SearchToUv` (`AirshipMapData.Destinations`). Corrected below
  before sending.

## Not done (plainly)

- The password places' real uvs: they still use spread-out stand-ins, not positions measured by the arrow probe.
- The 19/20 ↔ bit 4/6 pairing check against the live list (the lock-step learns rows per save; the destination table
  maps ids to bits from the data, not from a live check of these two). Chain 9 drove to both 19 (row 3) and 20 (row 4)
  and the game asked about each, but developer save 108 has both bits set, so it cannot tell which bit is which; a
  `--airship-map-mask` run with only one of the two bits would.
- One search place is drawn in the sea: every live run since step H logs `search-places-on-land=5/6`, and on the x-left
  stills "Besaid - Ancient Road #2" (search_2) sits off the coast. Its position is the game's own Search trigger box
  (hiku2100 worker, display 72, 36) through `SearchToUv`, the same mapping that puts the other 5 on land. I did not
  find out why this one lands on a sea cell (a coastal place on the 80-square sampled grid, the sea height from the
  board plane, or the mapping near the board's edge). Not fixed in this lane.
- No Lua API number taken. Nothing under `Runtime/AirshipMap/Look/` touched (B463b's).
- Not run: native `cargo test` (this lane changes no `native/` code; after the merges I ran only the build, the install
  and the `nm -D` checks), and the full EditMode suite (only the filter above).
- The cost was measured, not profiled; the render line has no p95.

## Follow-ups

- Measure the password places with the arrow probe and replace the stand-in uvs; check 19/20 ↔ bit 4/6 live with a
  one-bit `--airship-map-mask` run.
- search_2 in the sea (5/6 on land): find whether it is the coast cell, the sea height or the uv mapping, and fix the
  class (every place checked against land), not this place.
- Cost: +1.7 ms main / +1.1 ms GPU while open; profile the stage camera pass and the per-frame label layout (B463b's
  look will change the GPU side anyway). Add p95 to the render line.
- B463b (`Look/`) builds on this lane's seams; the lock-step and board flow are look-independent.
