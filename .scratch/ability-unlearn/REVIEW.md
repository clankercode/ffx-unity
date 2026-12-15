land with follow-ups
reviewed head 491f67c31

# B431 ability-unlearn: review (Opus, high)

## Merge
- `57c889f49` merges ffxu-dev. B432's API 31 and this lane's API 30 are kept side by side.
  - `CurrentApi` is 31.
  - `docs/modding.md` documents API 30, then API 31.
  - API 30's events come before `AutoBattleTurn`/`AutoBattleChanged`.
  - The gate tests check that an `api = 30` mod sees no API 31 call and an `api = 29` mod sees neither.

## Findings and fixes
Each fix has its own commit and a test that failed before it.

- **A. Cheats off or the mod stopped still edited the game** (important). `7c604fa1e`.
  - The native kept set is process-wide. Once the mod pushed it, the game kept clearing those learned bits at every
    frame boundary after Allow cheat mods went off, after the mod was switched off or reloaded, and after all mods were
    turned off.
  - Fix: the host owns what the game holds. That is the running owner's last list while `CheatGate` passes, and an
    empty list otherwise. `SyncKeep` runs from `PollCheats` and costs one compare while in line.
  - Test `TheGameKeepsNothingWhileCheatsAreOffOrTheCuratorModStops` failed before.
- **B. `grid_taught` came from the wrong table** (important). `77a471530`.
  - It used ffx-rust's `SAVE_COMMANDS` census, which lists only 0x3056 and 0x3058-0x305f in the page range.
  - So the page, `ffxu.abilities` and the unlearn results said Cure, Steal and most grid abilities were not taught by
    the grid.
  - Fix: a node kind's panel.bin record +0x12 is the command its node teaches (`AbmapShowNodeMessage`). The importer
    reads that set once.
  - Test `grid_taught_is_what_a_sphere_grid_node_kind_teaches` failed before on 78 commands.
- **C. The Abilities page action built strings every frame** (cost). `0e9d09aee`.
  - `SyncAction` rebuilt the button text, the hint and the key name on every frame the page was open.
  - It now rebuilds them only when the selection, the confirm, cheats, the note, the model hint or the bound key
    changes.
  - Test `TheActionAllocatesNothingPerFrameWhileThePageSitsStill` covers an allowed row, an armed confirm, a refused row
    and cheats off. It uses `Allocations.Least` over 100 syncs and failed before on the allowed row.
- **D. The in-battle still could not show a refusal** (self-test). `4a7578ee7` and `491f67c31`.
  - The lane's still 10 caught the battle-entry shatter.
  - The run now waits for the battle command menu (`PanelOpen` and `BattleDepth == 0`).
  - The page action's refusal is a pickup-feed toast, and that feed is hidden throughout battle
    (`Ui.TickPickups`: "covered too in battle"). Triangle › Abilities cannot open in battle either.
  - So the player's one in-battle route is Esc › Mods › Learn again. The self-test now unlearns again in the field.
    In battle it presses Learn again, checks that the note says "not in battle" and the bit did not move, and shoots
    that.
  - It also still sends a direct unlearn and checks the game thread answers "not in battle".
  - `4a7578ee7` also adds the refused-row still (01) and logs the cost windows.

No product change was needed for D. The refusal reaches the player wherever they can act.

## The rules, checked against upstream/ffx-rust
- **Only the learned bit, the node stays.**
  - `set_save_command` flips one bit of ply_save +0x3e (6 × u16).
  - The grid node's activation is not touched.
  - Tests: `unlearn_writes_only_the_one_bit_and_keeps_it` and `command_bit_matches_the_games_own_get_and_set`.
- **Re-grant sources.**
  - MsSetSaveParam ORs g_BtlAbilityMap +0x10 back in on load, grid and equip. `observe()` clears it again at the next
    frame boundary outside battle.
  - Live run: "re-grant seen True", then learned=false.
  - Battle-time learning (Lancet, Overdrive modes, Mix, aeon `tk.rs`) is cleared after the battle, because the gate
    holds in battle.
  - Opcode 0x01fd only forgets.
  - Tests: `the_game_regrants_a_grid_taught_bit_and_the_curator_clears_it_again` and
    `reapply_holds_what_the_rules_now_refuse`.
- **Refusals.**
  - The gate refuses: battle or a pending battle, the sphere grid open, the save screen or a save being
    written, a room change, any game menu except the Abilities list waiting for input, and cutscenes or a locked menu.
  - `unlearn_refusal` refuses: not on the Abilities page (fixed commands), Overdrives, Kimahri's starting Rages,
    abilities a character starts with (ply_save +0x3e start data; refused when it cannot be read), and the last learned
    ability in its tab.
  - Each has a native test (`gate_allows_free_field_and_the_abilities_list_only`, `unlearn_refuses_*`).
  - Live: the last-in-tab refusal shows on Yuna's Extract Ability (still 01). The other refusals are covered by the
    native tests only.
