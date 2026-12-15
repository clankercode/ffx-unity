land with follow-ups
reviewed head 0c4c7e4db

# B432 smart-autobattle: review (glm-5.4, high)

Lane ready head 60af14e99 (report cdef7d595), worktree `/data/projects/ffx-unity-wt/smart-autobattle`,
branch `lane/smart-autobattle`. I cannot read images: every live claim below comes from logs and verdict lines.

## Verdict in one paragraph

The lane does what the brief asks and both owner notes are met. The native hooks had real ways to stop a battle
(aux windows, a missed command, an invalid target, an owner that never answers); all are fixed with tests that
failed before, and the live runs (mod off mid-battle, a Load during an auto-battle) leave the game playable.
One cost question is not closed: with mods on the player allocates about 19 KB more per frame in a battle at F4
off, and I could not measure how much of that is this mod (see Cost).

## Merges

- `b5f16cf5f`: ffxu-dev at a4f0683e7. `3aee487e0`: ffxu-dev at 7343daa61.
- ffxu-dev moved 18 more commits while I reviewed (to b632abd0c, B425 ko-body).
  `git merge-tree` of this head with it reports no conflicts. Not merged or tested here.
- `ModManifest.CurrentApi` is 31 on this lane and 29 on ffxu-dev; 30 stays reserved for B431.

## Commits of this review

- `e5e5dc84c` native: never hang a battle, inspect only under a takeover.
- `48425e40b` C#, Lua, docs, tests: chest wait, idle cost, files, turn re-announce.
- `80ef73065` self-test modes `modoff` and `loadmid`.
- `0c4c7e4db` drops a `chestnothief` self-test mode (it cannot be staged on a developer save).
- This file, committed last.

## Findings and fixes

### Native hooks (eight pads: Main, Std, Target, Prepare, Change, Left, Right, gil)

Checked against ffx-rust's own handlers in `upstream/ffx-rust/crates/ffx-system/src/tolib.rs` (read-only).
Each fix has a native test that failed before it (14 autobattle tests):

1. **Hang, aux windows.** Under a takeover the side, prepare and gil windows were held with nothing to advance
   them. They now run the game's handler unless one of our decisions is unwinding (bounded by ticks).
   `side_windows_run_the_games_handler_unless_a_decision_is_unwinding`.
2. **Hang, missed command.** With `g_BtlCommandMissed == 1` the game forces skip/Defend with trigger 0x10; our
   main-pad step broke that. Such a turn is left wholly to the game.
   `a_missed_command_turn_is_left_wholly_to_the_game`.
3. **Hang, invalid target.** An explicit target outside the game's list now resets the battle target and hands
   the turn back. `a_target_outside_the_games_lists_hands_the_turn_back_to_the_game`.
4. **Hang, owner never answers.** A decision watchdog (300 updates with a window open, nothing in flight, no
   hold) makes the hooks stand aside for that window and refuses a late submit.
   `a_window_nobody_decides_goes_to_the_game_after_a_bounded_wait`.
5. **Race.** A submission made during a hook step is never overwritten (controller generation).
   `a_submission_made_during_a_hook_step_is_never_overwritten`.
6. **Pause.** The mod's Pause is a native hold (`ffxu_autobattle_set_hold`), so the watchdog does not give a
   paused turn away.
7. **Work when off.** The frame observer does nothing without an API 31 mod; the catalog, reserve and party
   thief are read only under a takeover with F4 on. `reserve_and_commands_are_only_read_for_a_takeover_with_f4_on`.
8. **Fallback equivalence made real.** The test drives our live `step_*` functions and ffx-rust's own
   `TOBtlGetMainPad`/`TOBtlGetTargetPad` and compares calls and bytes
   (`fallback_turn_through_the_live_steps_equals_the_games_own_pads`). Before, it compared against a copy.
9. **Record correctness.** `is_multi` follows the command's default target scope; weapon commands report the
   user's attack and formula.

### Owner note 2, the chest (m211)

- Chest id 0x10d3, steal state from `steal_count` (0 still stealable): match ffx-rust. The Mimic transform is
  the game's; once it happens the enemy is no longer a chest.
