land with follow-ups
reviewed head b277bccc8

B499 save-editor-3 (gear slice, mod API 43): independent review and fix (Opus high). The lane was ready at
3b46cdb32. ffxu-dev was merged at 21b78a319 and then reviewed. There are eight review commits on top, one per
fix. Each fix was proven red first: a failing test, or a failing check for the gate fixes in finding 6.

## Findings

1. **Duplicate auto-ability in one piece (item 1, rule the game never breaks).**
   - `apply_set_gear_ability` checked only that the ability is valid for the gear type. It did not check whether
     another slot of the same piece already holds it.
   - The game's customize menu (`build_kaizou_rows`) marks an ability the piece already holds as taken, so the
     game never writes it twice.
   - Failure: Caladbolg with 'Magic Counter' in slot 1 could be given 'Magic Counter' again in slot 2.
   - The window also offered that card as a normal choice.
2. **Slot count below a filled ability slot (item 1).**
   - `apply_set_gear_slots` refused only a count below the *number* of abilities present.
   - A piece with a hole, e.g. [empty, 0x8001, empty, empty], could have its count set to 1. Ability slot 2 then
     sits outside the count.
   - MsSetSaveParam applies all four words regardless of the count, so the wearer kept a hidden ability the menu
     no longer shows.
   - The game fills abilities from the front and never makes this state.
3. **Gear list hid abilities after a hole (item 2 / display).**
   - The list row loop ran `for j = 1, row.used`, so after a Clear in slot 1 the list named only the first
     `used` words. The ability in slot 2 vanished from the list while still on the piece.
4. **Stale drawn ability slot (item 2, B518 class).**
   - `gear.index` was carried over when another piece was opened, and kept when the slot count went down.
   - Failure: open piece A at ability slot 4, go back, open piece B with 2 slots. The edit view drew slot 4. A card
     press then went to a slot the native side refuses, giving a refusal toast for a press that looked valid.
   - Same result after lowering the count below the drawn slot.
5. **Close vs a draw already under way (item 2, all four windows).**
   - The lists, attr, gear and blitz windows run their draws as `ffxu.task`s, each guarded by a generation
     number. Close did not bump that number.
   - Failure: a press on Close while a draw is between yields reopened the window on the draw's next resume.
   - The four windows share the pattern, so the fix covers all of them (fix the class, not the instance).
6. **The lane did not pass its own gates.**
   - `tools/native.sh clippy` failed on the lane's gear.rs (`-D warnings`):
     - type_complexity: the 8-tuple returned by `read_record`;
     - question_mark: a `let ... else { return None }`;
     - too_many_arguments: the test helper `put_gear`, which takes 10.
   - `SaveEditorStatsTests.BundledAttributesSectionStaysLockedWhileCheatModsAreOff` still expected 9 sections after
     the lane's merge. SaveEditorTests was updated to 10 (gear + blitzball), but the stats test was not, so it failed
     on the lane head.
   - The lane's REPORT ran neither clippy nor this test class after its last merge.

Checked with no fault found:
- **Item 1, write path:**
  - Every write goes through `QueueSaveEdit`, so it is typed and applied at the frame boundary.
  - Battle, blitzball game and save-screen refusals match the earlier slices; the refusal toasts now include
    the two new short forms.
  - The valid list comes from the game's kaizou table per gear type.
  - Max 4 slots.
  - Equipped gear and the "in use N of 200" count stay consistent: gear is never created or deleted, and the
    wearer is rebuilt by the game's own MsSetSaveParam.
