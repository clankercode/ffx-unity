land with follow-ups
reviewed head 6ecbd7873

# B290 mod-actions: independent review (Opus, high)

Lane ready head 2298d7fe4; code head after the review fixes 8aeb0a3a1. Merged ffxu-dev at 4fb84d905
(B292/B293) and at 6ecbd7873 (B294 and the rest), both clean with no shared files.
Three fix commits, each with a test. Gates rerun on the merge.

## Findings

1. **Game write (cheats.rs).** Sound. The job runs on the game thread through `Game::enqueue_boundary_job`, the same
   path as room warp and the party picker. It re-reads the gate inside the job, so a request queued as the state
   changes is refused in the new state. AP goes through the game's own `MsSaveAddAP` one S.Lv step at a time, so
   S.Lv rises exactly as the battle-results count-up does: it stops at S.Lv 99, the rest is dropped and reported as
   `dropped`, and the amount is capped at 99,999,999.
   - Members not in the party are refused per member.
   - Aeons and Seymour can't be named: the mask is bits 0-6.
   - A KO'd member gets AP. That is what `MsSaveAddAP` does, and also what battle results do for a member KO'd
     before the end.
   - Nothing is written off the game thread. The C ABI only queues the job and reads tickets.
2. **Gap (fixed): save screen.** The gate refused battle, menus (including name entry, 0x4000), the sphere grid,
   `g_AbmapRunning`, room changes and jump requests, but not the save screen or a save being written. A grant could
   land in the middle of a save. The gate now reads the same save-machine and save-screen words that load-anywhere
   uses (abi/saves.rs).
3. **Bug (fixed): pending tickets were forgotten.** The ticket store kept 32 entries and dropped the oldest, even
   one that was still pending. With more than 32 grants waiting, a mod's ticket could go "unknown" (-1) before the
   game answered it. Now the oldest *answered* ticket is pushed out. With 32 pending, `ffxu_grant_ap` refuses with
   "too many grants are waiting for the game" instead of losing one.