- **Fixed: defended forever.** With nobody able to Steal or Mug, `chest_steal`, `chest_swap` and the two
  Defend guards (`chest_guard`, `keep_alive`) never yielded. Now a per-battle memo gives the chest up after 8
  turns without a steal and the mod fights on. `ChestProtectionGivesUpWhenNoStealEverComes`,
  `AStealNowAndThenKeepsTheChestProtectionAlive`.
- The damage estimate erred low. It now errs high (stat +5, top variance, crit on physical, weakness x1.5).
  `DamageEstimateErrsHigh`.
- Never AoE while a chest is stealable, do not kill the last non-chest fiend, swap only a reserve member who can
  act and knows Steal or Mug (native `party_thief` bits, byte 27): read in code, covered by the lane's tests.

### Rules engine and window (Lua)

- A bad profile line was dropped silently. Every dropped line is now reported with its number and reason (log
  and a toast), and the good lines still run. A profile that cannot be saved is logged and toasted.
  `ProfileParserReportsEveryDroppedLine`, `BadProfileLinesAreReportedAndTheGoodOnesStillRun`.
- **Why a rule was skipped.** The window shows `[skipped: <rule>: <reason> (+n)]` beside the next pick and the
  log lists them all. Chest rules in a battle without a chest are not shown as noise.
  `TheLogAndWindowSayWhyARuleWasSkipped`.

### Mod API 31

- The FXAB record was fetched every battle frame for every player. It is now read only in frames that need it
  (F4 on or a mod holding the takeover). `SmartAutobattleReviewTests` keeps the gating in the source.
- A takeover taken, released or taken again now re-announces an open turn
  (`AutoBattleOwnerChanged`); before, a new owner never heard a turn that was already open.
  `RetakingTheTakeoverReAnnouncesAnOpenTurn`.
- New: `ffxu.autobattle.hold(on)`/`held()`, `party_thief`, `party_thief_knows`. `docs/modding.md` updated.
- `ffxu.files`: writes are atomic (unique temp, replace), reads are bounded, reserved device names (NUL, CON,
  COM1 ...) are refused whatever the extension, a byte-order mark does not break a read.
  `FilesWritesAreAtomicAndRefuseDeviceNames`, `DecodeTextSkipsTheByteOrderMark`,
  `ReservedDeviceNamesAreRefusedWhateverTheExtension`.
- Path containment (absolute, `..`, symlinks, case) and the extension list are the shared host checks from B62,
  B134 and B138; I read them and changed nothing there.

### Lead's two notes

- (a) The "v" is the shared fold mark `ModWindows.ApplyFold` gives every mod window ("> " folded). It is not
  this lane's, so I left it: changing it is a ModWindows-wide follow-up.
- (b) Confirmed. Devsave 110's Rikku has no Mug command, so `rikku_mug` cannot fire. The log says
  `skipped: rikku_mug (no Mug command); rikku_mug_any (no Mug command)` and the window shows the first reason.

## Checks

On `3aee487e0`'s tree:

- `tools/unity.sh check`: ok (also after `80ef73065` and after `0c4c7e4db`).
- EditMode, the brief's filter: 375 total, 374 passed, 0 failed, 1 skipped
  (`SensorTests.KernelOverkillReadsTheMonsterRecordsStatOverkill`, needs FFX_GAME_DIR).
- `tools/native.sh clippy`: ok. `test linux`: 926 passed, 0 failed, 4 ignored. `build linux` and
  `install-unity linux`: ok. Player `tools/unity.sh build linux64`: ok.
- After `0c4c7e4db` only `tools/unity.sh check` was rerun (it touches one self-test file and one docs line).

### Live (x-left, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/smart-autobattle-review`, developer save 110 only)

`log-scan.py`: 0 exception or error lines in all 16 runs.

| run | args | result |
|---|---|---|
| defaults | `--battle=88,0,1 --party=06040200010305ff --mods` | PASS: 4 actions, drag (1274,60)->(1094,140), 4 JSONL rows |
| fallback vanilla | same, `--no-mods` | PASS: 6 actions |
| fallback mod | same, `--mods`, all rules off | PASS: 6 actions, same actor, command and targets 6/6 |
| f4off | `--battle=88,0,2` | PASS: 1 auto action, then manual menu, target and turn |
| chest | `--battle=88,0,12 --party=00040206010305ff` | PASS: swap in Rikku, Steal on the chest (stolen), 2 actions |
| modoff (new) | `--battle=88,0,1` | PASS: 1 mod action, window closed, owner null, F4 still on, 1 game action, then manual turn |
| loadmid (new) | `--battle=88,0,1` | PASS: 1 mod action, Load of devsave 110, field back (map 327), second battle driven (1 action), manual turn |

