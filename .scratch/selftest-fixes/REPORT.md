ready 5421b8d9

# B213 selftest-fixes: three self-test faults from reviews

Branch `lane/selftest-fixes`, `ffxu-dev` 75a9e0bc merged (e7ac546b, 1a5f8007; no conflicts). The last commit is a
README note; the player and the checks below are from the tree before it (1a5f8007). Evidence is this folder:
`summary.txt` has one line per run (`TAG host rc secs :: verdict`), with the runner's `TAG.out` and the player's
`TAG.log` beside it. Every run is a hidden player through `tools/xleft.sh` on a developer save. No picture was
opened; everything below comes from log lines and numbers.

Short of the brief: item 3 does not reproduce (fixed by B135 before this lane); item 4 was done the other way
round (the C# copy of the rule removed, since the live rule is native), see below.

## 1. Cutscene skip stall check: fixed (two causes)

**Cause A, the brief's.** `CutsceneSkipSelfTest.cs:119` mixed `World.EventFrame` into the progress key, and the
key was the stall motion (`:146`). The frame goes up on every update an event runs, so a line that waits for
Confirm and never gets it always looked like progress; only the 180 s timeout fired.

Fix, `Runtime/SelfTests/CutsceneSkipSelfTest.cs`:
- `ProgressKey` (`:149-175`) is state only: map, story, the running event's name, control, map change, scene
  load, battle, pause, the main menu mask, and every open window's number, state, mode, flags, choice cursor,
  pick and text bytes.
- `StallMotion` (`:191-195`) adds `EventFrame` only while no window is open: a silent scene (a camera move, a
  walk) has no other sign of life.
- `WaitsWithoutATap` (`:203-204`) and `HeldLegitimately` (`:242`): a window no tap of the check's can end (a
  voiced line, a timed caption, a choice) and a movie are held like a room load, for at most 60 s of one still
  stretch. Without that hold every voiced line longer than 5 s would fail.
- The dead `_lastProgressKey` / `_progressAt` fields are gone.