4. **Gate (C#/Lua).** Sound.
   - `ffxu.cheats` exists only for API 12 mods whose mod.toml says `cheats = true`. API 11 and 13 mods have no
     `ffxu.cheats` table (tested).
   - `CheatGate` reads "Allow cheat mods" (or `--allow-cheat-mods`) live on every call, so a mod that registered
     before the setting changed is still refused. A reload rebuilds the tables from the manifest again.
   - A crafted manifest with `cheats = "yes"` or a non-bool value is refused at parse time.
   - Lua passes only a member index or "all", and an amount 1..99,999,999 or "next". No address or raw pointer
     reaches native code.
   - One log line and one toast per use, for both a refusal and a grant (seen live: one refusal line).
5. **Mods page at scale.** Live with 31 mods and 324 actions:
   - Scrolling, filtering ("tidus next" → 1 row) and the cursor (25) all worked.
   - Tab/pad North enter the filter box; Esc/East leave it before Back.
   - A filter rebuild costs 0.783 ms.
   - Mods with no actions are hidden.
   - EditMode covers an action removed while shown (`ARepublishWhileOpenKeepsThePageAndDropsAGoneMod`) and a
     handler that throws (`Api12AFailingActionStopsItsModAndSaysWhy`).
   - A long handler runs through the shared `Invoke` with the 4 ms `EventBudgetMs`. That budget is tested by
     `ModdingTests.AnEndlessLoopIsStoppedWithinItsBudget`; no test runs a menu action that is too long
     (follow-up).
   - `FfxuKeys.FocusOnDemand`/`FocusField`/`StopNavigation`/`StopTab` are new helpers called only by
     ModActionsView. PauseView keeps its own private StopNavigation, and no existing caller changed. Tab on other
     pages and B135's hidden bug-report field are untouched.
6. **Docs/API numbering (fixed).** docs/modding.md still said "this FFXU runs 12" after B291's API 13 merged. The
   grant_ap refusal list also lacked name entry, the save screen and the 32-wait. Both fixed. The FirstApi gates are
   right: menu/cheats from 12, B291's from 13.
7. **Small, not fixed (follow-ups):**
   - No explicit cutscene, field-control or event-worker refusal (map jump has these). The pay matches battle
     results, so the risk is low.
   - The bundled grant-ap mod builds its action names at load time, before a save is loaded. Before a load they
     use the default member names.

## Fixes (each with a test that fails without it)

- 59e7db291: grant AP refuses on the save screen and while a save is written. Test
  `the_gate_refuses_the_save_screen_and_a_save_being_written`; the name-entry 0x4000 case was added to the gate
  test.
- 8781c8d97: grant tickets never forget a pending one. The ABI refuses at 32 waiting. Test
  `tickets_answer_once_done_and_forget_old_ones` was rewritten.
- 8aeb0a3a1: docs name API 13 and the new refusals.

## Checks

- Mutation, native: with both fixes reverted, the two new tests fail and the other 8 pass (`review/mutation.log`).
- Mutation, C#: with `CheatGate` returning null, `Api12GrantApIsRefusedWhileCheatModsAreOff` fails (10/11 pass).
  The file was restored afterwards.
- At 8aeb0a3a1:
  - `native.sh clippy`: clean.
  - `native.sh test`: core 605/0/2, the other crates ok, cheats 10/10.
  - `install-unity`: 2 `ffxu_grant_ap*` exports, and the new refusal text is in the library.
  - `unity.sh check`: compile ok.
  - EditMode with the review filter: 229/229.
- Live on x-left, windowed, devsave 95, run 20261214-052927-1401923, `--selftest-mod-actions`: PASS, exit 0,
  0 log errors.
  - Refusal: names Settings › Mods › Allow cheat mods.
  - Grant: Tidus S.Lv 0 → 1, +6,205 AP, total 771,555 → 777,760.
  - The Status page shows S.Lv 1 and Total AP 777,760.
  - I looked at pictures 01-08 myself: Esc Mods list, scrolled to Test mod 24, filter, refusal, grant, F10 Settings
    › Mods (Mod actions · 324 actions, Allow cheat mods), the F10 Mods page, and Status.
- After merging ffxu-dev (6ecbd7873):
  - clippy: clean.
  - `native.sh test`: core 611/0/2, other crates ok.
  - build + install-unity, then `unity.sh check`: compile ok.
  - EditMode with the review filter: 229/229. The first try had 2 failures, both not from this lane:
    - NativeExports lacked `ffxu_set_cutscene_skip_active` because the merged B294 export wasn't built yet.
      Building fixed it.
    - `GcPauseWatchTests.StartWaitsForTheSpinnersFirstCount` failed while the box ran the native build and the
      sweep. It passed on both other runs and is not in this lane's diff.
- `xleft.sh sweep 7 15 27` (merged head): 3/3 PASS, 3 exact map/update matches, mean RGB diff ≤ 9.26/255.
- Both boxes cleaned (x-left: 409 MB removed; x-boss: nothing there).

## Follow-ups

- Explicit cutscene/event-worker refusal for grant_ap, matching map jump's gate, if the owner wants it stricter
  than battle results.
- grant-ap mod: refresh action names after a save loads (it shows the default names until then).
- Allowing cheat mods could show a one-time warning toast.
- An Api12 test with a menu action that loops past the event budget (the path is shared and already tested).

## Owner check

B290 Mod actions / Grant AP:
1. Load a save. Open Esc › Mods (or F10 › Settings › Mods › Mod actions).
2. Pick Grant AP › Tidus: AP for the next S.Lv. With "Allow cheat mods" off, it is refused and names the setting.
3. Turn on F10 › Settings › Mods › Allow cheat mods and run it again. The toast shows S.Lv n → n+1, and Status shows
   the new S.Lv.
4. Type in the filter (Tab or pad Y). Esc leaves the filter first, then the page.
