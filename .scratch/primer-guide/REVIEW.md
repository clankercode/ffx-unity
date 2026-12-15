land with follow-ups
reviewed head 0eb4fc107

# B399 primer-guide: review (Opus, high)

Lane `lane/primer-guide`, implementer's code head c63068b4e (REPORT.md at 2363d7a5c). The lane was level with ffxu-dev
when the review started. ffxu-dev then moved on by 21 commits (pause-menu-polish, blitz-setup-scorers). Those merged
cleanly as 0eb4fc107 (no Mod API overlap: ffxu-dev's `CurrentApi` is 26, the lane's is 27), and the checks below were
run again on the merged tree.

## Findings and fixes

### F1: game place names typed into git (the "missable after" notes), fixed in e00b0d69d

`guide.lua` showed `missable after the attack on Home` and `missable after the escape from Bevelle`. That is FFXU's own
English text holding two of the game's place names. It ignores the player's language, and the brief says game names
come from the game's own text. Fix: the table entries are now `missable = true`, and `main.lua` builds the note at run
time as `missable: gone once the story leaves <region>`, with the region named through `ffxu.places.name`.
`docs/modding.md` says the same.
Test first: `B399MissableNotesUseTheGamesPlaceNames` failed on the old code ("missable after the attack on Home"). It
passes now: Area218/Area252 from the stub, then Gebiet252 after a switch to "de", and no typed name is left.
`B399GuideGroupsTheMissingPrimersByRegion` was updated to the new text.

### F2: the worst redraw came close to the step limit, fixed in e72fa3db6

The report says a redraw takes 2-3 ms of the 4 ms budget. `ModBudget` never stops a call under `FreeSteps` (20,000)
steps, whatever the clock says, and it credits FFXU's own host time back to the call (for example a cold place name read
from the archive). A worst-case step count is therefore a timing-free proof that no player trips the stop.
New test `B399PrimerHelperWorstRedrawsStayUnderFreeSteps` covers these cases: no primer known, 5,000 saves scanned, a
language switch with and without a region open, the last region opened from Esc › Mods, the first region clicked, a
primer learnt, and the NavMap window opened, unfolded, switched to another language and given a region from Esc.
On the lane's code the worst was **18,823 steps (94% of FreeSteps)**, when a primer is learnt: the guide re-counted
26 entries, and the region names were rebuilt, for every drawn row.
Fix: `guide.count` keeps its last answer for the same `known` table, and region names are cached per language in
`area_cache`, cleared with `name_cache` in `names_stamp()`.

| Case | Before | After |
| --- | --- | --- |
| A primer learnt | 18,823 | 13,649 |
| Language switch, region open | — | 16,311 (worst) |
| Language switch | — | 16,010 |
| First region clicked | — | 10,320 |
| Last region opened from Esc | — | 10,266 |
| Scan of 5,000 drawn | — | 7,338 |
| NavMap language switch | — | 10,604 |
| NavMap region from Esc | — | 5,153 |
| NavMap opened | — | 4,824 |
| NavMap unfolded | — | 8 |

The test asserts every case stays under 85% of FreeSteps (17,000). That leaves 15% for growth, and the lane's old code
fails it. The count is the same on every machine.

## Checked, no change needed

- **Mod API 27 bounds.** The index must be a whole number 1..1023; NaN, 0, -1, 1024 and 1.5 raise an error. Each mod
  can read at most 256 names per language; after that the call answers `nil, why`. With no game loaded it answers
  `nil, "no game is loaded"` and keeps nothing. In an FFXU without `IModPlaces` it answers
  `nil, "place names are not available…"`. Names are clipped to `ItemTextLength`.