- **Weapon and armour auto-abilities.** They are ply_save +0x4a bits. The kept set and the edits only touch +0x3e, so
  they are not affected.
- **Cheats off or mod off.** Before A, the game kept editing; that is fixed. `RunPageAction` and `SetAbility` check
  `CheatGate` first. With no curator mod, `KEPT_ANY` is false, so `observe()` returns after one atomic load.
- **Thread safety.**
  - The kept set is a `Mutex` plus the `KEPT_ANY` atomic (Release/Acquire).
  - Edits come in as tickets and are applied on the game thread at the frame boundary (`run_frame_jobs`).
  - C# only reads results.

## Checks
- `tools/native.sh clippy`: clean (0 warnings).
- `tools/native.sh test linux`: 942 passed, 0 failed, 4 ignored.
- `tools/native.sh build linux` and `install-unity linux`: OK. The plugin was built at `4a7578ee7`; no native change
  after that.
- `tools/unity.sh check`: FFXU compile ok at `491f67c31`.
- `tools/unity.sh test EditMode "Abilities|SaveEditor|Modding|BattleWinGate|SmartAutobattle|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  342/342 passed.
- Live `--selftest-ability-curator --devsave=108 --mods`, four runs on the `491f67c31` player, all PASS, log-scan 0
  errors:
  - x-left 1280×720 at 100%;
  - x-left 1440×1080 (4:3) at 100%;
  - x-boss at 85%;
  - x-boss at 150%.
- Every run logs:
  - the refused row: "Unlearn Extract Ability: the last learned ability in its tab";
  - unlearn rows 12→11;
  - re-grant seen, then learned=false after save and load;
  - the Esc › Mods list, the cheats-off lock and Learn again;
  - "battle ready: panel=True depth=0";
  - the in-battle Esc › Mods note "Ability Curator: not in battle";
  - the direct apply answering `{"error":"not in battle"}`.
- The first round of runs on `4a7578ee7` also passed in all four setups. Its still 10 had no visible refusal, which led
  to D.
- **Cost.**
  - Page open: 0 B per frame. This is fix C, pinned by the EditMode test.
  - Page closed: `SyncAction` is not called.
  - The live windows use `AllocCounter`, which counts the whole Mono process (Boehm), so they measure every system
    running, not the page:
    - x-left: page open 173 B/frame, field 728;
    - x-boss: page open about 375, field about 165.
    - The open/closed order flips between boxes, so this is background noise, not page cost.
  - Mod off: native `observe()` is one atomic load. `SyncKeep` returns at its first null check. `SyncAction` hides the
    button and returns when no action is registered. Nothing per frame allocates.
- Sweep `tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, worst mean RGB 9.18/255 (saves 7, 15, 27).

## Follow-ups
- A cheat refusal in battle is said only on the Esc › Mods note, because the pickup feed is hidden in battle. That is
  fine for this mod. Any future cheat that can be triggered in battle without the Esc menu would refuse silently. Mod
  toasts could get a battle-safe spot (the battle help line, or the feed above the command panel).
- The UI confirm/cancel rule (a second press confirms; moving the cursor or 2 s cancels) is proved by EditMode
  (`ThePageShowsTheActionGreysARefusalAndNeedsASecondPressToRun`) and by still 04. The live run does not move the
  cursor between presses.
- The live cost lines are process-wide. A per-system GC counter would give a real live number.

## Stills to look at
`.scratch/ability-unlearn/stills-review/{100,43,85,150}/` (100 and 43 from x-left, 85 and 150 from x-boss). The lane's
own stills stay in `.scratch/ability-unlearn/stills/`.

- `01-page-refused`: Yuna, Skill tab, Extract Ability. The button "Unlearn Extract Ability" is greyed, and the hint
  bottom left reads "Unlearn Extract Ability: the last learned ability in its tab". This is the refused-row still the
  lane lacked; check it at 43 (4:3) and 150.
- `02` and `03`: Tidus, Delay Attack. The action is offered, in Remastered and Classic.
- `04-page-confirm`: the red "Confirm: Unlearn Delay Attack?" button, with the hint "Z again (or click) to unlearn…;
  Back keeps it". At 150 the button must not clip.
- `05-page-after-unlearn`: Delay Attack is gone from the list, and the hint is back to the key line.
- `06`, `07` and `08`: Esc › Mods, Tidus's section lists Delay Attack, in both looks. With cheats off the section is
  locked and collapsed.
- `09-mods-learned-again`: the row has gone after Learn again.
- `10-battle-refused`: in battle, Esc › Mods. The location line says "Battle · …", the Learn again row is still
  listed, and the note reads "Ability Curator: not in battle". There is no battle-entry shatter behind it.
