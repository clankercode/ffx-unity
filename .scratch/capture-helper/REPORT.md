ready 3f17a2ae1

# B291 capture-helper: report

## What the lane reads (native, read-only: `native/ffx-unity-core/src/capture.rs`, ABI `ffxu_capture_record`)
- **Arena list:** the table the game's own `AtelCheckCaptMonster` (0x00872aa0) walks. It is 139 rows of 8 bytes at
  0x00c86708 (`NkzGetMonsterListNum` = 139).
  - Row +4 is the Area Conquest area: 2..14, or 100..102 for the arena's own creations.
  - Row +2 is the species group: 1001..1015, or 1000 for none.
  - It is read from the running game and never shipped.
- **Capture counts:** `CAPTURES`, one u8 per list row, 0..10 (clamped to 10).
- **First three party members:** the battle party in battle (0x0112c895), the save's front line (`IN_PARTY`)
  outside it.
  - Each member's equipped weapon is `PLY_SAVE[chr] + 0x2d`, which points at a `g_Equipment` record.
  - The weapon's ability words (+0x0e..+0x16) are checked for Capture (0x807a).
- **Enemies, in battle:** for enemy `20 + k`, actor + 0x6d6 (u16) is the list row that `MsMonsterCapture` adds to.
  It reads 0xffff when the enemy is absent, inactive or not an arena fiend.
- **Cost rules:**
  - The reader allocates nothing on the heap and never writes.
  - The read runs only while a running mod asks for API 13 or later (`ModRuntime.RunningApi(13)`).
  - Lua gets the rows again only when a count or the list changes (`ArenaVersion`).

## Shared reader with B289 (arena-ui)
B289 had not landed when this lane finished. `capture.rs`, `ffxu_capture_record` and `FfxGame.Capture` are written
to be the one arena reader. B289 can read `ModState.ArenaKnown/ArenaCaptures/ArenaAreas/ArenaSpecies`, or call
`FfxGame.Capture` itself, instead of keeping its own `arena_captures.rs`. When both land, keep this reader and drop
the copy.

## The x/y rule (Area Conquest)
The game's own rule, from `nagi0700`'s Area Conquest check: for each area id 2..14 the script calls
`CheckCaptMonster(area, 1)`, and the native code walks the arena list with mode 0 (area), counting rows of that area
with captures >= 1. The script compares that count with a per-area target, and every target equals the area's row
count in the list: 2:4 3:8 4:7 5:10 6:9 7:7 8:8 9:9 10:6 11:12 12:4 13:10 14:10 (104 rows).

So **x = the area's fiends captured at least once, y = the area's fiends in the arena list**.

Where it lives:
- `ffxu.area_progress(area)` returns `(done, total)` by that rule (`ModState.AreaProgress`).
- The native test `reads_list_captures_and_area_progress_by_the_at_least_once_rule` pins the rule.

## Airship counter: not done (the list is not a screen FFXU draws)
The airship destination list (NavMap, map 382) is the game's own screen, not text FFXU draws:
- The list rows are map-part image frames (parts 11..25), set by the event script (`MapPartSetFrame`).
- The script keeps its own codes (v18), the first row shown (v25) and the row count (v16).

To place "x/y" beside each row, a future lane needs both of these, and neither exists yet:
- the script's row codes, read from the worker's variables;
- the part rectangles on screen.

The live check also cannot open the List: no scripted input reaches it (the pose-tap self-test input sends
Confirm only).

A future lane can still use the destination → area table worked out here:

| destination map | area |
|---|---|
| bsil01, bsil04, bsil05 | 2 |
| mihn02, mihn03 | 3 |
| genk06 | 4 |
| maca01 | 5 |
| nagi00 | 6 (its gorge and cavern are 9) |
| kino01, kino07, kino09 | 7 |
| kami01 | 8 |
| bika00, bika02 | 10 |
| mtgz00, zkrn01 | 11 |
| ptkl06 | 12 (the port itself has no encounters) |
| omeg00 | 14 |
| bjyt02, lchb00, guad01, hiku08, hiku15, stbv01 | none |