**Cause B, found live.** With `--devsave=6` the check started on the title's map (the PC menu is warm before
the developer save has loaded); the skip's rule refused it and the check failed at once: `start failed:
result=Ignored` (`before-cutscene-skip-6-1`, 12 s). So the brief's "cutscene skip on a save with dialogue"
could not pass at all.

Fix: `SceneArrived` (`:215-216`) and `InTheScene` (`:219`). Skip mode starts once the save's scene has arrived
(past the title and logo maps, no load under way) and `CutsceneSkip.CanStartInEngine` lets it (`:395-409`);
natural mode likewise (`:464-479`). A movie before the scene is skipped first (`:257-267`). Five seconds in
the scene with nothing to skip fails and says which: control back, or what the rule refused (choice, menu,
capture, save screen) (`:413-421`, `:467-471`).

**The live proof, a planted stall.** `--skip-plant-stall` sets `GameInput.DroppedTapScan` (`Runtime/GameInput.cs:191`;
one compare in `TapUpdates`, `:200`), so every Confirm tap the skip queues is dropped and worker 7's first line
on Besaid Beach never advances. `--skip-trace[=S]` logs key and motion every S seconds. Command:
`--devsave=7 --selftest-cutscene-skip=choice --choice-worker=7 --skip-trace=0.5 --skip-plant-stall`.

| run (hidden x-boss) | player | result |
|---|---|---|
| `before-cutscene-skip-6-1` | base 78ce422d | FAIL `start failed: result=Ignored`, 12 s |
| `before-cutscene-natural-6-1` | base | PASS, 77 s |
| `oldkey-choice7w7-plant-1` | experiment: this lane with the old key | FAIL `timed out in phase 2`, 189 s |
| `final2-cutscene-skip-6-1` | this lane | PASS, 21 s (skip 8.46 s, speed 1.5 back) |
| `final2-cutscene-natural-6-1` | this lane | PASS, 76 s |
| `final2-choice7w7-plant-1` | this lane | FAIL `CutsceneSkip stalled for 5 s in step choice skip phase 2`, 18 s |

- Old key, planted: 350 trace lines hold 3 distinct state keys and 350 distinct motion values. The window sat
  at `state 2, mode 10, 63 bytes` for 347 lines while 1368 taps were dropped.
- New key, planted (final player): key and motion are one value, `4749bef57707dd36`, from 5.09 s on while
  the taps count up; the check fails 5 s later.
- Skip and natural end in the same state: map 70, story 113, party `00ffff/ff…`, gil 465.
- The experiment player was the committed tree with one uncommitted line in `StallMotion` (the frame always
  combined), built to a scratch copy and never committed.

Tests, `Tests/EditMode/CutsceneSkipSelfTestTests.cs` (7): the key ignores the frame while a line waits; another
line, event, cursor, pick or state changes it; a silent scene moves with the frame; a stuck line fails at 5.0 s
with the frame running; a window no tap ends is held to the cap, then fails; the title and logo maps are not
the scene; the drop seam drops only Confirm, only while set.

Docs: `Runtime/UI/README.md`, the `--selftest-cutscene-skip` entry (flags, stall rule, holds, the example).

## 2. Multipart self-test on a scripted tutorial battle: skips

`Runtime/UI/Battle/MultipartBattleSelfTest.cs`: B135 had turned the wait into a 5 s FAIL (rc 1). Now the
battle is skipped: `ScriptedDialogueHoldsTheMenu` (`:794-798`) is true when the world is drawn, the command
menu is closed and a message window is open; after 5 s (`ScriptedDialogueSeconds`) in `WaitReady` (`:323-333`)
the check ends with `Skip` (`:831-838`), exit 0 (`QuitSoon`, `:841`). The line names the battle, its open
windows and a battle that passes. `docs/dev-tools.md:12` says so, including that a SKIP has no PASS line, so a
release check that needs one still fails.

| run (hidden x-boss) | player | result |
|---|---|---|
| `before-multipart-garuda-1` | base | FAIL `scripted tutorial battle … requires a non-tutorial battle`, rc 1, 34 s |
| `final2-multipart-garuda-1` | this lane | `ffx selftest multipart: SKIP (scripted battle in /btlmap/bsil/bsil05_a/ (8-0-4): message windows stayed open for 5 s with the command menu closed …)`, rc 0, 32 s |
| `final2-multipart-7-910-1` | this lane | PASS, rc 0, 22 s (Echuilles: 7 CTB avatars, 5 target rows, a hit) |
| `final2-multipart-7-300-1` | this lane | PASS, rc 0, 20 s (Piranha A and B: 4 avatars, 2 rows, a hit) |

Tests, `MultipartBattleSelfTestTests.cs` (2): the rule needs the world drawn, the menu closed and a window
open; the skip waits 5 s.

## 3. `--selftest-ux --devsave=7` at the save-sphere choice: does not reproduce

Before (base player): 4/4 PASS, Fast 31 and 31 s, Classic 30 and 31 s. This lane: x-boss 4/4 PASS (30 s each),
x-left 2/2 PASS (31, 32 s); `before-ux-*`, `after-ux-*`, `final2-ux-*`, `final2-xl-ux-*`.

The B98 review wrote the follow-up on 2026-12-06. B135 fixed it on 2026-12-07 (4f536701): single-shot taps
could land during a choice window's fade-in and were lost; `SelfTestInput.ScanTapRetry` now retries, paced by
game updates and real time. That commit already recorded 3/3 PASS on hidden x-boss. Nothing changed here, and
no input bug was found.

## 4. B98's rule copies: removed, not routed (a deviation)

The brief asked to route the live code through `MessageSkip.DecidePress` / `EffectiveLock*` / `WindowKind`.
That cannot be done as asked: the live rule is not C#. It runs in the native library
(`native/ffx-unity-core/src/msg_skip.rs`: `compute_fast_lock_ticks`, `is_eligible`, `Slot::decide_press`),
so the C# functions were a second copy of it, and routing native through managed code per update would be
neither quick nor safe. One rule now exists, the native one.

- `Runtime/UI/MessageSkip.cs` is 40 lines: the setting, its command-line override and the labels. The doc
  points at the native rule. Removed: `LockDivisor`, `FloorSeconds`, `WindowKind`, `PressOutcome`,
  `IsEligible`, `EffectiveLockTicks`, `EffectiveLockSeconds`, `DecidePress`. Nothing else used them (grep).
- `Tests/EditMode/MsgSkipTests.cs` keeps the 2 setting tests and drops the 4 that tested the copy. The same
  vectors are native tests: `fast_lock_ticks_is_one_tenth_ceiling`,
  `eligibility_excludes_classic_voiced_captions_choices_numbers_tutorials_and_battle`,
  `press_decision_enforces_tick_lock_floor_and_double_press_guard`; the live check is `--selftest-msg-skip`.
- If you want C# tests of the rule after all, the way is a native test export, not a C# copy.

## Checks (tree 1a5f8007, player built from it after a native rebuild)

- `tools/unity.sh check`: `FFXU compile ok`, 0 `error CS` (`final2.log`).
- EditMode `CutsceneSkip|Multipart|MsgSkip|MessageSkip|SelfTest`: 85/85 passed, 0 failed
  (`final2-editmode-filter.xml`); of them `CutsceneSkipSelfTestTests` 7, `MultipartBattleSelfTestTests` 2,
  `MsgSkipTests` 2, `CutsceneSkipTests` 18.
- Full EditMode (shared `GameInput` touched): 2772 tests, 2755 passed, 0 failed, 17 skipped (ignored)
  (`final2-editmode-full.xml`).
- `tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS, 3/3 exact map/update matches; mean RGB difference
  9.262 / 6.895 / 6.681 (`final2-sweep.log`, `final2-sweep-report.md`).