- **Item 2, other press sites:**
  - Card and Clear handlers capture slot and index at draw time (the lane's fix b8485a726).
  - Tabs capture their own count.
  - List scrolling uses the drawn row's slot.
  - A piece removed while its page is open shows "slot empty" and every press refuses natively.
- **Item 4, mod API:**
  - The API 43 functions are documented in docs/modding.md and gated by `Api >= 43`.
  - `ffxu.save.gear()` rows are read-only tables like the other slices.
  - `CurrentApi` stays 47 (set by B518); this lane does not move it.

## Fixes (commits on lane/save-editor-3)

- 6506f55b3 refuse an auto-ability the piece already holds in another slot.
  - Native refusal "already in ability slot N".
  - Toast "already on the piece".
  - Cards show a "Slot N" badge, muted.
- b09b02634 slot count never below the last filled ability slot.
  - Native refusal.
  - Toast "ability past that count".
  - Window hint "never fewer than the last ability slot in use (N here)".
  - docs/modding.md table updated (duplicate refusal, clear on an empty slot is a no-op, last-filled-slot rule).
- 9ed0c4d5c gear list names every ability word, not the first `used`.
- 7bce1c458 the drawn ability slot is always one the piece has: a new piece starts at 1, and a lower count clamps.
- 09c838f44 Close wins over a draw already under way, in the lists/attr/gear/blitz windows (gen bump in each
  Close handler).
- 4b1fe8f9e test: an open, idle gear window allocates nothing per frame (item 5).
  - 60 frames of ResumeTasks + Update + Frame + PollCheats inside `Allocations.None`; passes on the lane's code.
  - No code change needed.
- 6146967a5 stats test expects 10 sections (gear + blitzball), as SaveEditorTests already does.
  - Red: 428 run, 426 passed, 2 failed (`.scratch/unity-EditMode.NL44CTEx.xml`). One failure was this test; the
    other was NativeExportsTests, because the installed plug-in was older than the merged ffxu-dev.
- b277bccc8 clippy clean on gear.rs.
  - `read_record` returns a named `GearRecord` instead of an 8-tuple, and the reader uses `?`.
  - The `put_gear` test helper gets the repo's usual `allow(clippy::too_many_arguments)`.
  - No behaviour change. Red: `tools/native.sh clippy` failed with 3 errors
    (`.scratch/save-editor-3/review/native-chain.log`).

Red first:
- native `save_editor::gear`: 11 passed, 2 failed (the two new tests).
- EditMode `SaveEditorGearTests|SaveEditorTests`: 12 run, 7 passed, 5 failed (every new test and assertion),
  `.scratch/unity-EditMode.LRrtVMVM.xml`.

Green:
- native gear 13/13.
- the same EditMode filter 23/23 (`.scratch/unity-EditMode.AxttD5R0.xml`).

## Checks (on b277bccc8)

- `tools/native.sh clippy` clean, after b277bccc8. It failed with 3 errors on the lane head.
- `tools/native.sh test linux`: 1093 passed, 0 failed, 4 ignored.
  - The gear module: 13/13, including the 2 new tests.
  - Build and install-unity: OK.
- `tools/unity.sh check`: OK.
- `python3 -I tools/check-test-filter.py`: ok. The filter selects every touched class:
  - SaveEditorGearTests (13 tests);
  - SaveEditorTests;
  - SaveEditorStatsTests;
  - both ModdingTests files.
- `tools/unity.sh test EditMode "SaveEditor|Modding|NativeExports|Cheat|ModActions|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  - **428 total, 428 passed, 0 failed**, exit 0 (`.scratch/unity-EditMode.SsZ3v93X.xml`).
  - Before 6146967a5 and the native reinstall, the same filter gave 426/2.
- Idle allocation: an open gear window over 60 frames allocates 0 B (AnOpenIdleGearWindowAllocatesNothingPerFrame
  under `Allocations.None`). AllocationWindowsRuleTests passes.
- Live: `tools/unity.sh build linux64` from b277bccc8, then a hidden x-boss run:
  - command: `--selftest-save-editor-gear --devsave=108 --mods`;
  - log `.scratch/xleft/20261218-025711-2917337.log`: exit 0, log-scan 0 exception/error lines;
  - result: **PASS**. 'Strength +3%' (0x8062) was set in ability slot 4 of Tidus's Caladbolg, replacing 'Magic
    Counter'. Save + reload kept it with the wearer's stats.
- Boxes cleaned: x-boss run folder removed (1.1 GB); x-left had nothing.

## Implementer quality (DeepSeek-Flash lane)

Did well:
- The native side is sound and shaped like the earlier slices:
  - typed SaveEdit variants;
  - the valid list read from the game's kaizou table, not hand-written;
  - the wearer rebuilt through the game's own MsSetSaveParam;
  - refusals that match the earlier slices.
- It found and fixed one B518-class stale press itself (card/Clear capture, b8485a726).
- It merged two busy ffxu-dev rounds (12 conflicted files) without losing either side, apart from the one stale
  section count in finding 6.
- It documented API 43 fully.
- It ran a real save + reload self-test on x-boss and fixed its own self-test when the first ability it picked
  did not fit.
- The stills read right.

Did badly:
- It copied the "fewer than present" rule without asking what the game actually forbids. That missed both the
  duplicate-ability rule and the hole case, so the editor could make two save states the game never makes.
- The list loop trusted `used` as a prefix length, which hides abilities after a hole the editor itself can
  create (Clear in slot 1).
- It fixed the one stale-press site it saw but did not look for the class: the carried ability index across
  pieces and count changes, and Close vs a running draw in all four windows.
- Its tests covered only the happy path plus the refusal toasts, never an edge the brief named (holes, duplicates,
  slot-count edges, another piece). Findings 1-5 were all reachable from the brief's own item list.

## Follow-ups (none block landing)

1. Pickup toasts still draw over the editor's rows and buttons (BACKLOG B518 follow-up 2, "toasts over mod
   windows"). Seen again in the gear stills. Not fixed here, as the brief asked.
2. The live self-test checks one ability set + save + reload. Slot-count changes and clears are covered by
   native and EditMode tests but not by a live save + reload.
   - A second self-test leg could lower and raise a count, clear an ability and reload.
   - "New gear" cannot happen in this slice: the editor never creates or deletes a piece. Nothing to check.
3. The Close-vs-draw fix (09c838f44) touches the lists, attr and blitz windows from slices 1, 2 and 5 as well.
   Worth one look in the next owner build that those windows still close on the first press.

## Owner check

In a build with this lane:
1. Open Esc › Mods › Save Editor › Equipment & Auto-Abilities and pick an equipped weapon with free ability slots.
2. Open an empty ability slot. An ability the piece already has shows as "Slot N", greyed; pressing it gives
   "already on the piece".
3. Pick another valid ability, save in game, and reload that save. The ability is still there and the wearer's
   stats look right.
4. Clear ability slot 1 on a piece with two abilities. The list still names the second one. The slot-count tabs
   refuse a count below that slot ("ability past that count").
5. Close each Save Editor window once and check it closes on the first press.
