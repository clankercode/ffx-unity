land with follow-ups
reviewed head 193d86cdf

# B306 cloister-followups: review (Opus, medium)

Reviewed the lane's `b41e50bce` (diff `ffxu-dev...b41e50bce`), merged `ffxu-dev` (fbe8e4578, 61 commits, no
conflicts), one review fix on top. Every check below ran on head `193d86cdf`.

## Findings

1. **Focus (Status right column, Arena generic list): correct, nothing lost.** Neither ScrollView was ever reached
   through UI Toolkit focus. The Arena list moves by the game's own scans (keys and pad map to them; `OnWheel` taps
   `ArenaDriver.ScanUp/ScanDown`). The Status right column scrolls with the wheel, which UI Toolkit sends to the
   element under the pointer, focusable or not. The only thing focus could do was let Tab or Left land on a hidden
   scroller. `FfxuKeys.DisableFocusRecursive` matches the other columns and the 16 other call sites.
   - Live after (this head): `--selftest-status-page --devsave=7` PASS on x-left (base folder) and on x-boss. It opens
     Status, switches members with L1/R1, opens and leaves the sub-page, then does the same on Overdrive, all through
     game scans, keys and pad alike.
   - `--selftest-arena=help --devsave=82` PASS on x-boss: the generic `sa_menu` list is shown, then closed.
   - Before, the same Status test on the 165 player (no fix): PASS. The page took the same input before and after. Only
     the hidden focusable scrollers are gone (the lane measured 8 on 163/164, 0 now).
   - A first Status run on x-left (three players on the box) FAILED "timed out opening Status (mask=0x4)": the Triangle
     menu hadn't opened within 10 s, before any page code ran. Its reruns on both boxes passed, and the 165 player
     passed too. It is load, not this change (follow-up 3).
2. **Page test covers every page, by reflection.**
   - `FieldMenuPagesTests.NoFieldMenuPageKeepsAControlThatCanTakeFocus` takes every concrete `IFieldMenuPage` in the
     assembly and builds each one as `FieldMenuView` does (`(root, null)`). A page added later is covered with no list
     to update.
   - Mutation (mine): with `FfxuKeys.DisableFocusRecursive(_genericList)` commented out in `ArenaPage.cs`, the test
     FAILS with `ArenaPage: ScrollerSlider#unity-slider VisualElement# Scroll...`. Restored afterwards.
   - Limit (noted in the test): it sees only what a page builds in its constructor, not on first show.
3. **IsDev gate: right on both sides.**
   - `BuildFlavor.IsDev` is false only with the `FFXU_RELEASE` define (`FFXU_RELEASE=1`, production).
   - `tools/release.sh` builds progress players with plain `tools/unity.sh build linux64` (`FFXU_RELEASE` defaults to
     0), so they stay dev and still run every self-test.
   - Its five player checks (cameras, smoke, overdrive, walk, menu-open) include no cloister test, and none of their
     installers is IsDev-gated.
   - Production players don't install either cloister self-test.
4. **Settle loop: can't pass early or hide a stall.**
   - It breaks only on `PlayerControl` in a new map with no map change.
   - A battle, its results or name entry hold it at most 90 s in a row (`actedSince`), a scene (dialogue or a choice)
     60 s.
   - The run-wide deadline (`Late()`) and the 5 s no-update stall still apply on top. Failure messages name what the
     loop was behind.
   - A battle the walk can't win (no `--cloister-win-battle`) fails at 90 s and says so.
   - Not exercised live (no walk reaches a battle, results or name entry after a transition); the lane says the same.
5. **Manual check's deadline was too tight. Fixed.**
   - On x-left (this head), `--selftest-cloister-manual` passed at t=179.1 s against 180 s.
   - The Kilika warp alone took 149 s (t=17.3 → 166.2 s). The lane's x-boss run had already failed "timed out warping
     to Kilika".
   - The default is now 300 s. The warp's steps keep their own limits and every stage still fails on a 5 s stall, so
     the extra room hides no hang.

## Fixes

- `193d86cdf` review(cloister-followups): manual cloister check gets 300 s, timed lines.
  - `DefaultTimeoutSeconds = 300`; `--selftest-timeout` still overrides it.
  - Every `Say` line and the PASS/FAIL line carry `t=…s` since start-up, so a slow run shows which stage took its time.
  - `docs/dev-tools.md` updated. No EditMode test: it's a timeout constant and log text. The live run is the check.

## Checks (head 193d86cdf unless noted)

- `tools/unity.sh check`: `FFXU compile ok` (merged head and after the fix).
- `tools/unity.sh test EditMode "StatusPage|Cloister|FieldMenu|Arena"`: 81/81 passed, before and after the fix.
- Mutation: the page test fails without the Arena call (above).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- x-left, windowed: `--selftest-cloister-manual --devsave=7 --assume-focus --mute`. Result: `PASS: ordinaryChoice=True,
  manual=True, sphere=True, start=True, hiddenFocus=0, layoutWarnings=0 (t=179.1s)`.
  - GPU during the run: others 13.6% on average, box CPU 40%.
- `--selftest-status-page --devsave=7 --language=en --assume-focus`: PASS on x-boss; FAIL once on x-left under load
  (finding 1). Same test on the 165 player (no fix), x-left: PASS.
- `--selftest-arena=help --devsave=82 --assume-focus` on x-boss: PASS.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloister-followups-review tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact
  map/update matches, worst mean RGB difference 9.371/255.
- Boxes cleaned: x-left and x-boss `clean --all` for both review folders.

## Follow-ups

1. Live coverage of the settle loop's battle/results/name-entry branch: a `--selftest-cloister` walk whose transition
   opens a battle (with and without `--cloister-win-battle`), to see the 90 s fail message once.
2. The Kilika warp takes about 150 s of the manual check on x-left. A `--loadpack` start or a faster warp would cut it
   (B309 warp-settle may help).
3. `StatusPageSelfTest.OpenMainOption` gives the Triangle menu 10 s to open; it missed that once on a busy x-left.
   Something like the cloister's split (stall check plus a wider stage limit) would stop false fails.
4. From the lane's report, still open: eight self-tests call `RequestBattleWin()` with no `BuildFlavor.IsDev` gate
   (EnemyEditor, AbilitiesPage, CutsceneSmooth, ItemsPage, PartyBars, PartyPicker, Pose, BattleMenuUx). Gate the
   class (RULES "fix the class").
5. The page test checks constructor-built controls only. A page that builds a ScrollView on first show is caught only
   by the live cloister check.

## Owner check

In the next progress build, on any save: open the Triangle menu, go to Status, switch characters with L1/R1 and scroll
the right column with the mouse wheel; then press Tab and Left in the field once the menu is closed. The column should
still scroll, and nothing should take the keys away from the game. At the Monster Arena keeper (or Triangle › Help),
move through the list with arrows and the wheel. It should move as before.
