land with follow-ups
reviewed head d2ab9310c

# B291 capture-helper: review (Opus, high)

Lane commits 3f17a2ae1 (ready) and 46692ff8b (report). One review commit: d2ab9310c.

## Findings

1. **The Capture grant is safe.** `ffxu_selfcheck_give_capture` is checked against `capture_check_running(args_os())`
   twice: once when it is queued (game.rs `give_capture_for_self_check`) and once when it runs (Job::Capture). This is
   the same pattern as the Firestrike, Overdrive gauge and Wakka reels grants. The only C# caller is
   CaptureHelperSelfTest. No Lua, mod or setting path leads to it, and API 13 has no write functions. Note: the gate
   is the command-line flag, not a dev-build check, so release builds carry it too, like the other grants.
   Everything else (the reader, ffxu.state.arena/capture, area_progress) only reads.
2. **The arena reader is right.** I checked it against upstream ffx-rust (atel_check_capt_monster, death.rs,
   save.rs, save_param.rs, ms_monster_capture). The list has 139 rows of 8 bytes at 0x00c86708 (+2 species, +4 area).
   CAPTURES is a u8 per row at 0x01130c9c, clamped to 10. The party comes from BATTLE_PARTY in battle and IN_PARTY in
   the field. The weapon is read from PLY_SAVE+0x2d → g_Equipment, Capture = 0x807a.
   - The enemy's +0x6d6 comes from monster record +0x78. Non-arena fiends, bosses (0xff), inactive enemies (+0xdc8)
     and rows ≥139 give NONE, so no label is shown.
   - Outside capture areas, only a listed fiend shows a label.
   - Area Conquest counts fiends captured at least once. An area below 1, or no data yet, gives 0/0.
   - Names come from the runtime dictionary. No game text is in the diff.
3. **API 13 is safe.** The new fields are gated per API (battler `arena_id`/`captures` only for api ≥ 13, event
   `captures_changed` through FirstApi13Event). Arguments go through AsType. Tables are read-only, and the sandbox and
   budgets are unchanged. The read runs only while a running mod uses api ≥ 13, so with the setting Off or no mod it
   costs nothing. CurrentApi moved from 11 to 13 because 12 belongs to B290. B290 is not in ffxu-dev yet, so whichever
   lands second must merge both API sections and both FirstApi gates.
4. **ModWindows.cs, the shared fix.** Padded windows now leave align-items at stretch, so rows start from the left.
   - Larva was fixed. "Gold Element1200 / 1200" still drew label and value touching, because a bar's head had no gap
     when its text filled the window.
   - **Fixed in d2ab9310c:** `ModWindowFrame.BarHead` gives the value a 12 px left margin, as a row's value has. The
     new test BarHeadKeepsAGapBetweenLabelAndValue covers it.
   - Live check: the Gold Element head now has a gap. The field Encounters counter, the Reset button and the Widgets
     window draw correctly. Buttons in padded windows are now full width, which reads as intended.
5. **CaptureNativeTests alone was not enough.** A warning logged once is easy to miss, and the first live round read
   nothing because of an old plug-in. **Added NativeExportsTests** (d2ab9310c).
   - It finds every `[DllImport("ffx_unity_core")]` by reflection and looks each name up with dlsym in the installed
     Linux plug-in.
   - It fails with the list of missing names and the rebuild command, so it catches this for every import, not just
     capture.
6. **No other defects found.**

## Fixes

- d2ab9310c review(capture-helper): bar head gap (ModWindowFrame.BarHead + test), NativeExportsTests.

## Checks (all from d2ab9310c)

- `tools/native.sh clippy`: exit 0.
- `tools/native.sh test`: 684 passed / 0 failed / 4 ignored.
- `tools/native.sh install-unity`: plug-in has `ffxu_capture_record` and `ffxu_selfcheck_give_capture` (259 ffxu_
  exports).
- `tools/unity.sh check`: ok.
- `tools/unity.sh test EditMode "Modding|Capture|ModWindowFrame|BattleInfo|Arena|UiOrder|NativeExports"`: 200/200.
- My mutations, each restored afterwards:
  - Native: dropping the +0xdc8 active check makes `battle_uses_battle_party_and_reads_each_active_enemys_arena_fiend`
    FAIL.
  - C#: AreaProgress `>= 1` → `>= 10` makes `AreaProgressCountsTheAreasFiendsCapturedAtLeastOnce` FAIL.
  - Gap: `marginLeft = 0` makes `BarHeadKeepsAGapBetweenLabelAndValue` FAIL.
- Live runs (x-boss, hidden, Remastered, devsave 7, battle 3,0,0):
  - `--selftest-capture-helper=capture`: PASS, 2 arena fiends, 2 labels. The picture shows "Captured 0/10" over both
    piranhas.
  - `=no-capture`: PASS, 0 labels. The picture shows no labels.
- Encounters (devsave 58, battle 34,0,0): PASS. The picture shows the Gold Element gap fixed.
- `--selftest-mods` samples: PASS. Pictures of the field counter, Reset and Widgets look right.
- Sweep 7 15 27 (x-left): 3/3 PASS, 3 exact map/update matches. Worst mean RGB difference 9.224 (0-255).
- Both boxes cleaned (`clean --all` on x-left and x-boss).

## Follow-ups

- Airship capture counter: not done, because that screen is the game's (Flash), not FFXU's.
- Damage numbers can overlap a "Captured n/max" label (seen in the capture picture). The labels need a small offset or
  should sit under the numbers.
- B289 arena-ui reads the same arena list. One shared reader is better than two.
- B290 (API 12) and B291 (API 13) must be merged with care. CurrentApi, both doc sections and both FirstApi gates
  have to survive.
- The grant is gated by a command-line flag, not by the build type. That matches the other grants. Gating every
  self-check grant to dev builds would be one change for all of them.
- The x-boss player shows a "Key bindings are corrupt" toast at start. That comes from the box config, not this lane.

## Owner check

Capture helper (B291). Enable the "capture-helper" mod (Settings › Mods). Equip a Capture weapon and enter a fight with
arena fiends (Besaid piranhas will do). Each fiend not yet at its cap should show "Captured n/10" above it. With no
Capture weapon in the party, no labels show. Bosses never show one. Capture one fiend and check that its count goes
up. Then check that a mod window with a long bar label (Encounters on Gold Element) keeps a gap before the numbers.
