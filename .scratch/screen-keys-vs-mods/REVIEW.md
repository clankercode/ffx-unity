land with follow-ups
reviewed head 606e60f11

# B569 screen-keys-vs-mods: REVIEW

Reviewer glm-5.4, effort medium. `git diff ffxu-dev...606e60f11` (13 files) read against the brief, RULES.md and the
review prompt's six items; what it left is fixed on top, in seven commits (4378c8514, afbf25ae3, 542d673ad, cc9dc601a,
f5868860e, 7257e0c11, b231f50d6). New head b231f50d6; this file is committed after it. `ffxu-dev` did not move while
I worked (6e9d81eb7 is in HEAD).

## Verdict

The lane's fix is right and covers the brief: T and G are the Sphere Grid's, the grid's labels follow the key, the mod
gets the next free key and names it, and the owner's case (a mod's pause key on T) cannot come back that way. Three
things were left, all fixed here. The table of screen keys was collected with the bindings as shipped, so it held only
the keys that nobody else happened to use, and the rule that keeps the table whole could not see the gap (14 more
keys). The tests that were to guard it all passed on the lane's own bug once the player moves one binding. And
"EditMode cannot press a real T" is not true. Two things are left open. One item of the prompt is not met by the code
and stays a follow-up: Settings > Controls cannot rebind a mod's key (it never could; B91 made those lines read-only),
so a player whose saved key is now refused edits the mod's settings.toml by hand. And a gap older than the lane turned
up in a live run: the rule that asks who holds a key does not see a `--bind=` run rebind (a developer tool, never
saved; follow-up 4).

## Findings

F1 (important, fixed 4378c8514 + cc9dc601a). **`FfxuKeys.ScreenKeys` was 14 keys short, and the rule that keeps it
whole could not see it** (item 1). The lane's census failed a key a view reads raw only when nobody held it with the
bindings as shipped. Fourteen such keys were held, as shipped, by a rebindable default, so they passed: C (the game's
Confirm), X (Cancel), V (Field menu), the arrows (Up, Down, Left, Right), S (L1), D (R1), PageUp (L2), PageDown (R2);
FFXU's walk keys on W, S, D, Camera lock on Tab, the own cameras' field menu on R. Once the player moves or unbinds
that one, a mod's bind took the key from every FFXU menu (Confirm, Cancel, Move, Toggle, paging), from the Status
page (R: Rename) or from the airship list (V: Switch). The table now lists what the screens read raw whatever else
sits on the key: 32 entries. With default bindings nothing changes for a mod: all 14 were refused before, by the same
holder and the same text.
- The test moves every rebindable holder off its default (24 FFXU actions onto spare keys, the game's 14 key actions
  unbound) and then requires read = claimed both ways: 645 files, 178 raw reads (+121 in did-the-player-act checks),
  17 keys listed in the airship list's `Key[]` arrays, 32 claimed. A key read raw that nobody holds then fails it, and
  so does an entry no view reads. Under those settings each entry's refusal names the screen exactly.
