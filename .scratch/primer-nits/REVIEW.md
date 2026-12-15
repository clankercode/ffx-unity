land with follow-ups
reviewed head 96167aa3f

# Review of B370 primer-nits (glm54)

Branch `lane/primer-nits`. The lane's head 96167aa3f was behind `ffxu-dev`, so that was merged first (c2e63e711).
While the review ran, `ffxu-dev` moved 43 commits ahead again; it was merged once more (eb696d2f6, no conflicts).
The head to land is eb696d2f6: 96167aa3f, the two merges and three fix commits.
Evidence files are in `.scratch/primer-nits/review/`.

The lane's own work stands: every cheat the host refuses goes through one `RefuseCheat` (a log line with what was
asked and the whole reason, a reason-first toast, the whole reason as the answer to the mod); `NO_GAME_MAPS` and
`no_game_map()` take the place of the five former lists; its two new tests fail on `ffxu-dev`'s host code.
The review changed four things:

| Finding | Fix | Fails before | Passes after |
|---|---|---|---|
| F1 four reasons said short, all others whole | 1aca8c439 | `fail-first-review.xml` (3 of 4) | `f1-run2.xml` (3 of 3) |
| F2 a wide toast was cut only by the feed | 935fbd493 | `fail-first-f2c.xml` (2 of 3) | `f2-run8.xml` (6 of 6) |
| F0 two live self-tests fail | 02f122f0b | 2 live runs FAIL | 2 live runs PASS |
| F3 the Mods page's note lost the reason | 02f122f0b | `fail-first-f3.xml` (1 of 1) | `f3-run2.xml` (185 of 186) |

## Findings and fixes

### F0. Two live self-tests fail with the lane's toasts (a regression), fixed in 02f122f0b
With the lane's code (c2e63e711), hidden on x-boss, developer saves only:
- `--selftest-mod-actions`: `FAIL (selftest-mod-actions: no refusal under the list: 'Grant AP & Spheres: cheats are
  off')` (`prefix-run-mod-actions-player.log`). Step 3 waits for "Allow cheat mods" in the note under the Mods
  page's list.
- `--selftest-airship-helper`: `FAIL: expected 1 refusal toast, got delta=1, last='Airship Helper: cheats are off'`
  (`prefix-run-airship-helper-player.log`). Step 1 looks for the word "refused", which the reason-first toast no
  longer has.

Both now compare with the exact toast (`ModHost.CheatRefusalToast`); the airship one also measures the row on screen
against `PickupFeed.TextMaxWidth`. Their runs before and after the fix are the fail-first and the pass evidence
(under "Live").

### F1. Only four reasons were said short (item 2), fixed in 1aca8c439
`ToastReason` knew `CheatsOff` and the three save-scan reasons. Every other reason reached the toast whole, and the
feed's ellipsis cut its end. From the fail-first run: the toast was
'Mod plain-cap: this mod's mod.toml does not ask for cheats (cheats = true)', wanted 'Mod plain-cap: not a cheat mod'.
The same held for "cheats are not available in this FFXU", "the game dropped the request", "no game is loaded" and
the game's gates and jobs that carry details ("not while the save screen is open or a save is written or loaded").

Fix:
- One table, `ShortReasons`, for the host's fixed reasons and for the game's gates and jobs. Three are built:
  "8 grants waiting", "the scan failed", and an empty reason says "refused".
- One `DroppedRequest` constant at the four answer sites (Api12, Api16, Api17, Api18).
- A reason with no short form is still said whole and is then cut by F2's rule; it is never dropped.

Tests: `EveryReasonIsSaidShortAndShowsWholeAfterABundledModsName` is new. It reads the game's fixed reasons from
`cheats.rs`, so a new one of those without a short form fails it. The lane's
`EveryCheatRefusalToastLeadsWithTheReasonAndFitsThePickupFeed` now asks for the short forms.
Fail first: 3 of 4 on the lane's host (`fail-first-review.xml`). Pass after: 3 of 3 (`f1-run2.xml`).

