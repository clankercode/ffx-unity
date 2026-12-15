land with follow-ups
reviewed head c03bb6bef

# Review of lane B411 auto-battle-results (glm-5.4, medium)

`c03bb6bef` is the lane head as the review started: the reported `6db959750`, its report, and the lane's own merge of
`ffxu-dev` (other lanes' work only). The lane's own changes are the same as at `6db959750`.

The review's commits on top. Head now `9adadbe00`:

- `b288dd8fa` tests only: seven view-level tests (the edge cases and the frame cost).
- `d62dae5a2` fix: no Confirm while a script page is up.
- `27fa88733`, `238a42388`, `9adadbe00`: three merges of `ffxu-dev`, as other lanes landed (B432 smart-autobattle,
  B435 small-ui-fixes-3, B426 menu-models-sharp, docs). No file of this lane's overlapped; all three were clean.

Evidence in `.scratch/auto-battle-results/review/`:

- `red.txt`, `test-red.log`, `red-run-4.xml`: the red run (fix not wired).
- `test-state1.log` and `.xml`: the tests alone on the lane's code. `test-final.log` and `.xml`, `check-final.log`,
  `build.log`, `logs/`: before any merge, on `d62dae5a2`.
- `merged/`, `merged2/`, `merged3/`: on `27fa88733`, `238a42388` and `9adadbe00` (test log and `.xml`, compile log,
  and for the first two the build log and the live runs' tool logs; `merged/` also the native logs).
- `live-lines.txt`: the lines cited from every live run. `check-final.sh`, `live.sh`, `check-merged.sh`,
  `check-merged2.sh`, `check-merged3.sh`: the commands.

## Findings

### The rule (`tk.rs`, `TkBtlEndCtrl`, lines 27417-27843): it holds

- The controller reads Confirm (`rep & 0x20`) in five places only:
  - 0xb/0xc (27642): the AP count. Confirm finishes the count.
  - 0xe (27656): the AP page. Confirm leaves the page.
  - 0x13 (27687): the gil panel. Confirm closes it.
  - 0x17/0x18 (27731): the gil count. Confirm finishes it.
  - 0x1a (27752): the closing wait.
- Each of those states does one thing: wait for Confirm, then go on. None offers a choice.
- `AutoBattleResultsSkip.Taps` taps 0xc, 0xe, 0x13, 0x18 and 0x1a, and nothing else.
  0xb and 0x17 step on to 0xc and 0x18 in the same call, so a snapshot never shows them.
- 0x1a is the one place Confirm can lead to a choice. With `0x0186a184` set (the equipment is full) it opens the
  exchange (0x1c), else it closes the results (0x1b). `GearFull` in the snapshot is that flag.
  With it set, nothing is tapped from 0x18 on: the gil count, the spoils and the exchange are the player's.
- The exchange (0x1c-0x2b) reads its own input in 0x20/0x25 (`trg & 0x20`) and 0x23/0x29 (`trg != 0`).
  It is never tapped.
- The results' controller has no yes/no and no page of the story's. Story pages are message windows (below).
- Auto battle off, or the row Off: `BattleEndView.AutoSkipFor` is false, so this lane's branch of the seam is never
  taken. B402's skip for a fully empty result is as before: it depends on neither.
  `TheViewStopsWhenAutoBattleOrTheRowGoesOffMidResults` switches each off while the results are open: the taps stop
  in that frame and the hold is let go.
- Results closed: `EmptyResultsSkip.Step` returns before any tap when `open` is false.
  `ALostBattleHasNoResultsToTap`: a lost battle opens no results and taps nothing.
- One tapper: in the seam, B402's empty-results branch and the auto-battle branch are exclusive (`_shown`), and both
  go through the one tap delegate.
  `TheViewPassesALevelUpPageAndAFleeWithGilAndLeavesAnEmptyFleeToB402`: a flee that dropped gil takes this lane's
  three taps; a flee with nothing at all is B402's, skipped once by B402's branch.

### Gap: a Confirm went out while a script page was up (fixed in d62dae5a2)

- Nothing held the Confirm back while a message window was up over the results: a dialogue page, or a yes/no.
  The game's message windows read Confirm themselves, so the skip's Confirm could turn that page or take its choice.
  That breaks the rule ("no tap can ever choose something for the player").
- B402's empty-results branch had the same hole.
- It needs a script page to be up while the results wait for Confirm. In the random battles of the live runs no page
  is up, so the runs never showed it; the tests did:
  - `AScriptPageOverTheResultsStopsTheTaps`: a yes/no page over the AP page. Taps 0xe twice more ("Extra: 14, 14").
  - `AScriptPageOverEmptyResultsStopsTheEmptySkipsTapsToo`: a page over the closing wait. B402's branch taps 0x1a
    twice more ("Extra: 26, 26").
  - `AScriptPageOverTheResultsStopsTheSkip`: the skip still says yes with a page up.
  - `review/red.txt`: 19 passed, 3 failed with the fix not wired.

### Edge cases (view-level tests through the real view, commit b288dd8fa)

- Level-up page: 0xa passes by itself (the game moves it on). The taps stay 0xc, 0xe, 0x18, 0x1a.
- Flee: with gil, 0x13, 0x18, 0x1a. With nothing, B402's skip hides and closes it.
- Game over: no results, nothing tapped.
- Load from battle: the PC menu has the game paused, so the seam is not asked and the hold is let go;
  the next results start clean.
- Auto battle, or the row, switched off while the results are open: no tap after that frame.
- Unfocused window: FFXU's own input is held while "results open, auto battle on, row on", and let go on each ending.
- A script page over the results: no tap from either skip (d62dae5a2).

### Cost

- `TheViewsFramesInBattleAndInTheResultsAllocateNothing`: 0 B for a frame in battle and for a frame with the results
  shown at a wait, with the skip on.
- `PageOpen` is a loop over the snapshot's message list (0 to a few entries): 0 B, no string, no delegate.

### Lane B432 smart-autobattle, which landed during the review

- It reads the same F4 flag (`0x0133d6e0`) and never writes it, and it sends no taps; at `battle_end` it writes its
  log and closes its window. So the skip goes on while Smarter Autobattle drives the battle.
- Live, with `--mods` so that the mod ran: row On, PASS 3/3, `autoTaps=4` each (`live-lines.txt`, run 4).

## Fixes

- `d62dae5a2` `lane(auto-battle-results): no Confirm while a script page is up`.
  - `AutoBattleResultsSkip.PageOpen(messages)`: true while a message window is opening, open, or open with its text
    shown (state 1, 2 or 4). One that is closing (3) is on its way out.
  - `BattleEndView`: while a page is up the seam is given `NoTap`, so neither skip's Confirm is sent, and the auto
    skip is off meanwhile. Both skips go on when the page is closing or gone.
  - This is the class, not one case: it covers any message window, over or under the results, for both skips.
  - Tests that failed before it: the three `AScriptPage...` tests above. All pass after (201/201).
  - `docs/dev-tools.md`: the page wait is written under "Auto battle results" and in B402's paragraph.

## Checks

Developer saves only; the review's own folder on x-left. The brief's EditMode filter is 201 passed, 0 failed,
0 skipped on every head below (`AutoBattleResultsSkipTests` 22, `EmptyResultsSkipTests` 5).

- `d62dae5a2`, before any merge: EditMode 201/201 (`review/test-final.xml`), compile ok, build Succeeded.
- `27fa88733` (B432 in; `review/merged/`): native rebuilt and installed (the merge brought native code), EditMode
  201/201, `tools/unity.sh check` ok, `tools/unity.sh build linux64` Succeeded (0 errors), and live:
  - Row On (`--rlf-mode=auto --auto-battle-results=on`): PASS 3/3.
  - Row Off (`--rlf-mode=autooff --auto-battle-results=off`): PASS 3/3.
  - Flee (`--rlf-mode=flee`): PASS 3/3.
  - Row On with `--mods` (B432's Smarter Autobattle loaded and driving): PASS 3/3, `autoTaps=4` each.
- `238a42388` (B435 in; native unchanged; `review/merged2/`): EditMode 201/201, check ok, build Succeeded, and live:
  row On PASS 3/3, row Off PASS 3/3, flee PASS 3/3.
- `9adadbe00`, the head to land (B426 and docs in: no native, no results code, no file of this lane's;
  `review/merged3/`): EditMode 201/201, check ok. No build and no live run on this one.
- Native tests were not run by the review: the lane changes no native code, and B432's landed with its own.

Live on x-left, ×2, `--devsave=7 --battle=6,0,0`, the same on every head (`review/live-lines.txt`):

- Row On: `autoTaps=4` a battle (0xc 0xe 0x18 0x1a), results open 128-131 game updates (1.07-1.14 s).
  The last battle has a level-up and gear. Hold lines: "held by" and "let go by the auto-battle results skip",
  once each a battle.
- Row Off: `autoTaps=0`. The results stay up 7.40-7.41 s a battle (865-884 updates), the self-test's own Confirm at 0xe.
- Flee: `view=0,skipped=1` each. B402's skip still skips, now waiting for a page.
- Every run: `log-scan: ok`, 0 exception/error lines.
- Two things seen on the box, not from this lane:
  - One row-Off run on `27fa88733` timed out (exit 124). It waited for another lane's GPU benchmark, then shared the
    box with two other players (others 55% of the GPU at most, box CPU 73% on average). 2 of 3 battles were done and
    ok. The rerun passed.
  - `startUnderruns=1` in the first battle in 4 of the 12 runs (row Off twice, flee, row On with mods; two of them on
    a quiet box). It is an audio start underrun at the first battle's start, before this lane's code runs.
    The self-test counts an underrun only with `--rlf-music-gaps`, which was not given.

## Follow-ups

- Not live-checked, as in the lane's report: a story battle, the equipment-full stop, and an unfocused window.
  Tests cover all three.
  - Suggested owner check: with F4 on, win a battle with the equipment full. The results stop at the gil count and the
    exchange is yours to answer. With the row Off (Settings › Game), the results wait as before.
- Help (tutorial) windows are not message windows and have no field in the snapshot, so the page wait does not see
  them. Whether one can be up while the results wait for Confirm was not checked.
- A message window that stays open (state 1, 2 or 4) while the results wait holds both skips until the player closes
  it. The results of the live battles show none (4 taps each).
- B402's empty skip now waits for a script page too (its branch changed in d62dae5a2). Its flee runs pass.
