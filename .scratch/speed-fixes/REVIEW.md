land with follow-ups
reviewed head 5a27abc4f

# Review of B443 speed-fixes (Opus high)

Lane head e7eb6cefe (report 444362e45), merged with ffxu-dev (b45e04bb2). The review added three commits: two fixes
and one test. Each fix has a test that failed first.

## Findings

1. **Speed restore class (item 1): one gap, fixed.**
   - Every path that saves and restores speed was checked: MinigameSpeed, CutsceneSkip, the two CloisterView holds,
     PauseView, the operations rows, the Game page, mods, the developer panel, battle end, B333 and B43. The lane
     routes every hand setter through `PlayerSpeed` and `NoteHandPickedSpeed`.
   - The gap: the cloister skip's ×8 hold never heard of a hand pick. It gave its saved speed back whenever the game
     sat at ×8, including a ×8 the player picked while the skip ran.
   - Battle end, hotkeys, B333 and B43 neither save nor restore speed.
2. **Skip taps (item 2): no gap, coverage added.**
   - `sample_with` refuses the whole update on any choice: mode 0x62, the flags, MsgTable rows, TO +0x1c/+0x1e, and the
     Select/InputValue pads. That covers choices, name entry (0x4000), shops (0x1000/0x2000), save machine and save
     screen, the menu bank, the menu-open word, the dummy controller, pause, Esc, movies (FMV + window mode),
     CTRL_WORK, and the title and Blitzball maps.
   - Minigames and Blitzball are held by MinigameSpeed and the never-press maps.
   - Our "Skip it?" box shows before the skip starts, and C#'s UI hold (`SetCutsceneSkipUiHold`) covers any FFXU UI
     after that.
   - Timed and auto-close lines are excluded by ATEL type 0x0400, the TO +0x12 timer and flags&0x0f. The rule is a pure
     function (`sample_with(src, hidden, PressRule)`).
   - Only the game's normal message pad handler is tapped, the same thing a player mashing Confirm does, so no script
     grant or flag is skipped.
   - Gap: the existing block tests used a waiting line, not the open rule's new kind of line. A census now covers it.
3. **Fold cap (item 3): one bug, fixed.**
   - With the cost near a tick boundary, auto flipped 8↔9 nearly every update. Light room, ×4: about 20 log lines in
     5 s.
   - The test replaying that boundary saw the cap move 196 times in 200 updates.
   - The fix adds hysteresis (±0.25 tick) and logs only real changes. With it the cap is 1 change in 200, and it still
     follows real cost moves (13 ms → 4, 4 ms → 9).
   - The cap never goes below 2, so it cannot pin a run at ×1. It applies only above ×1 (`capped_dt`) and outside
     `g_SyncOn` voice-synced scenes.
   - It never touches minigames, Blitzball or B43 rooms, because those hold ×1 first. Movies are not affected either:
     they use SyncOn, or C# holds them.

## Fixes

- `35ca56960` lane(speed-fixes): cloister skip keeps a speed picked by hand.
  - `CloisterRules.SpeedToGiveBack`; `CloisterView.NoteHandSpeed`; `PauseView.NoteHandPickedSpeed` now tells the
    cloister too.
  - Tests: `SpeedRestoreTests.TheCloisterSkipGivesBackOnlyItsOwnX8` plus a class census line. Red 2/8, then green.
- `a5702b82d` lane(speed-fixes): fold cap holds still on a tick boundary.
  - `settle_cap` with `FOLD_HYSTERESIS = 0.25`; `Fold.logged`.
  - Test: `a_cost_on_a_tick_boundary_does_not_flip_the_cap`. Red: "the cap moved 196 times"; then green.
- `5a27abc4f` lane(speed-fixes): census every skip block under the open-line rule (coverage).
  - Test: `under_the_open_rule_every_block_holds_over_an_open_voiced_line`, 17 blocks plus movie and Esc.
  - Mutation check: narrowing MENU_MAIN_MASK to name entry only fails the test on "shop".

## Checks

- **r1 at a5702b82d:**
  - native: clippy clean; test linux 27 ok lines, 0 failed; build and install-unity linux ok.
  - `tools/unity.sh check`: FFXU compile ok.
  - EditMode with `Speed|CutsceneSkip|GameFrames|Smooth|PauseView|Minigame|Cloister|QuitCodes|SelfTestRetapGuard|
    FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`: 376/376.
  - Player build ok.
- **5a27abc4f (test only):** clippy clean; `cutscene_skip` 18/18.
- **Sweep `7 15 27`** on the a5702b82d player: 3/3 PASS, 3 exact map/update matches. Mean RGB difference 9.26, 6.89,
  6.68 (median 6.89).

