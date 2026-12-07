review selftest-fails: land with follow-ups
77128b71

Reviewer: Opus (high). I reviewed lane B135 at 7fb4488f, merged ffxu-dev at 3f441c53 (22 commits, clean), rebuilt and
installed the native plug-in, and fixed what I found in 3 commits. Player builds were Mono.

## Findings and fixes

1. **High: real regression, fixed in `362d558b`.** The new pose rule "cutscene with no control for 5 s → FAIL" failed
   healthy runs. `--selftest-pose --devsave=6` passed before this lane: Besaid beach gives control back at about update
   1970 (66 s on x-boss, 80 s on x-left). After the lane it failed in 81 s, while the scene was still playing: a
   `--pose-watch=90` run showed updates going 117 → 2744. BenchTest's 8 s rule had the same flaw.
   - Fix: `SelfTestProgress.WaitsForPlayer` is true only for a fully open window with the waiting bit or a choice.
     Only that fails fast: 5 s in pose, 8 s in bench.
   - A cutscene that keeps playing now fails after 3600 game updates (120 s of game time). Counting updates, not
     seconds, gives a slow box more time. Only player control or a battle resets that clock; movies and loads used to
     keep resetting it, which is why save 22 still reached the 240 s timeout.
   - Added an EditMode test and updated the docs.
2. **Medium: product bug from B111 (d93f4c06), fixed in `92e48b2c`.** This explains click-to-move stage 5, and it is
   not a test bug and not the camera switch. The trace shows focus on nothing after stage 2, then
   `TextField#pc-report-input` after stage 3's arrow key, and at stage 5 the hover ran with `textFocus=True`.
   - Cause: the bug-report box is built at boot and kept off screen by translate, so its field stays focusable. UI
     Toolkit's arrow-key navigation moves focus into it.
   - Effect: every FFXU hotkey, and click-to-move hover and click, is refused as typing until a click blurs the field.
     A player's arrow key does the same.
   - Fix: the field is focusable only while the box warms up or is open, the same pattern RoomGraphView uses for its
     search field.
3. **Diagnostics, `77128b71`.** When click-move stage 5 fails, it now logs the pointer gate and the focused element.
4. **Real play is unchanged (no change needed).**
   - `StepPacedTap` holds longer only while the snapshot update is frozen and the game is not paused. The game never
     samples the extra hold, so a press is neither repeated nor dropped.
   - `PickTarget(actor, confirm: false)` is called only by self-tests (WeaponGroup, ReviveTarget, BattleDamage).
     CtbBar uses `confirm: true` and hover uses `HoverTarget`, so a player's hover and click are untouched.
5. **The tap fix is not yet the class fix (follow-up).**
   - `ScanTapRetry` and `SendPointer` are used only by UiSelfTest.
   - NameEntrySelfTest.PressRow, MessageFadeTest.PressRow and MenuOverTest.PressNewGame keep their own touch copies.
   - 42 self-test files still call `host.TapUpdates` directly, with no retry.
6. **Other fast fails hold on the slow box.**
   - Multipart's 5 s message rule: Echuilles PASS (130 s) and Geneaux PASS (172 s) on x-left.
   - The 15 s command-window rule: Echuilles PASS on x-left (24-49 s).
   - Garuda 8,0,4 still fails fast (35-103 s), as intended.

## Checks

| Check | Build | Result |
|---|---|---|
| `unity.sh check` | — | compile ok |
| EditMode filter `SelfTest\|BattleMenu\|GameInput` | before fixes | 48/48 |
| Same filter + `FfxuKeys\|BugReport\|PcMenu` | after fixes | 99/99 |
| Full EditMode | before fixes | 1965 total, 1957 passed, 0 failed, 8 skipped |
| `sweep 7 15 27` | before fixes | 3/3 PASS, 3 exact map/update matches, median / worst 6.891 / 9.282 |

Release checks:

| Check | Box | Before fixes | Final build |
|---|---|---|---|
| cameras | x-left | PASS 30 s | PASS 158 s |
| smoke | x-left | PASS 16 s | PASS 146 s |
| overdrive | x-left | PASS 35 s | — |
| walk | x-boss | PASS 18 s | PASS 18 s |
| menu-open | x-boss | first run FAIL (`open_warm` 14.88 > 6.0 ms, load ~9.5); retry PASS twice | PASS 21 s |

The final-build x-left times are slow because the box was busy (~17 fps); they are not stuck runs.

menu and ux on x-left:
- Before fixes: menu 2/2 PASS (21 s, 21 s); ux 2/2 PASS (36 s, 36 s).
- Final build: menu PASS (86 s); ux PASS (136 s).

Spot checks:
- revive-targets (`--devsave=12 --battle=34,0,0 --party=01000405ff020306`): PASS, 51 s, "all 2 KO'd member(s) listed".
- saves: PASS (19 s before fixes, 19 s on the final build).

Pose:

| Save | Box | Before fixes | After fixes |
|---|---|---|---|
| 6 | x-boss | FAIL 81 s | PASS 79 s |
| 6 | x-left | — | PASS 83 s, 130 s |
| 22 | x-boss | timeout 240 s | fails in 171 s (3600 updates) |
| 1 | x-boss | PASS | PASS |
| 9 Echuilles | x-left | PASS | PASS |

Other runs:
- click-move: x-boss FAIL at stage 5 before fixes, PASS 33 s after; x-left PASS 37 s and 78 s after.
- bug-report: PASS 19 s.
- hotkey-capture: PASS 21 s.
- bench=battle with devsave 9 (Echuilles): PASS, 476 fps.

## Follow-ups

- Move NameEntry/MessageFade/MenuOver's pointer copies onto `SelfTestInput`. Move the direct `TapUpdates` callers
  that wait for a menu to `ScanTapRetry`.
- In the census, the revive-targets row needs `--devsave=12 --battle=34,0,0 --party=...`; without it, it times out.
- menu-open's 6 ms `open_warm` gate failed once on a busy x-boss. release.sh's retry covers it.
- Any other UI built off screen at boot with a focusable text field needs the same rule. Only BugReports does this
  today.
- Not run: the full EditMode suite and the sweep after the fixes. The fixes touch only self-tests and BugReports;
  the filtered suite passed 99/99.