- **Per-language caching.** The mod's cache is keyed by `PlaceLanguage` and cleared when it changes. `MapName` clears
  the runtime's `_placeNames` on a language change. Before the first `MapName` pass, names are read in English and not
  cached ("en" is accepted by ffx-text's `Language::from_code`).
- **Sandbox.** `ReadOnly` wraps `ffxu.places` (tested). Each call charges 8 steps, and its host work runs inside
  `BeginHost`/`EndHost`.
- **on_fold.** It is read only for API ≥27 and only on collapsible windows. A value that is not a function is an error
  (tested). `WindowFolded` skips closed windows, stopped mods and non-collapsible windows, and runs under the event
  budget. `ToggleFold` sets `LayoutDirty`.
- **Old mods.** Mods on API ≤26 see no `ffxu.places`, and their windows still fold by title click with no callback
  (tested in `Api27OnFoldTellsTheModAndOlderModsKeepTheirWindow`). The API numbers are not renumbered: 25 blitz-scorers-
  cheat, 26 save-editor, 27 this lane.
- **Allocation-free while nothing changes.** In both the field and NavMap paths, `names_stamp()` is a cached host
  lookup, and the early-return check runs before any table is built. `Api18PrimerHelperAllocatesNothingWhileNothing
  Changes` also asserts that the mod is still running.
- **Menu limits.** At most 20 region rows plus 5 actions = 25, under `MaxActions` = 32.
- **Brief.** 26 entries, complete and unique (tested). Missing primers are grouped by region in story order, the open
  region's spots sit under its row, `Known: N/26` is one line, and with all 26 known the guide is one line. The NavMap
  window is folded by default and its unfold is remembered for the session. It sits left of the Airship Helper with a
  gap and clear of the game's list at 1280 and 1680 (tested, and seen live below). Pad and keyboard open regions from
  Esc › Mods › Primer Guide.
- **Self-tests.** The diff adds no `Application.Quit`, no untimed re-taps, no allocation windows and no
  `BringToFront`.
- **Docs.** The API 27 section of `docs/modding.md` and the Primer Helper section match the code. The "missable" sentence
  was updated with F1.

## Checks

- Before the ffxu-dev merge (head e72fa3db6): `tools/unity.sh check` compile ok. The EditMode filter
  `Modding|PrimerHelper|AirshipHelper|SaveEditor|BattleInfo|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
  passed 274/274.
- After the merge (head 0eb4fc107): compile ok and the same filter passed 274/274 (0 failed, 0 skipped).

## Live (x-left, headless, developer saves only, player built at e00b0d69d + e72fa3db6 mod files)

All four runs exited 0 and the log scan was clean.

- Primer-helper self-test, devsave 32: Classic 1280 and Remastered 1680 both PASS. Each scanned 4 saves (27 ms and
  21 ms), learned all 26 primers, and a quick save + reload kept all 26.
  - `classic-1280-01g-guide-open`: the guide window at top right reads "Known: 7/26". Below it is "v Highroad
    (2 missing)" with the two Highroad spots (VIII and IX) under it, then 7 folded regions, then "6 more regions:
    Esc › Mods › Primer Guide". Nothing overlaps.
  - `remastered-1680-01g-guide-open`: the same window, clear of Tidus.
- Airship NavMap shot run with `--airship-helper-primers`, devsave 108: Remastered 1280 and Classic 1680 both PASS.
  - Folded window: x 903.75 at 1280 and 1403.75 at 1680, 300 wide, 56.25 tall. Open window: 105 tall. The Airship
    Helper starts at x 1216.25 and 1716.25, so the two do not overlap.
  - `remastered-1280-01b-primers-folded`: "> Al Bhed Primers 25/26" under the HELP bar, left of and below
    "> Airship Destinations (9/9)", with no overlap.
  - `classic-1680-01c-primers-open`: "v Al Bhed Primers 25/26 / Known: 25/26 / > Omega Ruins (1 missing)", clear of
    the airship window and the game's list.

## Follow-ups

1. B421 mix-tracker must declare Mod API 28 and B415 29 when they land after this lane (ffxu-dev is 26, this lane 27).
2. The first read of each place name decompresses `macrodic.dcp` per call. That is host time, credited back to the call
   and cached afterwards. A shared decoded dictionary in native code would make a language switch cheaper.
3. The worst redraw is 16,311 steps against the 17,000 guard. A larger guide would need another cut, for example
   sending the Esc › Mods rows only when they change after a language switch.
4. The compilation-sphere screen cannot be reached from the developer saves, so it was not checked live. It was covered
   only by EditMode tests.

## EditMode filter for the land batch

`Modding|PrimerHelper|AirshipHelper|SaveEditor|BattleInfo|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