### F2. A wide toast was cut only by the feed, and a long name pushed the reason off (item 3), fixed in 935fbd493
The lane's seam measures a toast's width with the feed's real font and style (`PickupFeed.RowTextWidth`, kept and
used by the tests' `FeedMeasure`), but nothing in play used a width. `CheatRefusalToast` clipped the finished text
at a character count, so a long name hid the reason.
On the feed's font, 'Grant AP & Spheres: no saves scanned yet' is 406 px where a row shows 380 px, and
'A Mod Whose Name Goes On And On And On For Far Too Long: cheats are off' is 760 px.

Fix: the host estimates a toast's width (`ModHost.ToastWidth`, a per-character table measured on the feed's font)
and cuts what does not fit, with an ellipsis:
- the reason first, down to what fits beside a name's least (110 px);
- then the name, down to what is left beside the reason;
- at the end of a word when the words that fit still show 60 % of what fits ("A Mod…", not "A Mod Wh…";
  "A Supercalifragilistic…", not "A…"); a single long word is cut inside itself; never inside a character;
- "no game is loaded" is said "no game loaded", so the longest bundled name stays whole (378 px before, 356 px now,
  by the estimate).

Tests: `ALongModNameOrReasonIsCutSoTheToastFitsTheFeed` (six names, the game's words with details, and how each cut
reads is pinned) and `TheHostsToastWidthIsNeverUnderWhatTheFeedDraws` (the estimate against what the feed's font
draws for every bundled toast, the game's words and 240 random strings: never under, never far over).
`PickupFeedTests` gets a pin of the row's style: one line, 380 px, overflow hidden, an ellipsis. That pin passes
before and after.
Fail first: 2 of 3 on the previous host (`fail-first-f2c.xml`). Pass after: 6 of 6 (`f2-run8.xml`).

### F3. The note under the Mods page's list lost the whole reason (a regression), fixed in 02f122f0b
The note under Esc › Mods' list mirrors the last toast and wraps, so before the lane it had room for the whole
reason. After the lane it read 'Grant AP & Spheres: cheats are off', without where cheat mods are turned on.

Fix: `ModHost.RefusedCheat(modId)` gives the whole reason of the cheat that one of the mod's actions asked for and
that was refused (`Mod.LastRefusal`, cleared when an action starts). The page's actions hand it to the note
(`ModRuntime.WhyNot`). `RunAction` keeps its contract (null on a refusal), so the existing tests that assert it are
untouched. The note now reads
'Grant AP & Spheres: Tidus: +1 S.Lv: cheat mods are off (Settings › Mods › Allow cheat mods)'; the toast stays short.

Test: `AModsPageActionGivesTheWholeReasonOfItsRefusedCheatToThePage` fails without the fix (`fail-first-f3.xml`:
Expected "cheat mods are off (Settings › Mods › Allow cheat mods)", But was: null). `ModActionsSelfTest` step 3
checks the same note live.

### Also repaired in 02f122f0b
Commit 1's short forms broke an older test, `Api12GrantApIsRefusedWithoutCheatsInTheToml`, which asserted the whole
reason on the toast. Commit 1 had run only its own three tests; the full filter run showed it (`f3-run1.xml`), and
the test now expects the short toast. `docs/modding.md` describes the short forms, the cut and the note.

## Checked, no fix needed
- Item 2, refusal paths: AP, items, airship and primers, before queueing and on a game-thread no, all go through
  `RefuseCheat` and `CheatRefusalToast`; no path builds its own text. The log line and the answer keep the whole
  reason.
- Item 4, counts: the "scanned" ask counts the primers not known yet (`scan.Union & ~known` in `ParsePrimerTarget`),
  the same set its button shows.
- Item 5, native list: `NO_GAME_MAPS` + `no_game_map()` match the five former lists entry by entry. With one entry
  dropped from the list, both native tests fail: `the_no_game_maps_are_one_list_and_the_four_they_always_were` and
  `every_cheat_gate_refuses_every_no_game_map` ("grant_ap, map 0x15d"; `native-mutation.log`).
- Item 6: on a scratch branch with `ffxu-dev`'s host code and the lane's new test file, the two new tests fail (0 of
  2, `fail-first-lane.xml`): one throws a `FormatException` in the test's own `InBrackets` helper, on an answer
  that host does not give; the other gets the old toast 'Mod cap: grant 500 AP to member 0 refused: cheat mods
  are off (…)'. Both pass now.

## Checks
On eb696d2f6, the head to land:
- `tools/native.sh clippy`: exit 0.
- `tools/native.sh test linux`: 27 suites, 842 passed, 0 failed, 4 ignored (`merged-native.log`).
- `tools/unity.sh check`: "FFXU compile ok" (`merged-check.log`).
- `tools/unity.sh test EditMode "Modding|Cheat|Primer"`: 186 tests, 185 passed, 0 failed, 1 skipped
  (`merged-run.xml`).

On 02f122f0b, the last change to product code, the same four: clippy exit 0; native 838 passed, 0 failed, 4 ignored
(`native-final.log`); compile ok (`final-check.log`); EditMode 186: 185 passed, 0 failed, 1 skipped (`f3-run2.xml`).

### Live
Run because the product code changed: a player built from 02f122f0b, hidden on x-boss through `tools/xleft.sh`,
developer saves only.
- `--selftest-mod-actions --devsave=32`: PASS (`final-player-mod-actions.log`).
  'refused: Grant AP & Spheres: Tidus: +1 S.Lv: cheat mods are off (Settings › Mods › Allow cheat mods)'
  'ffx selftest: PASS (selftest-mod-actions: …)'
- `--selftest-airship-helper --devsave=108`: PASS (`final-player-airship-helper.log`).
  "cheat-off refused cleanly: 'Airship Helper: cheats are off' (279 px of 380 on screen)"
  'ffx selftest airship-helper: PASS: full ok: …'
- `xleft.sh --host x-boss clean --all` afterwards: the run folder is gone (570M, `final-clean.log`).

## Not run
- The live runs on eb696d2f6. The second merge changed nothing in the refusal paths, the feed, the Mods page or the
  bundled mods (what `ffxu-dev` changed in Modding is the map-fog lane's API 19: `ModHost.Api19.cs`, one line each
  in `ModHost.cs` and `ModManifest.cs`, and `ReadMapFog` added to `ModRuntime.cs`).
- `PrimerScanTimeOnTheDeveloperSaves`, the one skipped test: it needs the owner's saves.
- No picture was looked at (the rule). The cut toasts are judged by their widths and pinned texts, not by eye.

## Follow-ups (not fixed here)
1. A mod's own `ffxu.ui.toast` text is not cut by the host; the row's ellipsis is the only guard. grant-ap's
   "Grant AP & Spheres: not in battle (the results pay AP there)" is 575 px by the host's estimate, on a 380 px row.
   The host could cut those with the same rule.
2. A refusal that the game thread gives after the action's call has returned (not inside it) reaches the Mods page's
   note only as the short toast. The whole reason is in the log.
3. The estimate is per character, with no kerning, and its table and constants are kept in step with the feed's
   font by hand. `TheHostsToastWidthIsNeverUnderWhatTheFeedDraws` fails on a font, size or row-width change, and
   that is the moment to measure the table again.
4. One airship self-test run stalled 5 s in a room load ("waiting for map=374 level=/map/hiku/hiku19/",
   `prefix-run-airship-helper-player.log` line 1858) while other jobs loaded the machine. It is outside this lane's
   diff and did not come back in the final run.

## Leftovers
`.scratch/primer-nits/review/` (the evidence, with stale `pid-*.txt`) and `.scratch/xleft/*.log` in this worktree.
The worktree's `.build/` is removed.