- Over-reach: nothing to drop. Raw reads that stay out are held by what is theirs under any bindings (A, Escape, F7,
  F9, F11, F12, Backquote, Backslash: FFXU actions; Home: the game's own PC key; the modifiers). N is read only in
  the battle results' did-the-player-act check, where any key counts. The developer tools and the self-tests stay out
  as before. No key is in the table for a text field or a dev-only panel: the entries are the menus' own Confirm,
  Cancel, Move, Back, Toggle and paging. A mod's key is silent under a dev-tool capture and while a menu or a text
  field has the keys, so those never clash with a mod's bind.
- `ModConflict` names the screen: `HeldOutsideScreens(prefs, key) ?? ScreenHolder(key)`. The refusal reaches the
  mod's answer (`false, "T is held by FFXU: Sphere Grid (Grid Stats)"`) and the host's log line
  (`ffx mods: <mod>: key T for 'pause' not bound: T is held by FFXU: Sphere Grid (Grid Stats)`). Where an FFXU
  action shares the key by default (Tab with Camera lock, R with the own cameras' field menu), that action is named
  while it sits there and the screen once the player has moved it, as for any other holder.

F2 (fixed afbf25ae3). **The mod's own log named the wrong key.** `bind_key` logged the last refusal under the first
choice's name: with P, Y and L all taken it said "key P for 'pause' is <why L was refused>; bound Numpad0 instead",
and a key the player saved in settings.toml that FFXU now refuses (T) was reported as if the mod's first choice had
been refused. Every refusal is now logged with the key it names; the player's own key is named as such, with where to
pick another ("no key for 'pause': T is held by FFXU: Sphere Grid (Grid Stats) (the player's own key under [keys] in
settings.toml: pick a free one there); the battle panel's buttons do it").

F3 (fixed afbf25ae3, item 4). **Step had no key on a typical settings file.** Default settings with Smarter
Autobattle on alone: pause Y (P is FFXU's pause key), step O, as the lane says. With every bundled mod on and FFXU's
keys as shipped: pause Y, step L (O is Mix Tracker's). With every bundled mod on and the player's FFXU keys moved
(pause key onto Y, free camera onto P): pause takes L, and Step's choices O, L, Y were the mix tracker's, the mod's
own pause key and FFXU's, so Step had none. Numpad0 is its fourth choice: pause [L], step [Numpad0]. Y, L and Numpad0
are free of FFXU actions, screen keys, the game's keys and the bundled mods on both settings files (test
`ModdingTests.B569PauseAndStepEachGetAKeyWithEveryModOnAndPauseMovedOntoY`). The panel names the key it got ("Pause
[L]", "Step 1 Turn [Numpad0]"; in the player a key shows by its display name, e.g. "Num 0"). Only smart-autobattle
has a fallback list; mix-tracker (K, U, J, O, I) and encounters (H) ask for one key each.

F4 (ok, item 3; tests added in cc9dc601a). **The Sphere Grid has one rule.** `StatsKeyFree()` and `AutoKeyFree()` ask
`FfxuKeys.ScreenKeyFree`; T and G act only through them, and the title, the toolbar button and the Auto-fill button
take their "[T]" and "[G]" from `StatsKeyHint()` and `AutoKeyHint()`, which ask the same gates. The lane's code was
right. `ScreenKeyRuleTests.ALabelThatNamesTheGridsKeysComesFromTheGate` keeps every "[G]" and "[T]" the view writes
inside those helpers or a gate. No test covered Auto-fill's label:
`SphereGridStatsTests.AutoFillNamesItsKeyOnlyWhileItIsTheGrids` does now (the free camera's key onto G: the button
reads "Auto-fill", the stats labels keep theirs).

F5 (partly a follow-up, item 2). **A saved key that is now refused.** Cleanly unbound, yes: the mod runs (no error), T
is not taken, the panel shows "Pause" with no key it does not have, Step keeps its own, and the log says who holds T
and where to pick another. A free key in the same file binds when the mod is read again, which the file watcher does
on save (test `ModdingTests.B569ASavedKeyTheGridKeepsLeavesTheActionUnboundAndTheLogNamesTheHolder`).
**Settings > Controls cannot rebind it**: the "Mod keys" lines are read-only and say a mod's key is set in its
settings.toml. The lane's REPORT said the same wrong thing ("until rebound in Settings > Controls"); the docs now say
what is true. The rebind row is follow-up 1. Noted on the way: `ModHost.SaveModSettingsFile` rewrites
`<data>/mod-settings/<id>.toml` with declared rows only, so a `[keys]` table written there by hand is lost at the
player's next change on the Mods page. The docs point to the mod folder's settings.toml, which is safe.

F6 (fixed cc9dc601a, item 5). **The tests.**
- "EditMode cannot press a real T (Input System 1.20.1 editor update)" was not true. In edit mode the Input System runs
  editor updates only, and that update never stamps a device with the step its state changed in, so
  `wasPressedThisFrame` stayed false however the state got there. The test's frame helper runs the editor update,
  puts that stamp on its keyboard and writes the state to the device; a key pressed again needs a frame without it
  first (the same state as the frame before is no change, so no press).
  `ModdingTests.B569TheStatsKeyOpensThePanelWithSmarterAutobattleLoaded`
  presses T with the mod loaded (the grid reads it; the panel opens and closes), then moves the free camera's key onto
  T: the grid does not read it, the panel stays, and the title and the button drop "[T]".
- The lane's rules were checked with the bindings as shipped only (F1).
- Fail first, and how: `review/failfirst.sh all` copies the three fixed files aside, puts the lane's lines back
  (the `ModConflict` line without `ScreenHolder`, the mod's choices `{ "P", "T", "G" }` / `{ "O", "L", "Y" }`, the
  grid's unconditional "[T]"/"[G]" labels), runs the filter, and restores the files on exit; I checked `git status`
  and the three lines afterwards. On ffxu-dev itself the new tests do not compile (no `FfxuKeys.ScreenKeys`), which
  is the lane's own fail-first run. Result with the fixes reverted: **709 total, 699 passed, 9 failed, 1 skipped**:
  1. `ScreenKeyRuleTests.AModCannotTakeAKeyAScreenReadsForItself`: "T is Sphere Grid's (Grid Stats): a mod may not
     take it Expected: not null But was: null".
  2. `ScreenKeyRuleTests.EveryKeyAScreenReadsForItselfIsRegisteredInFfxuKeys`: LeftArrow, RightArrow, D ... "read
     here but nobody holds it for FFXU once the default bindings move".
  3. `ScreenKeyRuleTests.ALabelThatNamesTheGridsKeysComesFromTheGate`: three ungated label lines in the view.
  4. `ModdingTests.B569SmarterAutobattleLeavesTheGridsKeysAndNamesTheOneItTook`: T held by the mod.
  5. `ModdingTests.B569TheStatsKeyOpensThePanelWithSmarterAutobattleLoaded`: "T is the grid's with the mod loaded:
     the grid reads it Expected: True But was: False".
  6. `ModdingTests.B569ASavedKeyTheGridKeepsLeavesTheActionUnboundAndTheLogNamesTheHolder`: "T stays the Sphere Grid's:
     nothing was taken Expected: null But was: mod Smarter Autobattle: Pause / Resume".
  7. `ModdingTests.B569PauseAndStepEachGetAKeyWithEveryModOnAndPauseMovedOntoY`: "the pause key is no screen's
     (Sphere Grid) Expected: not equal to T But was: T".
  8. `SphereGridStatsTests.StatsLabelsNameTheKeyOnlyWhileItIsTheGrids`: "the title names a key only when it works".
  9. `SphereGridStatsTests.AutoFillNamesItsKeyOnlyWhileItIsTheGrids`: "the button names a key only when it works".
- No assertion was weakened. Every test method of the lane's is still there (3 + 1 + 10 tests then, 3 + 4 + 11 now).
  Four of its assertion lines changed form, each into a stricter or the general one: `ScreenKeys.Length >= 18` is
  `>= 32`; `refused Does.Contain(screen.Screen)` as shipped is, under moved settings, the exact string "{key} is held
  by FFXU: {screen} ({use})" (as shipped, an action sharing the key is named first, as before); `ScreenKeyFree(prefs,
  key)` true for every entry as shipped is "true whenever the screen's own claim is its only holder", which holds as
  shipped for the keys that have no other holder and for all 32 once the others move; `reads > 200` over all raw reads
  is `reads + activityReads > 250`, plus `reads > 150` for the reads outside the did-the-player-act checks. The
  airship list's `listed >= 12` I had lowered to 10 while the count was wrong; it is 17, and the lane's 12 is back
  (7257e0c11).

F7 (fixed 542d673ad). **The self-tests.** `pausekey` failed only when the mod's pause key was P, T or G; any other key
that is not the mod's passed. It asks `FfxuKeys.ModConflict` for the key it was given and fails naming the holder. The
Sphere Grid `stats` self-test checked the title only, and its round for "somebody else holds T" failed a tap that did
nothing (it wanted the panel to flip both times), so the case dev-tools.md described could not pass; it now checks the
title, the button and Auto-fill against the gate, and expects the tap to follow T only while T is the grid's.

F8 (fixed f5868860e + b231f50d6, item 6). **Docs.** docs/modding.md listed 17 keys (numpad Enter, in the table, was
left out) and said a press is raised "outside menus and text fields"; it now lists the 32, says a screen keeps its key
whatever else sits on it (Tab), and that a refused saved key is changed in the mod's settings.toml, read again when
saved. docs/dev-tools.md described the stats round as it was meant, not as it ran. My first fix (f5868860e) said the
round takes "somebody else's T" from `--mods` and `--bind=free-camera:T`. With `--mods` T is still the grid's, so
that run checks the grid's own case, not the other one; the `--bind=` claim was wrong (F10). b231f50d6 says what the
round does, that `--bind=` does not reach it, and that the "somebody else's T" case is the EditMode test's. Both files
now match the code.

F9 (the lane's REPORT.md, left as the lane wrote it). Not right in it: "registers 18 screen keys"; the census line
"17 listed keys: all held for FFXU" is true only with the bindings as shipped; "it gets Y with all bundled mods on
(Step: L)" only with FFXU's keys as shipped; "until rebound in Settings > Controls"; "EditMode cannot press a real T".

F10 (older than the lane; docs corrected in b231f50d6; follow-up 4). **The rule that asks who holds a key does not see
a `--bind=` run rebind.** A third live run of the stats self-test, with `--bind=free-camera:T`, failed: "stats key
check: T is the grid's (header '▾ Grid Stats [T]') but tap 2 left the panel closed"; the log has the camera going Free
on the first tap and back to Game on the second. `--bind=` changes where an action listens in this run
(`FfxuKeys.Build()` overlays it on the dispatch table), but `HeldOutsideScreens` looks every action up by its saved
key, the lookup the Controls page's conflict rule has always used. So `ModConflict`, `ScreenKeyFree` and the Sphere
Grid saw T as free while the free camera also read it. The hint lines and the Controls page show saved keys for the
same reason. A player cannot meet this (`--bind=` is a run argument and is never saved), and the lookup is not the
lane's, so I did not change it in this review: it needs its own test and a look at every caller.

## Checks (committed tree, head b231f50d6)

Filter: `SphereGrid|ModKeys|FfxuKeys|Modding|SmartAutobattle|ScreenKey|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
(709 tests; the first six name the lane's classes, the rest are the rule guards).

- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok, "selects all 3" (the three test classes
  with lines added on the branch: ModdingTests, ScreenKeyRuleTests, SphereGridStatsTests).
- `tools/unity.sh check`: "FFXU compile ok".
- `tools/unity.sh test EditMode "<filter>"`, from the result XML: **709 total, 708 passed, 0 failed, 1 skipped**.
  The same filter on the working tree before the commits (12:20): 709 / 708 / 0 / 1; on f5868860e and on 7257e0c11:
  709 / 708 / 0 / 1. The skipped test is `ModdingTests.Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere`
  (needs the game).
- Fail first, fixes reverted, same filter: 709 / 699 / 9 / 1 (F6).
- `tools/unity.sh build linux64` on f5868860e: "FFXU build linux64: Succeeded (0 errors)". The two commits after it
  change a test's threshold, a comment and docs only; the player the live runs used is that build.
- Live, x-left, hidden runs (`tools/xleft.sh run --headless --timeout 240`, developer saves, `--mods`, the player
  synced from 7257e0c11's tree, i.e. that build; the fixes change runtime behaviour, so the lane's two self-tests,
  and the stats one once more with a run rebind):
  1. `--selftest-sphere-grid=stats --devsave=109 --assume-focus --sphere-shots=shots-stats`: rc=0, PASS ("stats key
     T free=True panel back to True header='▾ Grid Stats [T]' button='Stats [T]' auto='Auto-fill [G]'").
  2. `--selftest-smart-autobattle=pausekey --devsave=7`: rc=0, PASS ("ffx mods: smart-autobattle: key P for 'pause'
     not bound: P is held by FFXU: Pause game (free camera)", bound Y; "key O for 'step' not bound: O is held by mod
     Mix Tracker: Collapse Mix Tracker", bound L; "pause key Y, panel says 'Pause [Y]'").
  3. The first one again with `--bind=free-camera:T`: rc=1, FAIL, as in F10.
  The run folders are removed from both boxes.
- Evidence: `.scratch/screen-keys-vs-mods/review/` (`results.py`, `coverage.txt`, `census2.py`, `failfirst.sh`,
  the logs and result XMLs of every run).

## Follow-ups

1. **Rebind a mod's key in Settings > Controls** (review item 2, not met). Sketch: a press-to-capture row per mod key
   under "Mod keys" (the Controls page's `Binding` row, with a mod-key mode), which writes
   `[keys]\n<name> = "<Key>"` for that mod into `<data>/mod-settings/<id>.toml` (the folder FFXU already writes; a
   bundled mod's own folder is not always writable), makes `SaveModSettingsFile` keep that table, and reloads the mod
   so its script re-binds from `[keys]` and its panel names the new key; a key somebody else holds is refused naming
   the holder, as for an FFXU action. Until then the note on the page says where to change it.
2. `bind_key` in smart-autobattle tells "the player's own key" from the refusal's text. A key shown under another
   name on the last choice (Numpad0 as "Num 0" in the player) adds the settings.toml hint when no own key was saved.
   Cosmetic. A host answer that says which key it tried would remove the guess, and one key name everywhere would
   also settle the panel's "Numpad0" against Controls' "Num 0".
3. The lane's left-over: `CapturePng` in the smart-autobattle self-test writes no file extension.
4. **Make the holder rule see `--bind=` run rebinds** (F10). `FfxuKeys.HeldOutsideScreens` (so `ModConflict`,
   `ScreenKeyFree`, the Sphere Grid's `StatsKeyFree`) looks an action up by its saved key only, while dispatch follows
   the run's `--bind=`; hint lines and the Controls page show saved keys too. Either all of them ask the one resolved
   table, or the Sphere Grid stats self-test says plainly that a `--bind=` on T is not the "somebody else's T" case.
   Developer tool only.

Owner check: mods on. Sphere Grid: T opens Grid Stats, the title reads "Grid Stats [T]", the toolbar "Stats [T]",
Auto-fill "Auto-fill [G]"; T again closes it. In battle Smarter Autobattle's panel names its pause key (Y on default
settings) and that key pauses and resumes; Step has its own (O, or L while Mix Tracker is on). Settings > Controls >
Mod keys lists them. A player who saved `pause = "T"` in the mod's settings.toml: pause has no key and the log says T
is the Sphere Grid's; change the file to a free key.