Area 13 is not an airship destination.

## Changes
- `8b6ffe478` mod API 13: native reader (`capture.rs`, `ffxu_capture_record`), `FfxGame.Capture`, `ModState` arena
  and capture fields, `CaptureTracker`, Lua `ffxu.state.arena` / `ffxu.state.capture` / `ffxu.area_progress` /
  enemy `arena_id` + `captures`, event `captures_changed`, `enemies_changed` on a capture, bundled
  `StreamingAssets/mods/capture-helper/` (enabled = false), docs/modding.md API 13 with an example.
- merge of ffxu-dev `74db3a5eb` (clean).
- `556b3c3c8` self-check Capture grant (`ffxu_selfcheck_give_capture`, refused outside the check), the live
  self-test `--selftest-capture-helper`, docs, and fixes the first EditMode run found:
  - `area_progress(0)` counted the 133 unused rows past the list (they read area 0); areas below 1 now give 0/0;
  - two test expectations were wrong (area 2 is 2/2; the mod's load line was counted as an event);
  - CS0165 from an `out` variable in a short-circuited `&&`.
- `d4277951b`: missing capture entry points are now loud: one warning per run, the self-test fails with the reason,
  `CaptureNativeTests`, and `docs/dev-tools.md`. Unity check OK. EditMode `Mod|Capture|Arena|BattleInfo`: 1427 run,
  1401 passed, 0 failed, 26 skipped (`etest4.xml`).
- `6a8d57fa2`: merge of ffxu-dev `22e02489c` (clean). The first live runs, the cost runs and the sweep are built from
  this head.
- `3f17a2ae1`: padded mod windows stretch instead of `align-items: Auto` (the centring fix, below), with
  `ModWindowFrameTests`. Unity check OK. EditMode `ModWindowFrame|Mod|Capture|Arena|BattleInfo|UiOrder`: 1438 run,
  1412 passed, 0 failed, 26 skipped (`etest6.xml`).

## Tests
- Native (`tools/native.sh test`):
  - `capture` tests: battle party vs field party, an empty slot, the list/captures/area rule, nothing known
    without the list;
  - `capture_goes_on_the_weapon_only_in_the_capture_check`.
- EditMode `Mod|Capture|Arena|BattleInfo`:
  - `Api13ExposesArenaCapturesAreaProgressAndEnemyArenaFieldsReadOnly`
  - `AreaProgressCountsTheAreasFiendsCapturedAtLeastOnce`
  - `CaptureTrackerCopiesTheReadAndSaysChangedOnlyOnChanges`
  - `EnemiesChangedFiresWhenAnEnemysCapturesChange`
  - `BundledCaptureHelperLabelsArenaFiendsUnderTenOnlyWithACaptureWeapon`
  - `CaptureNativeTests.MissingCaptureEntryPointWarnsOncePerRunWithTheRebuildCommand` (the loud missing entry point)
  - `ModWindowFrameTests` (3 cases: a padded window with no width / width 230 never gets `align-items: Auto`; a window
    switched from bare back to padded loses `center`)
  - the API-parity block count in `BattleInfoTests`
- Results:
  - `tools/native.sh clippy`: exit 0. Native capture tests: 7 passed, 0 failed.
  - `tools/unity.sh check`: OK.
  - EditMode `Mod|Capture|Arena|BattleInfo`: 1426 run, 1399 passed, 26 skipped, 1 failed. The failure is
    `GcPauseWatchTests.StartWaitsForTheSpinnersFirstCount`, a timing test this lane does not touch; it passed in
    the run before. Rerun alone: 3/3 passed (a timing flake on a loaded box).

## Mutation
`.scratch/capture-helper/mutate.sh` changes the bundled mod's `n ~= nil and n < max` to `n <= max`, so a fiend at
10 captures would get a label. `BundledCaptureHelperLabelsArenaFiendsUnderTenOnlyWithACaptureWeapon` then FAILS:
"20 and 21; 22 is at 10, 23 isn't an arena fiend. Expected: 2, but was: 3". `main.lua` was restored afterwards
(the tree is clean).

Two more broken changes, at the lead's request. `.scratch/capture-helper/mutate2.sh` copies each file, breaks it, runs
the one test, then restores the file with a trap. It ran after the player build, so neither change reached the player.
`git diff` showed `battle.rs` and `ModState.cs` clean afterwards.
- (a) Native: the Capture grant's guard always allows, i.e. `if !self_check` becomes `if false && !self_check` in
  `give_ability_for_self_check`. `battle::tests::capture_goes_on_the_weapon_only_in_the_capture_check` FAILED, panicking
  at the "no self-check" assert (`cargo test` exit 101; `mutation-a.log`).
- (b) Mod API 13 arena read: `CaptureTracker.Read` copies `captures + 1`.
  `CaptureTrackerCopiesTheReadAndSaysChangedOnlyOnChanges` FAILED with "Expected: 2 But was: 3" (1 run, 0 passed,
  1 failed; `mutation-b.log`, `mutation-b.xml`).
- (c) Shared window frame: `ModWindowFrame.Apply` sets a padded window's `align-items` back to `Auto`. All 3
  `ModWindowFrameTests` FAILED ("Auto puts a narrow window's contents flush against its right edge", "Expected: Null
  But was: Auto"; 3 run, 0 passed; `mutation-c.log`, `mutation-c.xml`). The file was restored by a trap.

Not run against a broken change:
- Native:
  - `capture::tests::battle_uses_battle_party_and_reads_each_active_enemys_arena_fiend`
  - `capture::tests::empty_equipment_slot_is_no_capture_weapon`
  - `capture::tests::nothing_known_without_the_arena_list`
  - `capture::tests::field_party_capture_weapon_counts_only_the_first_three`
  - `capture::tests::reads_list_captures_and_area_progress_by_the_at_least_once_rule`
- EditMode:
  - `Api13ExposesArenaCapturesAreaProgressAndEnemyArenaFieldsReadOnly`. Its API 12 mod does check that the new
    fields read `nil` below API 13.
  - `AreaProgressCountsTheAreasFiendsCapturedAtLeastOnce`. It failed on the real code before the area-below-1 fix,
    which is how that bug was found, but no deliberate mutation was run against it.
  - `EnemiesChangedFiresWhenAnEnemysCapturesChange`
  - `CaptureNativeTests.MissingCaptureEntryPointWarnsOncePerRunWithTheRebuildCommand`

## A stale native plug-in, and missing entry points are now loud
The first live round (logs in `.scratch/capture-helper/stale-plugin-run/`) failed all four runs in the field with
`known=False`. The installed `libffx_unity_core.so` was built before this lane, so it had no `ffxu_capture_record`.
`FfxGame.Capture` caught `EntryPointNotFoundException` silently (the codebase's usual pattern), so the reader just
read nothing. The player is built from the plug-in in Assets, and `xleft.sh sync` does not rebuild native.

Fix (the lead's request): both catches, the reader's and the Capture grant's, now call
`FfxGame.NoteMissingEntry`. It logs one warning per entry point per run:
`ffx: native plug-in lacks ffxu_capture_record: rebuild with tools/native.sh install-unity`.
`FfxGame.MissingNative` keeps the text. `--selftest-capture-helper` fails with that text instead of `known=False`,
both in the field and when the Capture grant fails.

Test: `CaptureNativeTests.MissingCaptureEntryPointWarnsOncePerRunWithTheRebuildCommand`. EditMode can't reach the
reader's catch itself, because `FfxGame`'s constructor loads the native library and EditMode never does. So the test
checks the shared step the catches call:
- the warning text;
- once per run;
- a second entry point warns too;
- `MissingNative` holds both lines.

Recovery: native build, then `install-unity`, then an `nm -D` check that both exports are there, then a player
rebuild, a sync of both boxes, and the live runs again.

## Live runs, pictures (developer saves only)
Developer save 7, `--battle=3,0,0` (two arena fiends, both at 0 captures), `--mods --assume-focus`, headless on x-boss,
player built from `6a8d57fa2` with the rebuilt plug-in (exports checked with `nm -D`). All four PASS:

| run | look | result |
|---|---|---|
| `--selftest-capture-helper=capture` (Capture granted to the first member by the self-check) | Remastered | PASS: `known=True ready=True weapons=[True,False,False]`, 2 labels |
| same | Classic | PASS, 2 labels |
| `--selftest-capture-helper=no-capture` | Remastered | PASS: `ready=False`, 0 labels |
| same | Classic | PASS, 0 labels |

Pictures: `.scratch/capture-helper/shots/capture-{remastered,classic}.png` and `nocapture-{remastered,classic}.png`
(logs `live-before/`). After the centring fix all four runs were repeated on a player from `3f17a2ae1`: all PASS,
pictures in `shots-after/`, logs in `live-after/` (below).

The airship run is not done: see "Airship counter" above (the List can't be opened by scripted input, and FFXU
doesn't draw it).

## Cost
Plan (x-left, `--exclusive`, at most 300 s):
- `--selftest-capture-helper=capture --capture-cost=10`: in battle 3,0,0 with labels shown, measure only this mod off,
  on, off, on. Report the mods' own ms and bytes, main-thread work minus waits, render and GPU (mean, p95, p99),
  with the frame gap beside them.
- `--selftest-capture-helper=no-capture --capture-cost=10`: the same with no Capture weapon. It must show no measurable
  difference off vs on: no windows, and the mod only reacts to events.
- `--selftest-mods` already measures the field.
Results (x-left, `--exclusive`, 1861x1024 Vulkan, 10 s per phase, ~2,900 frames each; `live-cost-*.player.log`):

| run | phase | labels | mod ms mean / p95 / p99 | mod alloc | mainWork (minus waits) mean / p95 / p99 | render mean / p99 | GPU mean / p99 | gap mean / p99 |
|---|---|---|---|---|---|---|---|---|
| capture | off-1 | 0 | 0.036 / 0.055 / 0.062 | 0 B | 2.192 / 2.983 / 3.273 | 0.945 / 1.401 | 2.370 / 3.702 | 3.390 / 4.443 |
| capture | on-1 | 2 | 0.054 / 0.082 / 0.092 | 0 B | 2.250 / 3.029 / 3.351 | 0.956 / 1.397 | 2.410 / 3.712 | 3.444 / 4.457 |
| capture | off-2 | 0 | 0.037 / 0.055 / 0.063 | 0 B | 2.190 / 2.986 / 3.325 | 0.962 / 1.434 | 2.389 / 3.695 | 3.413 / 4.416 |
| capture | on-2 | 2 | 0.054 / 0.081 / 0.095 | 0 B | 2.257 / 3.064 / 3.353 | 0.955 / 1.370 | 2.421 / 3.715 | 3.464 / 4.501 |
| no-capture | off-1 | 0 | 0.040 / 0.060 / 0.068 | 0 B | 2.555 / 3.361 / 3.728 | 0.948 / 1.384 | 2.500 / 3.702 | 3.594 / 4.719 |
| no-capture | on-1 | 0 | 0.039 / 0.066 / 0.079 | 0 B | 2.336 / 3.173 / 3.520 | 0.960 / 1.396 | 2.425 / 3.695 | 3.471 / 4.544 |
| no-capture | off-2 | 0 | 0.036 / 0.055 / 0.063 | 0 B | 2.232 / 2.989 / 3.358 | 0.959 / 1.356 | 2.405 / 3.700 | 3.435 / 4.458 |
| no-capture | on-2 | 0 | 0.037 / 0.065 / 0.075 | 0 B | 2.184 / 2.954 / 3.270 | 0.979 / 1.364 | 2.413 / 3.688 | 3.452 / 4.408 |

- With a Capture weapon and two labels: the mods' own time +0.018 ms mean (+0.027 p95), 0 B; main-thread work
  +0.06 ms mean, render and GPU within noise (+0.01 / +0.03 ms).
- Without a Capture weapon: no measurable difference. The mods' own time is the same off and on (0.036-0.040 ms),
  0 B; main work, render and GPU move by less than the off-1/off-2 spread.
- Whole-frame GC allocation (the profiler's counter, not the mods') is ~0.9 KB/frame mean with the mod off and
  ~2.0 KB/frame on, in both runs; p95/p99 stay at 2,480 B (one 2,480-byte allocation on more frames). The mods' own
  measured allocation is 0 B. The landed ronso-hint lane's cost run shows the same step (1.1 → 2.5 KB/frame) when its
  mod is on, so this is the mod loader with one more running mod, not this mod's read. Not chased in this lane.

## Sweep
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/capture-helper tools/xleft.sh sweep 7 15 27` on x-left, player from `6a8d57fa2`:
7 PASS (mean 9.223, 22.2 s), 15 PASS (6.891, 25.0 s), 27 PASS (6.681, 22.9 s); 3/3 self-checks PASS, 3 exact
map/update matches, 3/3 within 12/255 (`sweep.log`).

## Label text centred: a shared fix in ModWindows (every padded mod window)
The lead asked for the label text centred in its box. The cause was not the mod: `ModWindows.Layout` set a padded
window's `align-items` to `Auto`, which UI Toolkit lays out like `flex-end`. A padded window wider than its contents
(min-width 160, or a set `width`) therefore drew its contents against its right edge: the label's text sat right, and
a row's name and value were pushed together at the right instead of spread across the window.

Fix (`ModWindows.cs`): the frame step is now `ModWindowFrame.Apply` (public, so EditMode can call it). A padded window
leaves `align-items` unset (the default `stretch`), so its rows and text span the window and a text item's own
`align` (left / centre / right) decides where its text sits. Bare windows keep `align-items: center`.

Test: `ModWindowFrameTests` (3 cases): a padded window (no width, and width 230) never gets `Auto`, and a window
switched from bare back to padded loses the bare window's `center`. EditMode has no panel to lay out in (laying out
needs an editor window on this machine's desktop), so the test checks the style the frame sets, not pixels.
Mutation (c): putting `Auto` back makes all 3 cases fail (see Mutation).

Other windows, before and after (the lead's check): the bundled `encounters` mod's HP windows (padded, no width, so
min-width 160) on developer save 58, battle 34,0,0, both looks, x-boss (`other-before/`, `other-after/`):
- before: each window's name/value row and bar hug the right edge, with empty space on the left (Larva's window
  shows it best; `other-before/zoom-before.png`), and the name and value touch.
- after (player from `3f17a2ae1`, both looks PASS): Larva's window (contents narrower than 160) has its name at the
  left, its value at the right and its bar across the window. Gold Element's window, whose contents already fill
  it, is the same as before. Nothing stretches wrongly. Zoomed strip, before (rows 1-2) and after (rows 3-4):
  `zoom-encounters-before-after.png`.

Re-taken label pictures (both looks), player from `3f17a2ae1`: capture and no-capture runs all PASS again
(`live-after/`), pictures in `shots-after/capture-{remastered,classic}.png` and
`nocapture-{remastered,classic}.png`. "Captured 0/10" is centred in its box in both looks; zoomed strip, before and
after for each look: `zoom-labels-before-after.png`.

## Known items
- Battle damage numbers can overlap a label briefly: both are drawn over the battle, and a number rising from a
  fiend passes through its label for a moment (seen in `shots/capture-*.png`). Not changed in this lane.

## Owner check
Settings › Mods: turn on "Capture helper".
1. Equip a weapon with Capture on someone in the front three.
2. Start a fight with arena fiends. Each one you have captured fewer than 10 times should show "Captured x/10" over
   its head, in both looks.
3. Swap the capture weapon off or out of the front three: the labels go.
4. Fiends at 10 and story bosses show nothing.
