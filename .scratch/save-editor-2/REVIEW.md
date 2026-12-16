land with follow-ups at 8855904c1

# Review B484 save-editor-2 (glm-5.4, high, review-and-fix)

ffxu-dev `7f80f1b32` is in the branch (still its tip when this was written). Lane head `34479717b`, code tip
`6abb730f0`. Four fix commits, one each. The diff was read against the game's own code in ffx-rust
(`ffx-battle/src/save_param.rs`, `minor.rs`, `ffx-sg/src/abmap.rs`, `ffx-system/src/wp5h_devsave.rs`,
`docs/formats/save.md`), not against the report.

## Findings

1. **Writes: the right fields, within the game's limits. No defect.**
   - HP and MP `+0x1c`/`+0x20`; HP 0 refused; never above the maximum.
   - Max HP, max MP and the eight stats: the bonus `+0x04`/`+0x08`, `+0x0c`..`+0x13`, then the game's
     `MsSetSaveParam` (0x0078_60f0), so the limits are the game's for what is worn: 9,999 HP and 999 MP, 99,999 and
     9,999 with Break HP / MP Limit, stats 1..255 with Evasion 0.
   - AP `+0x18` and the total `+0x14` through `MsSaveAddAP` (0x0078_4610), which also levels up, so an AP that would
     reach the next S.Lv is refused.
   - S.Lv `+0x3b`, kills `+0x54`, Overdrive mode bits `+0x88` with the counters `+0x60+2*mode`, the mode in use
     `+0x38` (learned modes only), abilities through `MsSetSaveCommand` (starting, Overdrive, grid-taught and the last
     in its tab stay).
   - The character index is bounded at parse (0..=17). Every write is read back, and the old bonus goes back when the
     game's answer is not what was asked. `run()` asks the gate before any edit, so nothing is written with no save
     loaded or during a battle. An aeon's record becomes the game's own (Yuna's values).
   - Tried and withdrawn: refusing an S.Lv below `+0x3c`. Developer save 1 has Yuna at S.Lv 0 with 2 there, so that
     byte is no floor. A comment in the developer-save test says so now.

2. **The keep rule: right for both kinds of record. The lane's account of the second kind was wrong.**
   - The notes, the self-test and `docs/modding.md` said a record the game would not work out is "a save written by
     other tools, as the developer saves are". The game writes no such record: `MsSetSaveParamAll` runs at the end of
     the menus' load path, and `MsSetSaveParam` at every node of the grid and at a change of gear.
   - The real cause: the developers' loader at boot (`TkDebugLoadViewerSave`, `wp5h_devsave`) copies the save block
     and jumps to the map. It does not run the menus' path (`eiAbmParaGet`), which rebuilds the sphere grid's totals
     in `g_BtlAbilityMap` first. After `--devsave=N` the totals are empty, so every value before gear reads as the
     record's own bonus alone (developer save 108, Tidus: Strength 15 and max HP 520 read, 55 and 4,420 held).
   - Live run 1 (a Strength edit taking HP 4,420 to 520) was the game's routine run on such a record.
   - On a game-written record the rule does nothing: the game's answer for the record as it stands is what it holds,
     and `moved` finds nothing to write.
   - Native tests on both sides: the lane's `a_record_holding_other_values_keeps_them_and_moves_the_edited_one`, and
     the new `a_record_the_game_worked_out_keeps_its_edits_through_the_load`.

3. **The in-game load does not touch a record the game wrote. An edit on a real save survives save and in-game load.**
   - Native: ten edits on game-written records (Strength, max HP with Break Limits and +20% gear, HP, Yuna's Magic,
     an aeon's Strength, AP, S.Lv, kills, an Overdrive mode, a learned ability), then `MsSetSaveParam` for all
     eighteen characters, which is how the load path ends. Nothing changes but the aeons no edit named: their Magic
     follows Yuna's, as at every battle's end.
   - Native, the other side: with the totals missing, then put back before the game's routine, the load finds the
     record already what it works out.
   - Live, new section 10: after the first load made the record the game's own, Strength 55 to 56 through the window,
     then a second save and load: 56 before gear and as held, base max HP 4,520 kept.
   - So a follow-up, not a blocker.

4. **API 39 gating: right. Older mods see no change but new toast texts.**
   - `Api39Save` and `Api39Cheats` are registered only at `Api >= 39`; `CurrentApi` is 41; refusals come back as
     values, wrong arguments throw as the rest of the API does; `docs/modding.md` has version 39 after 38's section.
   - The new toast rules key on words only the new refusals contain, `CopyIfPresent` adds only keys present in an
     operation's own result, and `SaveStatsSummary` only the seven new operations.
   - Defect fixed: in `ModHost.Api12.cs` `SaveRuleToasts` had been inserted between `ShortReasons` and its own
     summary (two summaries on the new field, none on the dictionary). Over-indented lines in `Api12.cs` (one),
     `Api26.cs` (`known_count`, `case "set_primer"`), `Api39.cs` (`SaveInt`, one summary).

5. **Lua UI: right.**
   - Stale press (b022fc883): a press remembers its ask per strip (`attr_pending[key]`), a redraw uses the remembered
     value, and the entry goes only when no ask is busy. A press before the redraw steps from the last ask.
   - Refusals are toasts through the host's short forms. The window draws on answers and refreshes only: no per-frame
     work in C#, and `AllocationWindowsRuleTests` pass.
   - The Mods page is at 32 of 32 actions. `ffxu.menu.row`, `action` and `toggle` throw "a mod may add 32 actions at
     most" (`MaxActions = 32`, `ModHost.Api12.cs:56`), so a 33rd action would stop the Save Editor from loading at
     all. A follow-up before slices 3 and 5.

6. **Self-test: right.**
   - It installs only with its flag, and now refuses to start without a developer save. It drives the window through
     the mod's own rows, reads through the mod API, saves and loads through the UI's `SaveHere` and `LoadSave`, and
     quits through `SelfTestExit`. No battle or game gate is called from FFXU.Modding (`BattleUiTests` pass).
   - It ran on developer save 108 only, saving inside the run's own folder.

## Fixes (one commit each)

- `131c8f4dd` native: the notes say what makes a record the game would not work out; the new test above.
- `91c1fc2b9` C#: the summary back on `ShortReasons`; the indentation. No behaviour change.
- `87766d645` self-test: the developer-save guard, the true cause in its notes, section 10 (the second reload).
- `8855904c1` docs: the `save_set_stat` row in `docs/modding.md`.

## Checks at 8855904c1

- clippy: ok.
- Native, `-p ffx-unity-core save_editor`: 51 passed, 0 failed (the lane's 50 and the new one).
- Native built and installed (the library is built at `131c8f4dd`; no native change since).
- `FFXU compile ok`.
- EditMode, the brief's filter (`SaveEditor|ModdingApi|Modding|BattleUiTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`):
  440 run, 440 passed, 0 failed, 0 skipped.
- Player built: 0 errors.
- Live, x-boss, developer save 108, run `20261217-062235-1211458`: PASS, exit 0, log-scan 0 error lines.
  "after the second save+reload: Strength (before gear) 56 (asked 56), as held 56 (was 56), HP 4420/4520 (was
  4420/4520), base max HP 4520 (was 4520)". The run folder is removed.

## Follow-ups

1. **The developers' loader at boot leaves the sphere grid's totals out** (pre-existing, outside this lane, developer
   saves only). Until the first in-game load the values before gear read as the bonus alone, the game's own
   `MsSetSaveParam` on such a record would collapse the stats, and anything that trusts `g_BtlAbilityMap` sees it
   empty. Running `eiAbmParaGet` after the copy would close it.
2. **The Mods page has no room left**: the Save Editor is at 32 of 32 actions. Slices 3 (gear) and 5 (blitzball) need
   the cap raised, or a sub-page of the editor's own.
3. The lane's own: the self-check opens no Status page; Overdrive mode names are a fallback list.
4. Notes, no action: after an edit to Yuna, her other aeons' records take her new values at the next load or battle's
   end, not at once (the game's behaviour). In the developers' state a stat whose bonus is 0 reads 1 from the game's
   floor, so an edit of it lands one short of what the load then works out.

## Pictures for the lead (not read by me)

`.scratch/save-editor-2/review/stills/`, from the review's live run. `04-strength-plus-one.png`: the Attributes view,
Strength strip 16, HP row "4,420 of 4,420". `05-max-hp-raised.png`: max HP 620, HP row "4,420 of 4,520".
`11-after-reload.png` and `12-second-reload.png`: the view after each load; 12 should show Strength 56.

## Owner check

**Save Editor: party and aeon attributes** (B484). Allow cheat mods. Esc › Mods › Save Editor › Party & Aeons:
Attributes. Pick Tidus. Strength +1: only Strength moves, HP and its maximum stay. HP −1 and +1. Max HP +100.
Abilities: click a learned one to forget it, click again to learn it. Save in game, then load that save: every edit is
as you left it (Strength one higher, the maximum 100 higher), in the window and on Triangle › Status. Try HP 0, or a
max HP above 9,999 without Break HP Limit: a short toast says why and nothing changes.

## Left in `.scratch/`

- `save-editor-2/review/` (14 MB): the step logs, `live-run.log`, `stills/` (12), the three scripts.
- `save-editor-2/logs/`, `stills/` (11), the scripts, `REPORT.md`, `PROMPT.md`: the lane's.
- `unity-EditMode.4Ie8GpmY.xml`, at the top of `.scratch/`: the results file `tools/unity.sh test` wrote.
- `xleft/`, at the top of `.scratch/`: the lane's run logs (the review's is moved to `review/live-run.log`).