- Live runs: hidden x-boss unless marked; one player at a time.

| check | result |
|---|---|
| `--devsave=6 --selftest-cutscene-skip` | PASS, 21 s |
| `--devsave=6 --selftest-cutscene-skip=natural` | PASS, 76 s |
| planted stall (above) | FAIL in 18 s, the 5 s stall line |
| `--devsave=7 --selftest-multipart --battle=8,0,4` | SKIP, rc 0, 32 s |
| `--devsave=7 --selftest-multipart --battle=9,1,0` and `3,0,0` | PASS, PASS |
| `--devsave=7 --selftest-ux`, Fast twice and Classic twice | 4/4 PASS |
| the same two on x-left | 2/2 PASS |

**Cost:** not applicable. The change is self-test code; the only line on a live path is one integer compare in
`GameInput.TapUpdates`, which runs when a tap is queued, not per frame. The sweep's update counts are exact.

**Owner check:** nothing to try.

## Found on the way, not changed here

- **The same fault in the live skip.** `Runtime/UI/CutsceneSkip.cs:338` mixes `World.EventFrame` into its own
  `ProgressKey`, used by the tutorial stall stop (`:477-490`, 10 s). That stop can never fire while an event
  runs. The file is B215's, so it was left alone; the fix is the same as item 1's.
- **`--selftest-cutscene-skip=choice` cannot pass on devsave 7.** All 80 workers 0-79 were tried on x-left
  (`cw-*`): 72 do not talk, 2 talk with no plain waiting line (33, 34), 5 give lines that end with control
  (3-7), 1 opens a choice at once (18). With the default worker the confirm tap talks to nobody
  (`no plain waiting line opened 5s after talk`). No passing run of this mode is recorded anywhere in
  `.scratch/landed` either. It needs a save and NPC with a plain line before a choice, or the choice check
  folded into skip mode. Noted in the README.
- **Skip mode fails where the skip does its job.** Developer saves 8-34 in skip mode on x-left
  (`survey-skip-*`): 25 PASS, and 2 FAIL with `stopped for Choice, expected Control` (save 24, the scene ends
  in a choice) and `stopped for Battle, expected Control` (save 29, the scene runs into a battle). Those
  stops are the live skip's by-design reasons; the check treats only `Control` as a pass. Most of the 25
  pass after about 3 s (the save opens in its entrance event); saves 22 and 30 are real scenes (41.5 s and
  59.9 s at 8×). No false stall appeared on the loaded box: two players at once, 17 to 336 s of wall time for
  runs that last a few game seconds.
- A multipart SKIP has no `ffx selftest: PASS` line (as `--selftest-pose`'s SKIP), so a release check that
  needs the line still fails on it; written in `docs/dev-tools.md`.

## Cleanup

Run folders removed on x-left and x-boss; the two scratch player copies (`player-after`, `player-x1`) deleted.