- A chest battle that turned into a Mimic (m251) under the takeover: all three front fighters fell and the
  battle did not end (a game over by reading; the log has no such line). 0 exceptions.
- Sweep, exact as the brief writes it: `sweep 7 15 27` 3/3 PASS, 3 exact map/update matches (run twice).
- The last two runs and the second sweep used a player built from the working tree with an uncommitted variant
  of `SmartAutobattleSelfTest.cs` (the mode dropped in `0c4c7e4db`); runtime code is the same as this head.

### Cost (x-left, windowed, `--exclusive`, 10 s window, whole player)

| scene | main work mean ms (p95 / p99) | alloc KB per frame | GC per s |
|---|---|---|---|
| field, mods off | 2.513 (3.293 / 3.758) | 0.474 | 0 |
| field, mods on | 2.487 (3.340 / 3.793) | 0.683 | 0 |
| battle, F4 off, mods off | 4.315 (5.522 / 5.956) | 1.097 | 0 |
| battle, F4 off, mods on | 4.692 (6.304 / 6.831) | 20.50 | 0.60 |
| battle, game auto-battle, mods off | 3.322 (4.809 / 6.010) | 2.410 | 0.30 |
| battle, mod driving (default rules) | 3.922 (6.140 / 7.721) | 23.18 | 0.60 |

- Field idle: mods on adds 0.21 KB per frame, main-thread work is flat.
- Battle at F4 off: mods on adds 19.4 KB per frame and 0.38 ms. "Mods on" here is all eight bundled mods that
  are on by default. I tried to load only this mod with `--mods-dir`; the bundled mods still loaded (20.55 KB
  per frame), so **this mod's share is not measured**.
- By code, this lane at F4 off with no owner is one static bool and two compares per frame; the Lua reads the
  record on events only. I believe the rest is other mods, but that is a reading, not a measurement.
- Per turn with rules on (battle auto, mod against game): +0.60 ms main work mean, +20.8 KB per frame.

## Not verified

- Which mod allocates the 19 KB per frame in battle (follow-up 1).
- `ffxu.files` against a missing or read-only data folder, and its caps under append loops, were read in code
  and covered by tests, not run live.
- Step, and Yojimbo's gil prompt under a takeover, were not run live.
- Rule toggles persisting: read the code (a toggle saves the profile at once); no new test.
- A chest battle with nobody who can Steal cannot be staged: developer save 110 always has Rikku. The give-up
  is covered by the two EditMode tests only.

## Follow-ups

1. Attribute the mods-on battle allocation (19 KB per frame at F4 off): switch the bundled mods off one at a
   time on Settings > Mods and bench, or extend `--mods-alloc-log`.
2. ModWindows fold mark: one glyph for every mod window, if the plain "v" is not wanted.
3. A third-party owner that pauses must call `ffxu.autobattle.hold(true)`, or its turn goes to the game after
   300 updates.
4. `ffxu.files`: a `.txt` appended to 2 MiB can only be read back to 256 KiB; a file that grows by more than one
   byte between the length check and the read is cut short (rare).
5. When B431 (API 30) lands: its events go before `AutoBattleTurn`/`AutoBattleChanged`, and
   `ModdingTests` asserting `CurrentApi == 31` needs the new number.
6. Uncontended mutex lock per pad call with F4 off and the mod on (negligible, noted for completeness).
7. The fixes are grouped (native in one commit, C#, Lua, docs and tests in one) instead of one commit per fix.

## Shots for the lead

All in `.scratch/smart-autobattle/stills/`, made by this head's player:

- `review_defaults_rem.png`, `review_defaults_drag_rem.png`, `review_defaults_drag_cla.png`: the Next row now
  ends with `[skipped: rikku_mug: no Mug command +1]`. Check that it fits the window in both looks and after the
  drag.
- `review_chest_rem.png`: Steal aimed at the chest; the Next row carries the skip reason for a fighter without
  Steal. Check that it reads well beside the chest rules.
- The report's four stills were already looked at.
