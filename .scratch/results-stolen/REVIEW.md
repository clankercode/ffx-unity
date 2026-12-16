land with follow-ups
reviewed head 5c2436b67

# Review of B430 results-stolen (glm-5.4, high)

Scope: `lane/results-stolen` from f3f35d062 (the implementer's ready head) to 5c2436b67. The reviewed head has
ffxu-dev 8b1c79200 merged (5c2436b67). ffxu-dev has moved on by 7 commits since (the land of B439
yuna-wedding-outfit and docs). A trial merge of those into the reviewed head is clean; they touch none of the
lane's own files but `docs/dev-tools.md`, which merges by itself.

## Verdict

The product is right as far as the checks below reach: the native steal recorder, the STOLEN band, the
steal-only results and the results that outlive the battle state. The review fixed one lane bug (a long band
pushed the held list out of its column in the gear exchange at UI 150%), one wrong number (a total above 255)
and the self-test's own mistakes, and two causes of the 150% win self-test failure that are older than the
lane. That self-test is still red at 150%, on two layout limits of the results at that size that are older
than the lane (follow-ups 1 and 2). Everything else passes on the reviewed head.

## Findings

### Native recorder (`native/ffx-unity-core/src/battle.rs`, `register_steals`)

- **Hook.** Chained on `MsCalcCommand` (`0x0078_92e0`), before the boot, with an assert that the port exists
  (a missing port fails the start-up instead of silently recording nothing).
- **Which commands count.** None by name. Around each command's calculation the recorder scans every actor's
  hit records for the two flags the game's calculation sets: an item steal (`+7`) and a gil steal (`+0xc`). In
  ffx-rust (`ffx-battle`, `stat.rs`, the `MsCalcCommand` port) those are set only for an action whose data
  carries the steal bit (`+0x1c`, bit 0x200) or the mug bit (`+0x21`, bit 1): Steal and Mug in the game's data,
  and any modded action with those bits. A record with both is two steals.
- **Nothing recorded** when no flag was newly set by that calculation (flags set earlier are skipped), for a
  missed steal (count `0xffff`), nothing to steal (count 0, or item 0), no gil to take (`u32::MAX`) and a
  missed Mug (gil 0). Checked in the native tests and live: one Steal gives one record.
- **Item id and count** are the game's own, from its hit record (`+0xa` item, `+8` count, `+0x10` gil, `+2`
  thief). FFXU adds nothing to the bag: the game pays the steal in at once.
- **Limits.** At most 32 records a battle (the rest are dropped); a record's count is capped at 99; the view's
  list is fixed-size, so a view copies it without allocating.
- **Threads.** The hook runs on the game thread only (other threads and nested calculations pass straight
  through) and writes under a mutex; the observer moves the pending steals into its own state at the update
  boundary; the export hands out the newest view.
- **Reset.** The recorder's state starts over whenever the game is out of its battle state, except the steals,
  which stay for the results screen. A battle state read again after 8 or more reads out of battle is a new
  battle and starts clean; a shorter gap keeps the steals (the parts of a multipart battle). Live, on the
  reviewed head: the next battle after a win, after a flee and after a Load from battle shows no stale steal.
  Game over and a room change were not run live; they rest on the same rule (follow-up 4).
- **With B434** (evrae-summon-stuck, merged in the reviewed head; it adds its own battle hooks in the same
  file): the recorder's 11 tests, the live runs and the sweep pass on the merged head.

### Cost

- Hook: 4131 ns per command calculation without a steal on the reviewed head (4727 ns on b9d6f2781), an upper
  bound on the tests' hash-map memory (two flag scans and no lock:
  `a_command_without_a_steal_pays_two_flag_scans_and_no_lock`).
- 0 B a frame while the band is shown and in battle (`ReadingTheStealsEveryFrameAllocatesNothing`,
  `ASettledBandAllocatesNothing`).

### Results

- The band sits apart from the drops, lists thief, item and count (gil for a Mug), adds up per thief and item
  with the gil last, shows at most 8 rows and then "+N more", and stays closed without steals
  (`StolenRowsSitApartFromTheDrops`, `StealsAddUpPerThiefAndItemAndTheGilComesLast`,
  `WithoutStealsTheBandStaysClosed`).
- A steal alone opens the results (`ARecordedStealShowsOtherwiseEmptyResults`,
  `AStealAloneShowsTheResultsAndNothingAtAllStillSkips`); a steal into a full bag is kept with its count.
