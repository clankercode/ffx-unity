land with follow-ups at 67e5e3b35

# Review B485 jecht-sphere-ten (review-and-fix, effort high)

Reviewed: lane head `268cbd308` (three lane commits on ffxu-dev `464cce83e`), 27 files, +1287/-220 against
ffxu-dev, after `git merge ffxu-dev` (`f94dbdb26`). ffxu-dev was and is at `7f80f1b32`, still the merge base.
The merge changed 27 files, +1351/-29: the same as ffxu-dev's own `464cce83e..7f80f1b32`, so nothing was
resolved by hand. The review adds four commits; the code head is `67e5e3b35`. Evidence (logs, result XMLs,
status files, the scripts that ran the steps) is under `.scratch/jecht-sphere-ten/review/`.

## Verdict

Land it. The tenth sphere, the API, the settings file and the [x] are right and tested. The review found one
real bug: the new checklist kept its old lines for 500 seconds after it was first drawn, so collecting a
sphere and opening Settings > Mods again showed the old count. It is fixed, with the tests that failed first.
What is left is small and listed under follow-ups.

## What was checked and found right

**1. The tenth sphere in native `progress()`.**

- `TENTH_STORY = 1450`, `tenth(story)` is `story >= 1450`, `held()` counts the nine placed bits and the
  tenth, `all_total()` is 10 (`native/ffx-unity-core/src/jecht_spheres.rs:45`, `:181`, `:193`, `:187`).
- 1450 comes from the game's scripts, and a native test reads them:
  `the_spring_scene_writes_the_gate_value_itself` (`mcfr0300` writes 1442 and changes into `mamm0300`, whose
  exit writes 1450).
- Both sides: `the_tenth_is_held_once_the_spring_scene_is_over` (`:479`). Not held at 0 and 1449; held at
  1450, 1455 and `u16::MAX`. `held([0,0], 1449) = 0`, `held([0,0], 1450) = 1`, `held(PLACED_MASK, 1449) = 9`,
  `held(PLACED_MASK, 1450) = 10`, `held([u8::MAX; 2], 1450) = 10` (nothing else counts),
  `held([0, 0xfe], 1450) = 1`.
- `the_developers_saves_agree_with_the_scripts` (`:423`) walks the developer saves: no placed sphere before
  the gate.
- The S.S. Winno's recording is not counted: the mod's table has ten rows, nine bits and the story's
  (`main.lua:30-41`), and the mask is still the nine placed bits (`abi/jecht_spheres.rs:127`).
- API 37 to 41 keep three answers and a count of nine: a mod below API 42 still gets what API 37 promised,
  and `Api42ProgressCountsTenAndKeepsWhatApi37Promised` pins it.

**2. API 42.**

