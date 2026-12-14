land with follow-ups
reviewed head 3d3533880

# B313 selftest-retaps: review

Lane head `53d26920a` (branch `lane/selftest-retaps`, branched from `ffxu-dev` `21fb69fce`), read as merged with
`ffxu-dev` `0ad0cb76a` (`7bc8aa08b`). Review fixes `cf04ca9d6`, `28d7f82aa` and `fe05a5078`; then `ffxu-dev` `a17dddbb8`
was merged (`0275f0853`). `ffxu-dev` moved twice more while the live runs were under way: `95b281f1e` was merged
(`c8345d051`), which failed the lane's own rule test, one more fix followed (`cf7a0f415`), and `0c1b7bc88` was merged
(`3d3533880`). The head reviewed is `3d3533880`, with a clean tree. `ffxu-dev` moved on to `354144b59` after
that (B315 float-sort-rest with its briefs and review notes). None of its 32 files is one this lane's own
commits changed, and a trial merge of it into the reviewed head, made without committing and then undone,
had no conflict. It was not merged for real, so the checks and live runs below do not include B315.
The live rows say which player each ran on: the three named self-tests, PopIn and five more converted self-tests
on `3d3533880`, the other converted self-tests on
`cf7a0f415` or `0275f0853` (the lane's own files are identical in all three heads).

## Verdict

The guard is right and the converted re-taps keep their proof; the lane can land. The review found one re-tap
the lane and its own rule test both missed, three gaps in that rule test, an untrue return value, and (once
`ffxu-dev` had moved) one raw timed re-tap that lane B317 had added to a self-test this lane converts; each is
fixed with its own commit, with a test for each code fix. The second time `ffxu-dev` moved (B305, B314) the merge
needed nothing. Both PopIn failures are old. Follow-ups are listed at the end.

## 1. Same proof (the converted self-tests)

Read the full diff of all 41 converted files under `Runtime/SelfTests/` plus `CloisterManualSelfTest.cs`
(259 raw `.TapUpdates(` calls at the branch point; the lane left 129 of them and 124 `TapIfIdle` call sites at
`53d26920a`; the reviewed head has 130 and 126, because B317 later added three raw taps to `SphereGridSelfTest.cs`
and `cf7a0f415` converted one of them), closely: StatusPage, AeonPages, MenuLines, ItemsPage, PartyPicker, Arena,
Shop, SphereGrid, OpsCameras, PopIn, MessageFade, Tutorial, Minigame, Ui.

- Every site is `if (<timer> && SelfTestInput.TapIfIdle(host, scan, n)) <timer> = now + X;` or the early-return
  form. The timer moves only when a press was queued, so a refused press is tried again next frame: no timer that
  resets before the tap is sent, no loop that now spins without a tap (a refused call queues nothing and costs one
  array read).
- No two presses were merged: no converted pass taps the same scan twice.
- `ScanTapRetry.TryTap` fires as before; the busy check only removes retries that would have landed on a key with a
  press in flight. Its own tests (`SelfTestInputTests`, 31) pass.
- The restructured sites (MessageFadeTest confirm count, SphereGrid phases 20-30 with early returns,
  TutorialSelfTest default case, ArenaSelfTest 665-675, OpsCamerasTest 296-303) prove the same thing as before; in
  SphereGrid an early return on a busy key skips that phase's own check for the frame, and the top-level stall rule
  still bounds the wait (busy lasts at most 0.35 s paused, 3.0 s in a hitch).
- One site was not converted: `AeonPagesSelfTest.OpenSection` (line 606 at `53d26920a`) re-taps Triangle in a
  loop whose wait after the tap is wall time (`WaitUntil` the menu is open, `WaitSeconds(0.4)`, `continue`); the
  loop's `WaitUpdates` further down never runs on that path. A second Triangle press queued behind one still in
  flight would shut the menu the first one opened. The census called it a one-shot before `WaitUntil`, and the rule
  test passed it because it read every line of the loop body as the tap's path. Fixed in `cf04ca9d6`.
- The raw calls left under `Runtime/SelfTests/` are one-shots or update-paced (census re-run with the strengthened
  rule below: 0 hits over 91 files).

## 2. The guard

- `IsScanTapBusy(scan, now)` is true while a scan has a queued press, a held press, a release gap, or a wall-timed
  tap in flight: exactly the states in which a new press would queue behind or extend the old one.
- It goes false again as soon as `StepPacedTap` finishes the hold and the release gap, and `StepPacedTap` runs for
  every scan on every `Poll`, so busy is bounded in time: 0.35 s while paused (0.25 + 0.10), at most 3.0 s in a
  hitch with no game update (2.0 + 1.0). A paused game gets its retry (`ScanTapRetryTryTapStillRetriesWhilePaused
  AfterTapExpires`). Busy can last longer only while the window is unfocused, where the press is still pending;
  the old code was no better there.
- `IsScanTapBusy`, `TapUpdatesIfIdle` and `SelfTestInput.TapIfIdle` allocate nothing and touch only `GameInput`
  fields on the main thread, like the calls they replace.
- No player-facing path changed. The lane's whole `GameInput`/`GameHost` diff is: `IsScanTapBusy(int)` now
  delegates to a pure overload (same result; its one player-facing user, `SphereGridView.cs`'s
  `_scanBusyDel = host.IsScanTapBusy`, line 715 at the lane head, is untouched), plus the new internal
  `TapUpdatesIfIdle` and the internal `GameHost.Input`.

## 3. The source-scan rule test

- It catches a planted re-tap in the real EditMode run. With a wall-timer re-tap and a `WaitForSeconds` re-tap loop
  added to a scratch copy of `MinigameSelfTest.cs` (never called), `EveryTimedRetapInSelfTestsUsesSharedIdleGuard`
  failed naming `MinigameSelfTest.cs:366` and `:373` (7 tests, 6 passed, 1 failed); the plant was then removed and
  the tree is clean.
- It gave no false failure on `MsgSkipTest`'s two deliberate double presses, but only because their shape has no
  wall timer: the allow list it names in its failure message allowed nothing (`MaxFlagged = 0`).
- Gaps, each confirmed with the lane's own detector copied verbatim into a small console harness
  (`.scratch/selftest-retaps/review/detector-harness`, 24 variant files in `review/variants/`): it passed a re-tap
  when any line of the loop around it held a `WaitUpdates` (even one a `continue` before the tap skipped, the
  AeonPages shape), a wait in a sibling block, or the tap's own one-line block; it knew only `for` and `while`,
  `WaitForSeconds`, and a wall timer written as `now ...` or `t >=`; and it had no rule for a loop that taps every
  frame. Fixed in `28d7f82aa` (below).
- It then caught a real one. Merging `ffxu-dev` `95b281f1e` (lane B317 grid-lines, written on a branch without
  this lane) made the EditMode run fail on the merge alone: 111 passed, 1 failed
  (`.scratch/unity-EditMode.9dui3MGR.xml`), `SphereGridSelfTest.cs:974`, B317's Enter re-tap every 1.2 s in its
  close-and-reopen edge check. Fixed in `cf7a0f415`.
- Still blind: a helper method, lambda or local function that wraps `TapUpdates` hides the call from the rule
  (`variants/v10_helper.cs`, `v12_lambda.cs`, `v22_local_func.cs`). The rule's header comment says so.

## 4. PopIn: old or new

`--selftest-popin --devsave=8 --language=en --assume-focus` (plus `--speed=2`), headless on x-left, developer
saves. Each cell names the build the player itself logged when it started (`ffx: build N`); the box's
`player.synced` stamp only names the checkout that ran `tools/xleft.sh sync`. The branch point, `590dfa27d`'s
parent, is `21fb69fce`; build 169 is that commit plus `b14cb180e`, which changes only `GcPauseWatchTests.cs`, so
it stands for it.

| Command (plus `--language=en --assume-focus`) | build 169 (`ffxu-dev` `b14cb180e`, one test-only commit after the branch point) | build 170 (`ffxu-dev` `0ad0cb76a`, the commit the lane merged, without the lane) | reviewed head `3d3533880` | the lane's own run at `53d26920a` (its report) |
|---|---|---|---|---|
| `--selftest-popin --devsave=8` | FAIL, 253 s (build 169 b14cb180): PopIn stalled for 90 s in step popin walk temple: waiting for the walk to the temple | FAIL, 138 s (build 170 0ad0cb76): PopIn stalled for 90 s in step popin walk hut: waiting for the walk to the hut | FAIL, 158 s (build dev 3d353388): PopIn stalled for 90 s in step popin walk temple: waiting for the walk to the temple | FAIL, 157 s: PopIn stalled for 90 s in step popin walk temple |
| `--selftest-popin --devsave=8 --speed=2` | FAIL, 185 s (build 169 b14cb180): temple: n112#1 placed after the room's first frame; first frame model drawn ('f002') | FAIL, 268 s (build 170 0ad0cb76): temple: n112#1 placed after the room's first frame; first frame model drawn ('f002') | FAIL, 138 s (build dev 3d353388): temple: n112#1 placed after the room's first frame; loading: n226#10 placed after the room's first frame; first frame model drawn ('f002') | FAIL, 141 s: temple: n112#1 placed after the room's first frame |

Both failures are old: each command also fails on the two players built without the lane.

- ×2 fails on the same check on every player: `temple: n112#1 placed after the room's first frame`.
- ×1 stalls for 90 s inside a PopIn walk on every player: on build 169, on `0275f0853`, `cf7a0f415` and
  `3d3533880` in the walk to the temple, as in the lane's own run; on build 170 one step earlier, in the walk to
  the hut. The four other PopIn runs in the lane's records (below) fail alike: three stall in one of the two
  walks, one (`popin-s7`) stops earlier, at `hut: did not arrive`.

The lane's one PopIn change (the Confirm tap in `WalkMesh`) causes neither, so there is nothing new to fix. That
`--selftest-popin --devsave=8` fails on `ffxu-dev` itself is a follow-up (below).

## Fixes, each its own commit

- `cf04ca9d6` lane(selftest-retaps): AeonPages reopens the menu through TapIfIdle. The missed re-tap above.
- `28d7f82aa` lane(selftest-retaps): rule test reads the tap's own path. The rule now reads the loop's body before
  the tap and what follows the tap on its own path (the rest of the blocks around it, up to a `continue` or the
  next `case`; a block opened after the tap is another path), and the tap's own line by brace depth; knows
  `foreach`, `do`, `WaitForSecondsRealtime`, and wall timers written with `t`, `elapsed`, `Time.timeAsDouble`,
  `Time.unscaledTime*`, `Time.time`; and refuses a loop with no wait between two taps unless the tap's path
  leaves the loop. A deliberate raw press is marked with a `// deliberate-retap: why` comment on its line or the
  line above (MsgSkipTest's two double-press calls are), the scan test checks each marker sits on a raw tap, and
  the no-op allow list is gone. Unit shapes went from 8 (4 bad, 4 good) to 25 (16 bad, 9 good); the verbatim
  harness (`.scratch/selftest-retaps/review/detector-harness`, regenerated from the reviewed head) reports 20 hits
  in 18 of the 24 variant files (the 3 indirection shapes and 3 good ones stay quiet), 0 over the 91 scanned tree
  files, and 2 on the planted copy, where it also names the AeonPages site.
- `fe05a5078` lane(selftest-retaps): TapIfIdle says when the press is dropped. `TapUpdatesIfIdle` returned true
  whenever the scan was idle, also when `TapUpdates` dropped the press (`DroppedTapScan`, the planted-stall scan,
  or the game holding the PC's input), against its own contract. It now answers from the queue. New test
  `TapIfIdleSaysSoWhenThePressIsDropped`.
- `c8345d051` Merge branch 'ffxu-dev' into lane/selftest-retaps. No conflict; B317's grid-lines work changes
  `SphereGridSelfTest.cs`, which this lane had converted.
- `cf7a0f415` lane(selftest-retaps): grid-lines reopen taps Enter through TapIfIdle. B317's reopen loop now taps
  Enter through `SelfTestInput.TapIfIdle` and moves its timer only when a press was queued, like the other
  converted sites. Its test is the rule test, which failed before it and passes after it.
- `3d3533880` Merge branch 'ffxu-dev' into lane/selftest-retaps (B305 hanging-braids, B314 results-smooth). No
  conflict, nothing to fix: `PoseSelfTest.cs` keeps its 5 guarded and 2 raw one-shot taps.

## Checks

On `3d3533880`, tree clean:

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "SelfTest|StatusPage|PauseFocus|CutsceneSkip"`: 112 passed, 0 failed, 0 skipped
  (`.scratch/unity-EditMode.dmsSYfVD.xml`). The lane reported 111; the new one is the dropped-press test.
- `tools/unity.sh build linux64`: full Unity build, `Succeeded (0 errors)`; its player is what the `3d3533880` rows
  ran on.
- `python3 -I tools/check-privacy.py`: clean before every commit (four fixes, three merges, this file).
- `free -g` after each code change, before the Unity runs: 32-37 GB available (the `free` column read 5-21 GB with
  17-28 GB in cache); nothing had to wait. Each player's `ffxu-build.txt` says `dirty yes`: the editor had re-saved
  the three `Assets/FFXU/Settings/*.asset` files, which were restored before each commit and are in no commit.
- The same three passed on `cf7a0f415` (112 / 0 / 0 in `.scratch/unity-EditMode.o4AUjhyG.xml`) and on `0275f0853`
  (`.scratch/unity-EditMode.QLUM92xv.xml`), and on the first merge alone (`c8345d051`) the EditMode run failed as it
  should: 111 passed, 1 failed, the rule test (`.scratch/unity-EditMode.9dui3MGR.xml`).

## Live (headless players, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/selftest-retaps-review`)

Every cell names the player's build as in the PopIn table; `dev <sha>` is this review's own build of that commit.
The x-boss rows ran hidden, as did the build-170 runs of the three named self-tests.

| Command (plus `--language=en --assume-focus`) | reviewed head | before the lane (same command) | box |
|---|---|---|---|
| `--selftest-status-page --devsave=52` | PASS, 34 s (build dev 3d353388): ffx selftest status-page: PASS PASS status+overdrive modeSwitch=True; also PASS, 96 s (build dev cf7a0f41): ffx selftest status-page: PASS PASS status+overdrive modeSwitch=True | PASS, 26 s (build 170 0ad0cb76): ffx selftest status-page: PASS PASS status+overdrive modeSwitch=True | x-left |
| `--selftest-cloister-manual --devsave=7 --mute` | PASS, 178 s (build dev 3d353388): ffx selftest cloister-manual PASS: ordinaryChoice=True, manual=True, sphere=True, start=True, hiddenFocus=0…; also PASS, 215 s (build dev cf7a0f41): ffx selftest cloister-manual PASS: ordinaryChoice=True, manual=True, sphere=True, start=True, hiddenFocus=0… | PASS, 201 s (build 170 0ad0cb76): ffx selftest cloister-manual PASS: ordinaryChoice=True, manual=True, sphere=True, start=True, hiddenFocus=0… | x-left |
| `--selftest-msg-skip --devsave=27 --msg-skip-warp=77,0 --msg-skip-worker=12 --msg-skip-double-ms=50` | PASS, 22 s (build dev 3d353388): ffx selftest: msg-skip PASS: completed 1/1 talk(s) on map=77 worker=12 (clipFrames=0); also PASS, 53 s (build dev cf7a0f41): ffx selftest: msg-skip PASS: completed 1/1 talk(s) on map=77 worker=12 (clipFrames=0) | PASS, 227 s (build 170 0ad0cb76): ffx selftest: msg-skip PASS: completed 1/1 talk(s) on map=77 worker=12 (clipFrames=0) | x-left |
| `--selftest-sphere-grid=explore --devsave=7` | PASS, 89 s (build dev cf7a0f41): ffx selftest sphere-grid: PASS (normal panel run: zooms 0x7, panels logged) | not run before the lane (the lane's own run at `53d26920a` passed) | x-left |
| `--selftest-sphere-grid=grid-lines --grid-lines-edges --devsave=109` (the code changed in `cf7a0f415`) | PASS, 61 s (build dev cf7a0f41): ffx selftest sphere-grid: PASS (grid-lines pass: nodes=828 links=834 shots=0) | no run: new in B317, which names no command for it | x-left |
| `--selftest-party-picker --devsave=52` | PASS, 372 s (build dev cf7a0f41): ffx selftest picker: PASS (rows=7 screen=1280x720 checked: Status cards, keyboard (game scans), keyboard… | not run before the lane (the lane's own run at `53d26920a` passed) | x-left |
| `--selftest-ops-cameras=quick --devsave=7` | PASS, 353 s (build dev cf7a0f41): ffx selftest: PASS (selftest-ops-cameras=quick: the operations menu, Free, Third and First person, each once… | not run before the lane (the lane's own run at `53d26920a` passed) | x-left |
| `--selftest-arena=help --devsave=7` | PASS, 57 s (build dev cf7a0f41): ffx selftest arena: PASS (non-arena sa_menu Help (sbin=5) verified (rows=0, title='')) | not run before the lane (the lane's own run at `53d26920a` passed) | x-left |
| `--selftest-menu-lines --devsave=52 --menu-lines-overdrive` | PASS, 196 s (build dev cf7a0f41): ffx selftest menu-lines: PASS PASS label=run overdriveWalk=True | not run before the lane (the lane's own run at `53d26920a` passed) | x-left |
| `--selftest-items-page --devsave=52` | PASS, 52 s (build dev cf7a0f41): ffx selftest items: PASS (items=18 keyItems=35 wrongWays=0 stalls=0 screen=1280x720) | not run before the lane (the lane's own run at `53d26920a` passed) | x-left |
| `--selftest-aeon-pages --devsave=52` (this review changed its `OpenSection`) | PASS, 234 s (build dev 0275f085): ffx selftest aeon-pages: PASS aeons=3 readback=3 customize=True notes: no Attributes tab | not run before the lane (the lane's own run at `53d26920a` passed) | x-left |
| `--selftest-tutorial-text --devsave=6 --speed=2 --tutorial-watch=35` | PASS, 108 s (build dev 0275f085): ffx selftest: tutorial-text PASS: finished after 4 window picture(s), 0 battle(s) started, 0 ended | PASS, 77 s (build 170 0ad0cb76): ffx selftest: tutorial-text PASS: finished after 4 window picture(s), 0 battle(s) started, 0 ended | x-left |
| `--selftest-name-entry=newgame` | PASS, 131 s (build dev 0275f085): ffx selftest name-entry: PASS (seq=1 target=0 lang=us default='Tidus' submitted='Blitz' saveName='Blitz'… | PASS, 207 s (build 170 0ad0cb76): ffx selftest name-entry: PASS (seq=1 target=0 lang=us default='Tidus' submitted='Blitz' saveName='Blitz'… | x-left |
| `--selftest-shop=probe --devsave=82 --shop-warp=307 --shop-actor=8241 --shop-choice=1` | PASS, 111 s (build dev cf7a0f41): ffx selftest shop: PASS (probed shop id=45 weapon=False buy=12 sell=0) | PASS, 369 s (build 169 b14cb180): ffx selftest shop: PASS (probed shop id=45 weapon=False buy=12 sell=0) | x-left |
| `--devsave=52 --selftest-room-anim=kami01 --room-anim-fps=60 --room-anim-seconds=8 --room-anim-shots=300 --room-anim-shot-scale=2 --room-anim-picture-every=100000 --room-anim-expect-frames=4` (the command in `docs/dev-tools.md`) | PASS, 35 s (build dev 0275f085): ffx selftest: PASS (room-anim: map 0x107 /map/kami/kami01/ story 1315 control True: speed running 1, game… | PASS, 37 s (build 170 0ad0cb76): ffx selftest: PASS (room-anim: map 0x107 /map/kami/kami01/ story 1315 control True: speed running 1, game… | x-boss |
| `--selftest-subtitle-scale=field --devsave=6 --speed=2 --subtitle-want-speaker` | PASS, 24 s (build dev 0275f085): ffx selftest subtitle-scale: PASS (captured 12 picture(s) in field (1280x720), all layout checks ok) | PASS, 26 s (build 170 0ad0cb76): ffx selftest subtitle-scale: PASS (captured 12 picture(s) in field (1280x720), all layout checks ok) | x-boss |
| `--selftest-hd-sleeves --devsave=53 --high-detail-field-models=on --sleeves-census` | PASS, 37 s (build dev 0275f085): ffx selftest: PASS (selftest-hd-sleeves: census: every shown character's cloth is driven in Third and Free) | PASS, 37 s (build 170 0ad0cb76): ffx selftest: PASS (selftest-hd-sleeves: census: every shown character's cloth is driven in Third and Free) | x-boss |
| `--selftest-camera-cutscene --devsave=24 --camera-cutscene-lock --camera-cutscene-modes=game,free` | PASS, 56 s (build dev 0275f085): ffx selftest: PASS (camera-cutscene: mode Game: 967 frames (959 in the scene), the game 30.0 upd/s, its… | PASS, 55 s (build 170 0ad0cb76): ffx selftest: PASS (camera-cutscene: mode Game: 968 frames (960 in the scene), the game 30.2 upd/s, its… | x-boss |
| `--selftest-albhed --albhed-lines=2 --albhed-seconds=90 --devsave=68 --albhed-watch --selftest-camera-cutscene --camera-cutscene-talk-all` | PASS, 22 s (build dev 0275f085): ffx selftest: albhed PASS: 2 Al Bhed line(s) translated as the game draws them | PASS, 22 s (build 170 0ad0cb76): ffx selftest: albhed PASS: 2 Al Bhed line(s) translated as the game draws them | x-boss |
| `--selftest-message-fade` (the command `docs/dev-tools.md` names) | PASS, 30 s (build dev 3d353388): ffx selftest: message-fade PASS: 4 choice window(s) opened and closed; largest opacity step 0.16 (window 0… | PASS, 30 s (build 170 0ad0cb76): ffx selftest: message-fade PASS: 4 choice window(s) opened and closed; largest opacity step 0.16 (window 0… | x-boss |
| `--selftest-bug-report-overlays --devsave=7` (the command in its own header) | PASS, 22 s (build dev 3d353388): ffx selftest: PASS (selftest-bug-report-overlays: filed 5 reports via Insert/Ctrl+Enter over minimap… | PASS, 22 s (build 170 0ad0cb76): ffx selftest: PASS (selftest-bug-report-overlays: filed 5 reports via Insert/Ctrl+Enter over minimap… | x-boss |
| `--selftest-glyph-warmup --devsave=52` | PASS, 19 s (build dev 3d353388): ffx selftest glyph-warmup: PASS (lang=us bootWarmMs=8.707 bootWarmMaxMs=3.476 bootWarmSteps=14) | PASS, 98 s (build 170 0ad0cb76): ffx selftest glyph-warmup: PASS (lang=us bootWarmMs=11.258 bootWarmMaxMs=4.830 bootWarmSteps=14) | x-boss |
| `--selftest-minigame --devsave=52 --speed=2 --minigame-expect=none --minigame-seconds=5` | PASS, 109 s (build dev 3d353388): ffx selftest minigame: PASS (5 s with no hold, speed never below x2 (min x2)) | PASS, 168 s (build 170 0ad0cb76): ffx selftest minigame: PASS (5 s with no hold, speed never below x2 (min x2)) | x-boss |
| `--selftest-sphere-load --devsave=51 --start-entrance=0` (a room `docs/dev-tools.md` names) | PASS, 103 s (build dev 3d353388): ffx selftest: PASS (sphere load: map 140: a sphere save made after entering by 0 loads at the sphere's… | PASS, 133 s (build 170 0ad0cb76): ffx selftest: PASS (sphere load: map 140: a sphere save made after entering by 0 loads at the sphere's… | x-boss |

- x-left was shared all morning (its three headless slots with other lanes' runs and ffx-multiplayer's bench), so
  several x-left runs waited minutes for a slot: the seconds in the table are wall times with that wait (the cloister
  self-test's own clock said 185 s against 497 s on `0275f0853`, 173 s against 215 s on `cf7a0f415`, 168 s against
  178 s on `3d3533880`).
- Shop: with only the flags the lane's report shows, the probe fails on both players (`shop did not open`), because
  the default `--shop-choice` picks "Sorry, no time for that."; with `--shop-choice=1`, which the run's name
  (`shop-arena-c1`) suggests, it passes on both with the lane's own verdict line. `--selftest-shop=item --devsave=23`,
  a command I had guessed, fails the same way on build 170 and on `0275f0853` (`shop did not open (map=267, ...)`,
  no merchant there); it is not a documented command (`docs/dev-tools.md` pairs `item` with `--loadpack`).
- With their default flags, hd-sleeves, camera-cutscene and Al Bhed fail alike on build 170 and on `0275f0853` (the
  cloth comparison, `mode First person: 0 frames`, `only 0 Al Bhed line(s) in 90 s`), as the lane's first tries do;
  the table uses the flags its passing run names imply.
- A mistake of mine: `review/boss2.sh` lacked the `FFXU_XLEFT_DIR` export, so one sync of build 170 went to
  `/data/shared/ffxu-runs/selftest-retaps/player` on x-boss, the lane's default folder, and replaced the player that
  had been synced there at 10:23. No run used that folder. The three "before" runs of that batch ran on `0275f0853`
  by mistake, were kept apart (`live/boss2-before-wrong-player/`) and were redone on build 170.
- A second one: `review/live.sh` has `--host x-left` fixed, so a batch I meant for x-boss ran on x-left beside the
  `extra` batch, on `cf7a0f415`. It is the same three self-tests as the `last` batch and all three passed; it is kept
  as `live/xleft-b-cf7a0f415/` and is not in the table.
- Five rows (message-fade to sphere-load) use the commands `docs/dev-tools.md` or the self-test's own header names,
  not the lane's, which its report cuts off.

## Notes on the lane's report

- `live/wave*.json` holds 79 runs, 33 of them non-zero. The report lists the 46 passes and two PopIn failures; the
  other 31 failed runs are not mentioned: four more PopIn runs (`popin`, `-s7`, `-s8`, `-s9`; one stops at
  `hut: did not arrive`, three stall in a walk) and 27 first tries of eight self-tests the lane changed (albhed x13,
  camera-cutscene x3, room-anim x3, hd-sleeves x2, subtitle-scale x2, tutorial-text x2, name-entry, shop-probe).
  Seven of the eight have a later pass under other flags; room-anim's last try (`-r146-x2`) came after its pass and
  has none. The report cuts each passing command after about 70 characters (`-...`), so they cannot be replayed
  from it. I rebuilt them from the flags the self-tests read and ran them on both players (see Live). A report
  should print every command in full.
- A run's result XML under `~/.config/unity3d/ffx-unity/FFX Unity/TestResults.xml` is shared by every tree with
  this product name: during this review another run overwrote it (162 tests, 3 `FloatSort` failures). Read the
  per-run XML that `tools/unity.sh test` prints instead.

## Not checked

- Why `--selftest-popin --devsave=8` fails on `ffxu-dev`: old, so outside this review's fix rule.
- Each live command ran once per player, headless on shared boxes; the three named self-tests ran on build 170
  too, and on `cf7a0f415` and `3d3533880`; PopIn on five players. A pass in the table is one sample.
- The lane's 46 passing runs were not replayed one for one. The two tables cover 26: 14 of its run names with the
  flags it used (rebuilt where its report cut them; every verdict line matches the lane's up to its numbers), the
  three self-tests it ran twice once each (6 runs), sphere-grid, and the commands `docs/dev-tools.md` names for
  five more. The other 20 were read, not run: ui-menu, ui-ux, msg-pages, formation, party-bars, abilities-page,
  button-prompt, pose, fx-reflections, game-stop, movie-close, tutorial-skip, tutorial-machines-help,
  cutscene-smooth, load-anywhere, results-load-flash, petrify, aeon-ko, bench-field, status-page at 15 fps.
- No windowed run: every player of this review was headless, so the player-facing path (the PC's own input,
  `SphereGridView`'s use of `IsScanTapBusy`) was checked by reading only.
- The reviewed head with B315 on top: `ffxu-dev` `354144b59` merges without conflict, but nothing was run on
  the result.

## Follow-ups (not done here)

- Timed re-taps in self-tests outside `Runtime/SelfTests/`. At `3d3533880` the rule's detector, run verbatim
  over all 654 files of `Runtime/`, reports 0 in the scanned self-test files, 60 sites in 19 self-test files outside
  them (`Battle/BattleDamageSelfTest` 13, `AeonPreviewSelfTest` 7, `Map/MapSelfTest` 5, `BattleUiSelfTest` 5,
  `Fire/TorchBobSelfTest` 4, and 14 more; the report says 11 files) and 9 sites in five files that are not
  self-tests (`UI/BattleMenuView` 3, `Saves/SaveController` 2, `Battle/AimAxesCheck` 2, `Debug/BugReports` 1,
  `UI/OpeningView` 1); whether those want the guard is a separate decision. By reading there is one more the rule
  cannot see: B314's `UI/Battle/ResultsSmoothSelfTest.cs`, whose `Tap` helper is a wall-timed Confirm re-tap.
- The rule cannot see a `TapUpdates` wrapped in a helper, a lambda or a local function.
- The lane's report cuts its command lines, and one of its rows (`albhed-s68-talk`) is two checks in one run
  (`--albhed-watch` beside `--selftest-camera-cutscene --camera-cutscene-talk-all`), which the report does not say.
- `--selftest-popin --devsave=8` fails at x1 and x2 on `ffxu-dev` as well (old).
- Five bounded-count loops (GlyphWarmup x2, BugReportOverlays, HdSleeves, SphereLoad, Minigame 338) can send fewer
  presses than their count when the game runs below about 11 updates a second; the old code was already wrong
  there, so this is a note, not a defect.
- `GameInput.ClearTap` leaves `_upUntil` set (pre-existing; only player pages call it).