- The results read the steals after the battle state is gone, because the native list stays until the next
  battle (`TheStealsAreReadWheneverTheNativeSideHasThem`).
- Layout: both looks, UI 85, 100 and 150%, 16:9 and 4:3, 0, 1 and 7 steals, in EditMode
  (`TheSelfTestsStagedExchangeFitsUnderTheBandAtEveryScale` and the implementer's size tests). The 3D tray
  cannot be laid out in EditMode; the tray was checked live at 100% and 150%.
- With B411 (landed while this review ran): a steal shows the results even with auto battle's results skip
  on, and the taps it then gets are only those the shown screen's rule names
  (`AStealAloneShowsWithTheAutoBattleSkipOnAndIsTappedOnlyWhereItsRuleSays`).

### The 150% win self-test

- The lane says the merge-base fails the same way. The logs agree: the implementer's base runs
  (`.scratch/xleft/20261216-055510-1252520.log` Remastered, `…-1252521.log` Classic, build `ff5e7b1d`) end
  with `ffx selftest: FAIL (the staged exchange shows 4 row(s) of the gear held)`. They ran with the lane's
  native plug-in installed, whose recorder takes no part in that layout (the base's C# never asks it for
  steals).
- That failure was the first of four causes, all older than the lane. Each fix moved the failure to the next:
  the self-test hard-coded six held rows (fixed, 490921699); the spoils columns' estimates left out the
  title's 4 px top margin, so the models tray ended 1 px past its column at rest (fixed, 3d8c01524); then two
  layout limits of the results at 150% on 16:9 that need product work (follow-ups 1 and 2).

### The empty "AP earned" heading after a flee

ffxu-dev already draws an empty "AP earned" heading on a results page without AP rows (the landed
battle-ui-polish report says so: "AP earned" with no rows). The lane did not cause it; it makes it reachable
after a flee, because a flee with a steal now opens the results where an empty flee skips them (follow-up 3).

## Fixes

Each product or test fix has its own commit; what failed first is named.

- **490921699** the self-test takes the exchange rows that fit (six were hard-coded). Before: live, base and
  lane, both looks, "the staged exchange shows 4 row(s) of the gear held".
- **389e80b5c** in the gear exchange the band gives rows back to the held list (the lane bug). Before:
  EditMode, 1067×600, 7 steals: "the held list ends at 282, past its column's 217".
- **3d8c01524** the spoils columns count the title's top margin (older than the lane). Before: live at UI
  150%, "at rest True; the models tray ends at 452, past its column's 451".
- **bce0398fe** a total added up past 255 reads its own number. Before: EditMode, "x255 for 297".
- **e64d1e1d8** the then-load self-test fights the next battle without the thief. Before: live, the first
  then-load run read a fresh steal as a leak (the product was right).
- **b1208fb72** the then-load check reads a view of the next battle, not its first frames. Before: live on
  bdb87478f, both looks: "the next battle opened its first command window with 1 steal(s) in the view and
  its results list stolen 0, 0 row(s)". The next battle's results listed none; the check had read the
  count in the battle's first frames, before the native read that drops the old steals.
- **82a57015c, 5e917b515** the self-test names the list that is cut off and waits for the layout to settle.
  Before: live at 150% a bare "does not fit"; after: "the models tray ends at 468, past its column's 451".
- **bdb87478f** two failure pictures for the seven-character checks (diagnostics, no test).
- **6f697276d** a test for steals with the auto-battle results skip on (see Results). It cannot fail before
  the merge that brought B411.
- New tests and checks: **e8ce0dc96** (live: Load from battle after a steal), **3cd6db2e2** (band layout at
  every size and look), **b9d6f2781** (the hook's cost per command).
- **fe19890c8** the long-name test compares two rows alike (test fix).
- Merges of ffxu-dev: **9ef9995d5**, **3d4bb6b6d**, **6e4cc34de**, **ccf7f536f**, **5c2436b67**. The last
  three kept both sides of their conflicts: `game.rs` (both `census.track` lines, twice: `steals` beside
  `autobattle`, then beside B434's `summon_wait`) and `FfxGame.Battle.cs` (both externs, one flag field),
  then `EmptyResultsSkip.Step` (the steal count before the tap, B411's auto-skip flag after it) and its call
  in `BattleEndView.cs`.

## Checks

All on the reviewed head 5c2436b67 unless a head is named.

- Native, `tools/native.sh`: `clippy` exit 0; `build linux` exit 0; `install-unity linux` exit 0;
  `test linux` exit 0: 27 test binaries, 966 passed, 0 failed, 4 ignored. On 6f697276d one run of the same
  suite failed one timing test of another lane and the rerun passed (follow-up 8).
- Unity (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-stolen-review`, developer saves only):
  `tools/unity.sh check` exit 0.
- `tools/unity.sh test EditMode` with one regular expression: the brief's filter, its guards and the gear
  exchange tests, `Results|Spoil|EmptyResults|Steal|BattleUi|QuitCodes|SelfTestRetapGuard|FloatSortGuard|`
  `AllocationWindowsRuleTests|UiOrderTests|ResultsStolen|BattleResults|ResultsGear|BattleEndGearExchange`.
  Exit 0: 345 passed, 0 failed, 0 skipped.
- `tools/unity.sh build linux64`: exit 0; the player was synced to x-left and every live log opens with
  `ffx: build dev (5c2436b, dev, with uncommitted changes)` (`git status` on `unity` and `native` was clean
  when the chain began).
- Live, the report's win and flee recipes at UI 100%, the two 150% win runs and a Load from battle, eight
  runs, both looks (`rem` and `cls`):
  - PASS `win-rem-100`, `win-cls-100`: the results after a win count `stolen 1, listed 1 (6:0x2025 x1)`.
  - PASS `flee-rem-100`, `flee-cls-100`: `Steal used, the status line read "Steal" then "Stole Sleeping
    Powder!"; fled; gained in battle True, results shown True, skipped 0; stolen 1, listed 1 (6:0x2025 x1)`.
  - PASS `load-rem-100`, `load-cls-100`: `1 steal(s) recorded by 6, then Q-1 was loaded from the battle; the
    next battle opened its first command window with 0 steal(s) in the view and its results list stolen 0,
    0 row(s)`. The next battle shows no stale STOLEN rows.
  - FAIL `win-rem-150`, `win-cls-150`: `ffx selftest: FAIL (the results with seven characters and eight items
    do not fit, at rest True: an item row ends at 533, past its column's 509)`. Follow-up 2; the
    seven-character exchange before it fit in both runs this time.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, 3/3 within 12/255, median and worst
  mean RGB difference 6.889 and 9.219.
- Not run live: see follow-up 4.

Earlier heads, for comparison. On fe19890c8 (before the title-margin fix and the later ones): live 4 PASS
(win and flee, both looks, UI 100%) and 4 FAIL (the two Load runs: the thief stole again; the two 150% win
runs: the tray 1 px out). On bdb87478f and b1208fb72: the same six PASS, the two 150% win runs FAIL on
follow-up 2; on bdb87478f the two Load runs failed too (fixed in b1208fb72). On 6f697276d, before the last
merge: native 953 passed, 0 failed, 4 ignored; EditMode 345/345; live 6/8 with the texts above; sweep exact,
6.893 / 9.219.

One live round on 6f697276d lost time to the test box, not to the lane: x-left's home filesystem was full at
10:10 to 10:13, the launcher died writing its state, and ten dead launches left their virtual displays up,
which blocked the box's ten instance numbers until I stopped them (follow-up 8).

Logs: `.scratch/results-stolen/review/` (`native-m6-*.log`, `native-m6t-*.log`, `m6-*.log` and
`native-hook-cost-m6.log` for the reviewed head; the earlier rounds `native-m1`, `native-m3` to `native-m5`,
`m1` to `m5`, `f4` to `f8`). The player logs are `.scratch/xleft/*.log`.

## Follow-ups

1. **Seven-character exchange at UI 150% on 16:9: the models tray can end past its column at rest.**
   Intermittent: both 150% win runs failed on 5e917b515 with `ffx selftest: FAIL (the exchange with seven
   characters does not fit, at rest True: the models tray ends at 468, past its column's 451)`, and every
   run since passed this check. A guess, not checked: the tray plan is keyed without the AP section's
   height, so a plan made before the seven-digit AP amount was staged is reused.
2. **Seven rows and eight items at UI 150% on 16:9 do not fit.** Live, both looks, every run since
   bdb87478f: `ffx selftest: FAIL (the results with seven characters and eight items do not fit, at rest
   True: an item row ends at 533, past its column's 509)`. EditMode at 1067×600 says the same for both
   looks ("an item row ends at 541, past its column's 509"): eight 36 px rows in a 194 px column, while it
   fits at 1600×900 (box 342). The page needs a row fit at that size (shorter rows or a "more" line). So
   the 150% win self-test is red on the lane as on ffxu-dev.
3. **Empty "AP earned" heading** on a results page that has no AP rows, now seen after a flee with a steal.
4. **Not run live:** Mug's item and gil, a 99 count, several thieves and items in one battle, the short gap
   of a multipart battle, game over and a room change as reset points, the thief's portrait in the band.
   The native and EditMode tests cover the first four.
5. **`ComputeHeldChromeHeight`** (B386) leaves the title's 4 px top margin out: without the band the held
   list can run up to 4 px into its clip. The band's row cap keeps 4 px of slack; 3d8c01524 fixed the
   columns' estimates, not this function.
6. **The battle UI self-test misses the results on a busy box** (14 to 26 fps): "the results closed before
   they were seen". It passes on two lanes.
7. **The steal list stays in native on the field** after a battle until the next battle's state is read
   (the results need it), so the first frames of the next battle still carry it. Nothing shows it there;
   b1208fb72 makes the then-load check read after that moment.
8. **Tooling.**
   - `tools/unity.sh test` once exited 8.5 min after its results file was written; a compile check waited
     6 min 48 s for a build-lock slot; RealDataIsolation's TearDown marks a run "inconclusive" while another
     player writes quick saves (the cases pass, the exit code is 0).
   - A timing test of another lane failed once on identical native code:
     `msg_skip::tests::voice_x1_ms_tracks_active_and_last_closed_voiced_slots` (msg_skip.rs:2410,
     `left: -1`), on 6f697276d in the run started at 09:55; the rerun and the reviewed head pass it.
   - x-left's home filesystem is its own, nearly full device (458G, 2.5G free at 10:18; `df /` and
     `df /data` on the box do not show it). When it is at 0, `tmc` dies writing its state (`OSError:
     [Errno 28] No space left on device`) after it has started the run's virtual display, and the display
     stays up. A live display keeps its instance number, so ten dead launches blocked all ten numbers
     (40-49) and the next runs sat in `xleft.sh`'s retry loop ("every instance number in 40-49 is in use",
     up to an hour); `tmc sweep` does not report them. The launcher should stop the display when its launch
     fails, or `xleft.sh` should treat that exit as "clean, then retry". It cost one live round 13 min 34 s
     of waiting; I stopped the ten displays with tmc's own `stop_virtual_display`.

## Stills for the lead

In `.scratch/results-stolen/review/stills/<label>/`, all taken by the runs on the reviewed head (`rem` and
`cls` name the look). To look at:

- `win-*-100/results-done.png`: the results after a win at UI 100%. The STOLEN band with the one stolen
  item, apart from the drops, clear of the lists.
- `win-*-100/staged-exchange.png` and `staged-exchange-full.png`: the gear exchange with three and with
  seven characters. The band must leave the held list its two rows.
- `win-*-100/staged-results-full.png`: the page with seven rows and eight items at 100%, where it fits.
- `flee-*-100/flee-results.png`: the results after a flee, steals only. The band is there, and so is the
  empty "AP earned" heading (follow-up 3).
- `load-*-100/next-battle-results.png`: the results of the battle after a Load from battle. No STOLEN rows.
- `win-*-150/results-done.png`, `staged-exchange.png`, `staged-exchange-full.png`: the same states at UI
  150%, where the seven-character exchange fit in this run (follow-up 1 comes and goes).
- `win-*-150/staged-results-full-fail.png`: the page with seven rows and eight items at 150% as it stood
  when the self-test failed (follow-up 2). The bottom of the items column is where to look.

## Left in `.scratch`

`.scratch/results-stolen/REVIEW.md` (committed) and `.scratch/results-stolen/review/` (54 MB: scripts, logs,
EditMode result files of the earlier rounds and `stills/`, 20 pictures); `.scratch/xleft/*.log` (73 player
logs, 17 MB; the fetched picture folders are removed). The run folders on x-left are removed: this review's
`results-stolen-review` (566 MB) and the lane's `results-stolen` (193 MB). Nothing of this review ran on
x-boss, and no local run folder exists.