- `ModManifest.CurrentApi = 42` (`ModManifest.cs:20`), with 41 named beside it.
- Four tests assert 42 for it: `AbilitiesUnlearnTests.cs:177`, `CaptureFloatTests.cs:205`,
  `ModdingApi41Tests.cs:314` (B473's own) and `ModdingTests.cs:1523`. Three others only need 24, 26 or 34.
- `docs/modding.md`: "API version 41" (`:2033`) then "API version 42" (`:2068`); the fourth `progress()`
  answer (`:2074`) and the `list` row (`:2094`), which stops a mod below API 42 (`:2127`).
- The `list` row is gated (`ModHost.Api42.cs`), documented and tested: `ModdingApi42Tests` (five tests)
  and the list tests of `ModsPageUiTests`.

**3. The settings file keeps only what the player set (every mod).**

- `SetModSetting` marks the row chosen (`ModHost.Api14.cs:807`). `SaveModSettingsFile` writes chosen rows
  that are declared, and nothing else (`:846-854`). It is the one writer of the file.
- An old file reads the same as before: every key a file holds is kept as chosen (`:829`), so the rows a
  1.1.0 file froze stay as they are. A row for a key the mod no longer declares (the old `count_window`) is
  merged, never shown, and leaves the file at the next save.
- Tests: `Api42TheSettingsFileKeepsOnlyWhatThePlayerSet`,
  `JechtSphereCounterKeepsOnlyThePlayersOwnChoice`, and the other mods' settings tests
  (`BossBarsApi14Tests`, `ModdingTests`) in the final run.

**4. `count_window` becomes `counter` with no carry-over: agreed.** 1.1.0 wrote every row once any
changed, so a 1.1.0 file says `count_window = true` for players who never touched the window. Carrying that
over would turn the window on for all of them: a `true` cannot tell a chosen On from the old default On. A
`false` needs nothing, since the new default is Off.

**5. The checklist.** Ten lines in story order (Besaid, S.S. Liki, Luca, Mi'ihen Highroad, Mushroom Rock
Road, Moonflow, Thunder Plains, Macalania Woods - South, Macalania Woods - Spring, Mt. Gagazet), pinned by
`SphereAreas`. With no game the row shows its own line, "No game is running: there is nothing to count
yet." (`Api42AListRowGivesItsRowsItsSummaryAndItsEmptyLine`). The page does no work per frame for it: an
idle tick costs 0 GC.Alloc blocks, and so does a card at rest.

**6. The count window's [x] turns *Count window* off.** `JechtSphereCountWindowsCrossTurnsTheSettingOff`
sends a real `ClickEvent` on the view's [x]: `CloseByPlayer` -> `TurnSettingOff` -> `SetModSetting`. The
card then shows Off and the file holds `counter = false`.

## Findings

**A. The checklist kept its old lines for 500 seconds (a bug; fixed in `1fd7ba97e`).**

`PcMenuModCard.RefreshList` read a list row again only 500 "ms" after the last read, but it compared that
with `Now()`, which is seconds (`Time.realtimeSinceStartupAsDouble`). After the first read a card asked
its mod next 500 s later. Collect a sphere, close Settings > Mods and open it again: the row still showed
the old `n / 10` and the old boxes.

The lane's tests passed because `Api42TheCardDrawsAListRowAndReadsItAgain` handed the card 400, 600 and
1200 as if `Now()` were milliseconds: on the card's clock that is 400 s, 600 s and 1200 s. A hidden run
sends no input and never opens the page, so the live runs could not see it either. With the times in
seconds the lane's code fails (`lane3.status`, 0 of 3): "read again at the next sync, soon after the
first: Expected: 2 But was: 1", and on the page "the sync after the mod ran: Expected "4 / 10" But was:
"3 / 10"".

**B. Every read ran the mod's Lua (fixed in the same commit).**

`ReadModSettingList` called the mod's `rows()` and `summary()` on each read. With A's throttle gone, every
sync would have run Lua and built rows while the mod had nothing new. Now:

- `Mod.Runs` counts how many times the host ran the mod's own code: its chunk at load, every handler, a
  menu action, a setting's `on_change`, a task's slice, another mod's `eval_condition` of its condition.
  Those are all the ways into a mod's code: every `Call`/`Resume` site in `Modding/*.cs` is one of them, or
  nested in one, or the host's own prelude.
- A per-row `ModListCache`: the mod is asked only when its code ran since the last ask.
- `ModSettingList.SameLinesAs`: an ask whose lines are the same gives back the rows the card already has
  (the same array and strings), and the card keeps what it drew.
- At rest a host read and a card sync cost 0 GC.Alloc blocks (`Allocations.None` and `Allocations.Least`
  windows in `Api42AListRowIsAskedAgainOnlyAfterTheModRan` and
  `AListRowShowsWhatTheModLastMadeAtTheNextSyncAndOpen`).

**C. The docs and comments said the page polls (fixed in the same commit).**

"`rows()` ... at most twice a second": the page never polls a card. `OptionsPanel.Tick` syncs the Mods
cards only when `ModsPage.Version` or `CardStateVersion` moved (`OptionsPanel.cs:2628-2629`), and `Show`
once when it opens. `docs/modding.md` and the headers of `ModHost.Api42.cs` now say when a mod is asked,
and that a list which must follow something no handler of its mod covers needs a handler.

**D. No test laid the list row out (test added in `67e5e3b35`).**

The lane's only test of the row read elements, not where the panel put them.
`TheJechtListFitsItsCardAtUi75And150Percent` lays the page out at 1920x1080 and 1440x1080, at UI 75 % and
150 %: label and summary laid out, the summary on the label's line at its right and inside the list, and
each of the ten names one line of the same height inside the list. It passes on the lane's drawing: no
drawing change.

**E. Small: `SettingDefs` sat one indent out from its neighbours (fixed in `1223d506d`, whitespace only).**

## Allocation numbers

GC.Alloc blocks on the main thread, `Allocations.Least`, a window of 8 calls:

| Window | Blocks |
| --- | --- |
| Card: `SyncFromModel`, `RefreshLiveState`, `RefreshSettingValues`, with the list row | 0 |
| Host: `ReadModSettingList` while the mod is at rest | 0 |
| Page: an idle `Tick` with the page open | 0 |
| Page: `Highlight()` and `RefreshModNotes()` per sync | 0 |
| Page: 8 syncs of the Mods page (`NotifyCardStateChanged` + `Tick`) | 32, so 4 a sync |

The 4 a sync are the page's own "Lua mods" row: 2 in its `StatusText` and 2 in its
`PcMenuChoiceRow.Refresh`. They are the same on the lane's code (`first2`: 32) and with the fix
(`fix2a`: 32), so they are not the list row's; see follow-up 1. A first reading of mine, that each sync
re-asked Lua because of the list row, was wrong: the split diagnostic (`fix2c`) shows the row's card at 0.

## Fixes (one commit each)

- `f94dbdb26`: `git merge ffxu-dev` at `7f80f1b32`.
- `1223d506d`: E, `SettingDefs` back at its indent.
- `1fd7ba97e`: A, B and C. The list row is read at each sync; the host asks a mod only after its code
  ran; docs and comments say so. Tests: the lane's two on times in seconds, and
  `Api42AListRowIsAskedAgainOnlyAfterTheModRan`.
- `f3b0d7269`: the lane's own follow-up: the header of `abi/jecht_spheres.rs` names B485 too.
- `67e5e3b35`: D, the layout test. `LaidOutPanel` (a panel laid out at a window size and a UI scale) is
  what the version-tag test did inline; both share it now.

## Test counts (all on `67e5e3b35`)

- `tools/native.sh clippy`: ok.
- `tools/native.sh test linux -p ffx-unity-core --lib jecht`: 7 passed, 0 failed (six `jecht_spheres`
  tests and the minigame's Jecht shot loop).
- `tools/native.sh build linux`: ok. `tools/native.sh install-unity linux`: ok, built at `67e5e3b35`.
- `tools/unity.sh check`: `FFXU compile ok`.
- EditMode: the brief's filter plus four fixtures of the code the review touched, which the brief's
  words do not reach (`ModsPageUiTests`, `OptionsPanelDescriptionsTests`, `SettingsChoiceGroupsTests`,
  `BossBarsApi14Tests`). **495 passed, 0 failed, 0 skipped** (`unity-EditMode.ngm9yGGc.xml`).
  Among them `ModdingTests` 287, `ModsPageUiTests` 13, `SettingsChoiceGroupsTests` 68,
  `BossBarsApi14Tests` 31, `SaveNoteTests` 12, `CaptureFloatTests` 9, `OptionsPanelDescriptionsTests` 5,
  `UiOrderTests` 10, `QuitCodesTests` 9, `SelfTestRetapGuardTests` 8, `FloatSortGuardTests` 2,
  `AllocationWindowsRuleTests` 1.
- On the way: the lane's runtime with the corrected tests, 0 of 3 (`lane3`); with the fix, 29 of 29
  (`fix2b`), 30 of 30 (`fix2c`, with a split diagnostic; `fix2d`, without it); with the layout test,
  19 of 19 (`layout`).

## Not verified

- No live re-run. No fix changes drawing or the count, so the lane's hidden runs on developer saves 55
  and 56 stand (save 55, before the scene: "0 of 10 held: 0 placed, the story's false"; save 56, after
  it: "2 of 10 held: 1 placed, the story's true" once the save is in). Those runs were on `268cbd308`:
  the host's cache is by EditMode only.
- No picture was read. A picture of Settings > Mods with the Jecht Spheres card open should show three
  rows in one column inside the card (*Collected spheres* [Dimmed] [Hidden], *Count window* [Off] [On],
  then the *Jecht Spheres* label with `n / 10` at its right on the same line). Under the label, ten lines
  of equal height: the names above at the left, and a box at the right of each, filled for a sphere the
  save holds and dimmed and empty for the rest. Nothing clipped at the card's right edge.
- The Esc > Mods window's table was read in code, not laid out in a test (follow-up 2).
- The count window and its [x] were exercised by EditMode only (follow-up 5).

## Follow-ups

1. The Mods page's own sync allocates 4 GC.Alloc blocks each time, from its "Lua mods" row
   (`StatusText` and its `PcMenuChoiceRow.Refresh`). Before this lane (B62, B357); on events, not per
   frame.
2. The Esc > Mods checklist window's table: its first column is flexible and wraps (by reading
   `RenderTable`), and no layout test covers it. The card's list is the one Settings > Mods shows, and it
   is tested.
3. A mod setting's `description` is parsed and kept (`ModHost.Api14.cs:605`, `ModRuntime.cs:2948`) and no
   view draws it, for any kind, since B357. The bundled mod writes three.
4. The card header's "N settings" counts the list row, which sets nothing.
5. No self-test flag drives the menus, so there is no live picture of the checklist; the count window and
   its [x] are by EditMode only (the lane's follow-up too).
6. A list row is asked at every sync while its mod has an `update` handler, because its code runs each
   update. That is by design and documented; the bundled mod reads its count on its own events.
7. Optional change 2 (carry `count_window` over to `counter`) stays out (item 4 above).

## Owner check (to paste)

**B485 Jecht Spheres 1.2.0: ten spheres, a checklist, the count window off.** Settings > Mods > Jecht
Spheres: no count window bottom left in the field. The card has *Collected spheres*, *Count window* (Off)
and a *Jecht Spheres* list with `n / 10` at the right of its label and ten lines in story order: Besaid,
S.S. Liki, Luca, Mi'ihen Highroad, Mushroom Rock Road, Moonflow, Thunder Plains, Macalania Woods - South,
Macalania Woods - Spring, Mt. Gagazet. A filled box for a sphere the save holds, a dimmed empty one for
the rest. Collect a sphere, close and reopen Settings > Mods: `n / 10` and that sphere's box must have
moved. Turn *Count window* On: the small folded window `Jecht Spheres: n/10` shows bottom left; its [x]
closes it and *Count window* reads Off again (saved). Esc > Mods > `Jecht Spheres: n/10 found` opens the
same checklist over the Esc menu; a second confirm closes it. On the title screen the list says "No game
is running: there is nothing to count yet." A player who had the window on under 1.1.0 turns it on once
more.