### Fold cap, x-left, exclusive, cap off vs auto

Host-cost runs at the lane head (before the hysteresis fix):

| Room | ×1 | ×2 | ×4 | ×8 | ×16 |
|---|---|---|---|---|---|
| Light (devsave 7), ticks/s | 30.2 / 29.6 | 60.1 / 60.3 | 120.7 / 121.1 | 147.5 / 145.6 | 143.8 / 143.6 |
| Heavy (devsave 1), ticks/s | – | 60.5 / 59.8 | 91.7 / 88.0 | 91.7 / 90.0 | 88.2 / 90.0 |

- In both rooms, ×N is still ×N wherever the host keeps up. Where it doesn't, the cap stays at the game's 9, so no
  speed is lost.

Yunalesca (devsave 100, `--battle=72,0,0`, party 00020401030506ff), 240-frame clips at 60 fps, a5702b82d:

| | ×4 off | ×4 auto | ×8 off | ×8 auto |
|---|---|---|---|---|
| updates/s | 8.5 | 13.0 | 9.2 | 12.7 |
| ticks/s | 75.6 | 69.2 | 85.5 | 75.9 |
| ticks per update | 8.91 | 5.33 | 9.24 | 5.96 |
| updateFFX ms mean / p95 | 92.3 / 158.9 | 55.1 / 69.9 | 85.6 / 101.1 | 57.6 / 68.4 |
| gap p50 / p95 ms | 108 / 215 | 78 / 110 | 106 / 133 | 80 / 103 |
| stepping effect draws | 58 | 9 | 89 | 34 |
| game clock (CSV) | ×3.84 | ×4.02 | ×8.07 | ×8.14 |

- **Speed lost:** −8% ticks/s at ×4 and −11% at ×8, only in a fight the host can't run at full fold anyway. In return:
  +53% (×4) and +38% (×8) updates/s, p95 update work halved, and 6× (×4) and 2.6× (×8) fewer stepping effects.
- The game clock the player sees stays at ×N.
- Auto stays the default, the safe side: it engages only when 9 ticks cost more than the 60 ms budget, and it is never
  below 2.
- In Yunalesca the cap moved 5↔7 six times in about 10 s, following real cost changes (8.2 → 10.7 ms a tick). This
  was not the boundary flapping fixed above.

### Skip, x-left headless, developer saves: open (new default) vs `--cutscene-skip-press=waiting`

| devsave | open | waiting |
|---|---|---|
| 6 | PASS, 6 taps, 14.45 s | PASS, 13.59 s |
| 22 (3 rounds) | PASS, 104/97/99 taps, 37.0 / 30.3 / 28.9 s | PASS, 31.0 / 31.7 / 32.2 s |
| 71 (3 rounds) | PASS, 0 taps, 3.4 / 1.8 / 1.9 s | FAIL r1, then PASS 1.3 / 1.4 s |
| 82 choice, worker 20 | PASS, 1 tap; choice refused | PASS, 1 tap |

- No time is lost with the open rule (the 37 s run came while the box was busy).
- The waiting rule's r1 failure was in the self-test's cancel/restart step ("restart failed: result=Ignored"). It
  happened under the old rule and did not repeat.

## Follow-ups

1. dome04 itself, a voiced line held open at a wait, is still not reproduced on a developer save. Owner check in
   the next build: skip the Dome cutscene with taps on.
2. The `7b@N` host-cost battle stalls at ×4 in both modes ("waiting for the battle to start"). This is a harness issue
   that predates the lane; Yunalesca stood in for it.
3. A cutscene-skip self-test cancel/restart flake was seen once in 3 runs: `TriggerCutsceneSkipForTest` returned
   Ignored right after a cancel.
4. On the off run, the tally's "game time 5.16 s a second" and the CSV's ×3.84 disagree. The tally's window probably
   includes the battle start; the clip CSV is the trusted one.

## Stills and clips

- `.scratch/speed-fixes/review/stills/yunalesca-x4-off-f120.jpg`, `yunalesca-x4-auto-f120.jpg`
- Clips (240 jpg frames at 60 fps, with movers/tracks CSVs): `.scratch/speed-fixes/review/frames/fold-{off,auto}-x{4,8}/`
- Sweep pictures and diffs: `.scratch/sweep/devsave-{7,15,27}.{png,diff.png}`
- Run folders: x-left `speed-fixes-review` removed (827M) and `speed-fixes/.scratch` emptied (771M); nothing on
  x-boss.
