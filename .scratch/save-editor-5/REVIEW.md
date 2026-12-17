land with follow-ups
reviewed head 8d4d95205

# Review of B518 save-editor-5 (blitzball slice), Opus high

Lane ready at 3dccd7bf1 (report 37cf1dbfe). I merged ffxu-dev (304175a82), checked the native code against
`upstream/ffx-rust/docs/formats/save.md` and the game's own code, and fixed one real bug test-first.

## Commits from this review

- 304175a82: merge ffxu-dev. B516 magic-urn took API 46, so this lane's 47 sits above it. ModManifest.CurrentApi = 47,
  the version pins in ModdingTests/ModdingApi41Tests and the docs order (46, then 47) all agree. No gap and no clash.
- e9c2c7483: test (red first) `SaveEditorBlitzTests.BlitzballClicksBeforeARedrawActOnTheDrawnPlayerAndSlot`. Red
  result: after picking Wakka, a click on Tidus's still-drawn "Jecht Shot, click to learn" card sent
  `{"player":2,"tech":17,"learned":false}`, so Wakka forgot a tech instead of Tidus learning one (red XML kept in
  `.scratch/save-editor-5/review/red.xml`).
- 8d4d95205: fix `main.lua:1036-1075`. `step_blitz_level`, `toggle_blitz_tech`, `equip_blitz_tech` and
  `clear_blitz_slot` now take the player (and slot) the cards were drawn for, so they no longer read the live pick
  (`current_blitz_player()` is removed). A redraw is an `ffxu.task` that first runs on the next frame, so a click
  between a pick and the redraw used to land on the old cards with the new player. The same holds for slot tabs in the
  Equipped view (equip went to the new slot) and level steps (the old card's +1 went to the new player).

## Findings by check

1. **Bytes and limits: right.**
   - The level is at 0x15ba, 1..=99 (`blitz.rs:222`).
   - Slots are at 0x157e. `level_slots` (`blitz.rs:64`) gives 0 below 3, then 1..5 at levels 3/7/12/20/30. The
     self-test checks `slots == slots_by_level`.
   - Learned bits: page 1 (0x11ec) holds techs 1..30 and page 2 (0x12dc) holds 31..60. Tech 0 and tech 61 are refused.
   - Equipped: 60 × 5 at 0x1452, with 0 and 0xff read as empty.
   - Free agents (team 255) are listed and editable.
   - These are refused: a player index out of range, an equip of a tech the player hasn't learned, a duplicate equip,
     and a slot past the count.
   - Forgetting an equipped tech clears every slot holding it (`cleared_slots`, `blitz.rs:263-310`).
   - Lowering the level lowers the slot count to `level_slots(level)` and leaves the bytes in the slots that drop off.
     The game's own rule after a match only raises the count, on the exact thresholds, and never lowers a level. The
     match script reads only slots below the count, so the leftover bytes are inert. This matches the game's read
     rule. The UI shows those slots as unused and lets the player clear them. See follow-up 3.
2. **Refusals go through the shared gate.** The gate (`save_editor.rs:415`) is shared with slices 1, 2 and 4. It
   refuses during a blitzball game (`BLTZ_FLAG`, `save_editor.rs:426`; test `gate_refuses_during_a_blitzball_game`,
   `blitz.rs:895`), in battle, during save/load, during a room change, in a locked cutscene, and with no game. Every
   refusal comes back as a value and is shown as a toast, the same way as slices 1, 2 and 4. Nothing throws.
3. **API 47 gating is right.** Below 47 the tables are absent, they are gated on cheats, and errors come back as
   values. The docs section follows API 46 (`docs/modding.md:2234`). MaxActions 32 → 40 (`ModHost.Api12.cs:56`) is
   safe:
   - the limit is per mod, so older mods only gain headroom;
   - the Mods page (B446, `ModActionsView`) is one ScrollView with per-row arrays and has no 32-sized storage.
   I kept it in this lane.
4. **Names come from the game's text.** Player, team and tech names go through the existing resolvers. I found no
   copied name lists.
5. **Lua UI.**
   - Stale press: fixed above.
   - Refusals are shown as toasts.
   - No per-frame allocation: the C# paths allocate only on read and edit calls. The AllocationWindows rule tests
     are in the run below.
6. **Self-test.** `SaveEditorBlitzSelfTest` installs only with `--selftest-save-editor-blitz`, so it costs nothing
   otherwise. It fails without `--devsave`. Its steps are: level +10, learn, equip, SaveHere, LoadSave, then check
   level, slots, learned and equipped after the reload. Each step fails the run if its check fails.
7. **B499 merge**: see below.
8. **Still questions.**
   - `04-level-raised.png`: the toast is drawn by the shared toast layer, not by the list. `ModRuntime.Toast` goes to
     the pickup feed on FFXU's UI canvas (sortingOrder 10), and mod windows are on ModPanels (sortingOrder 5), so
     toasts always draw above mod windows. The Learn list is clipped properly.
   - `06-equipped.png`: yes, that is the usual place. Every mod toast goes to the lower-middle pickup feed, which
     stacks up to 4 rows. A window that is tall or sits low gets covered, as save-editor-4's review already noted.
     See follow-up 2.

## Tests

After the merge and fix, on the reviewed head:
- Native `save_editor`: 63 passed / 0 failed. Clippy was clean on the merged tree (the review commits after it change
  only Lua and C# tests). Native build and install-unity OK.
- `tools/unity.sh check`: "FFXU compile ok".
- `check-test-filter.py` passed on the prompt's filter.
- EditMode on that filter: 592 total, 592 passed, 0 failed, 0 skipped (`.scratch/unity-EditMode.nJIYMqip.xml`). The
  new `BlitzballClicksBeforeARedrawActOnTheDrawnPlayerAndSlot` passes. Before the fix it failed (red.xml).
- Live: I rebuilt the Mono player at 8d4d95205 (the player's main.lua matches the fixed source). I ran it on x-boss with
`--selftest-save-editor-blitz --devsave=108 --mods` (hidden run, exit 0, log-scan ok):
- **PASS**: Tidus went from level 6 to 16, with slots 1 → 3.
- Jecht Shot 2 was learned and equipped in slot 2.
- After the save and reload, the level, slots, learned techs and equipped techs all stayed, and the window rows
  matched.

The run folders on x-boss and x-left were then removed.

## Follow-ups (not blocking)

1. Slice 2 has the same stale-press bug: `toggle_ability(a)` (`main.lua:699`) and the stat steps read the live
   `attr.chr`. A click on an ability card just after a character pick goes to the newly picked character. The fix is
   the same as here: pass the drawn character into the handler.
2. Toasts over mod windows: move the pickup feed clear of an open mod window, or let mods place their toasts.
   save-editor-4's review raised the same thing.
3. Optional: when the level goes down, also clear equipped bytes past the new count. Today they are inert, as the
   game leaves them, but they reappear if the level goes back up.

## B499 merge note (save-editor-3 gear, API 43, not merged here)

`git merge-tree` of this branch with lane/save-editor-3 (aaba258a9) conflicts in 12 files. Keep both sides in each:
- `ModManifest.cs`: CurrentApi stays 47. Add 43 = B499 to the version comment.
- `ModHost.Api12.cs`: one `MaxActions = 40` line, with a comment naming both lanes. Union of both ShortReasons lists.
- `ModHost.Api26.cs`: union of the CopyIfPresent fields and of the summary dispatch arms.
- `ModRuntime.cs`: both service interfaces and both caches.
- `native/.../save_editor.rs`: `mod blitz; mod gear;`; both SaveEdit variant sets; both parse and apply arms; both
  `read_section` arms ("blitzball" and "gear").
- `main.lua`:
  - both section blocks;
  - both `if X.open then draw_X()` lines in `refresh()`;
  - both `map_loaded` resets.
  The gear handlers should take the drawn character the way the blitz handlers now do.
- `mod.toml`: api 47, one header and description listing both sections, a version bump.
- Tests:
  - `ModdingTests` / `ModdingApi41Tests`: pins at 47;
  - `SaveEditorTests` / `SaveEditorStatsTests`: api 47, section count 10, action count 34, and fake services that keep
    both GearJson and BlitzJson.
- `docs/modding.md`: the API 43 section goes in number order, before 46 and 47. Keep both rows in the save-editor
  list.

## Owner check

Open the Save Editor's **Blitzball: Players & Techs** window on a developer save, with cheats on. Pick a team and a
player. Then:
- Raise the level: the slot count follows the 3/7/12/20/30 thresholds.
- Learn a tech, then equip it.
- Save, reload, and check that all of it stayed.

Also try clicking a card right after picking another player or slot tab. The edit should go to the player and slot
the card was showing. During a blitzball game every edit should be refused with a toast.

## Implementer quality (DeepSeek-Flash trial)

The native code was careful and right: the offsets, limits and refusals match the game, and the tests are thorough
(12 native tests, 6 EditMode tests at ready). The self-test, docs and stills were complete. It missed the
multi-frame redraw race in the Lua window: handlers read the live pick instead of the drawn one. That bug was found
in review, not by its own tests. The report was accurate.
