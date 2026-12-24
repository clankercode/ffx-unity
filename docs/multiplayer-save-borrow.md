# The guest's save during a shared battle

Lane B601 (`mp-save-borrow`). In a shared battle a guest plays on the host's save block: 0x68C0 bytes at
`g_SaveData` (`0x0112ca90`). Any save written meanwhile would put the host's progress over the guest's own game.
`native/ffx-unity-core/src/save_borrow.rs` makes that impossible in native code. A Lua error, a mod reload or a
fault in C# cannot lift the guard, and the guest's block comes back even when nobody asks for it.

There is no Lua API here. A later lane (`mp-battle-api`) exposes it.

## The calls

| Native (`ffxu_`) | C# (`FfxGame`) | What it does |
|---|---|---|
| `request_save_borrow(block, len, keep)` | `RequestSaveBorrow` | Keeps the player's block natively, writes the host's over it, sets the guard |
| `save_borrow_commanded(mask)` | `SaveBorrowCommanded` | Which characters this player commands (bit 0 Tidus to bit 6 Rikku). Calls add up. Queued behind the borrow, so it may follow it at once |
| `request_save_abort()` | `RequestSaveAbort` | The player's block back, no spoils. After the battle's end it changes nothing: the block goes back by itself, with what was won |
| `request_save_restore(gil, items, count, ap)` | `RequestSaveRestore` | The player's block back, with these spoils in place of the measured ones |
| `save_borrow_state()` | `SaveBorrowed` | 1 while the block is borrowed |
| `take_save_borrow_events(text, cap)` | `TakeSaveBorrowEvents` | What happened, as JSON; `SaveBorrowState` reads it |

A request runs in a boundary job on the game's main thread. Its outcome is in `ffxu_request_results`
(`save borrow: ...`, `err save borrow refused: ...`).

A borrow is refused while a battle runs or is about to, a map change is queued, a menu, the results or the save
screen is open, a save or a load is pending, the player's own autosave still waits to be written (`gNeedAutoSave`), or
no game is loaded. It is also refused until the last shared battle's
block has gone back. A second borrow before the battle starts is allowed. It keeps the first one's facts: the
player's own block, the room it was taken in and the characters commanded so far. If the player has gone to
another room since, the place in it is kept too, because the host's new block overwrites it. A borrow that was refused
at its boundary, or that failed there, sends a `not_borrowed` event with the reason (`SaveBorrowState.NotBorrowed`). So
every borrow that was queued gets one answer, `borrowed` or `not_borrowed`, in the order they were asked for.

**Wait for the borrow before asking for the battle.** The game's thread serves requests of other kinds before the boundary
jobs, so a battle or a battle party (`ffxu_set_battle_party`) asked for right after a borrow can be served first. Wait
until `ffxu_save_borrow_state` is 1. A battle of another game (`ffxu_battle_sync_drive_start`) is refused natively
without a borrow (`FFXU_BATTLE_REFUSED_NOT_BORROWED`), whoever asks.

## What is kept from whom

| Bytes in the block | From |
|---|---|
| `0x3D0C..0x3D10` config word, all but bits 14-15 | the guest (`keep` 1) |
| the same word's bits 14-15, the sphere grid's kind | the host: they belong to the grid in the block |
| `0x634C..0x64B4` names, 18 of 20 bytes | the guest (`keep` 2) |
| everything else | the host |

`eiAbmParaGet` (`0x00a54860`) then rebuilds the sphere grid's totals. It writes into the block, so the block is
written again after it. A restore does the same.

## The guard

While the block is borrowed these are refused. Each is logged once per battle
(`ffx save-borrow: refused <writer>`) and reported once as a `refused` event with the text for the player.

| Writer | What a refusal does |
|---|---|
| FFXU's pack: Save anywhere, quick save, save screen, export, autosave copies | `ffxu_request_save_pack` answers 0, `ffxu_last_error` says why |
| `gNeedAutoSave` `0x023cbebc` | cleared every update |
| `AutoSave_DebugSave` `0x00647e10` | returns -1 (not written) |
| `SaveDataPreDebugSave` `0x006484d0` | copies nothing |
| the autosave's file, `0x006f0510` | returns 1 (its caller reads 0 as written) |
| the save menu's slot, `0x006f0860` | the menu closes, as Cancel does |
| `debugSave` `0x00646df0` | returns -1 |

The game packs a save and writes its file at different moments. A pack taken while the block was borrowed stays
refused after the restore too, until the game packs the player's own block again.

## Edits refused while borrowed

FFXU's own edits of the live block would change the host's game in this battle and be gone with the restore. While
the block is borrowed they answer "Not during a shared multiplayer battle." and write nothing: the save editor, the
grants (AP, items, primers, airship places, blitzball goals), the ability curator (its repeat too), renaming a
character, the soundtrack switch, a cloister skip, the Esc menu's Change parameters (every item, every ability, the
most gil), the battle party (`ffxu_set_battle_party`) and the self-checks' own edits. A cloister skip that is running
stops. The rows of Change parameters are grey (`ffxu_parameters_enabled` is 0). A request made before the borrow is
refused when it is served. The boosters and the battle party also send a `refused` event, once per battle.

The name entry screen is the game's own and is left alone: a refusal there would leave the player stuck in it. The
developer console's memory write (`ffxu_eval_write`) is not refused either.

**A new export or job that writes the live block** needs a gate, and a line in `WRITERS` in `tests/save_borrow.rs`.
`every_writer_is_refused_while_borrowed` calls each of them during a borrow and compares the whole block after each. A
new `game::Job` has to say in `Job::writes_save` whether it writes the block, or it does not compile.
The one writer nobody calls, the curator's list at every boundary, has a scene of its own:
`the_curators_list_waits_for_the_players_own_block`.

## The gear marks

FFXU keeps the player's favourite and for-sale marks in a file per save (`equip-marks/<save>.json`,
`EquipmentMarksStore`) and writes it at every change. The marks go by the gear table, which is the host's during a
borrow, and no restore gives that file back. So the store takes no change while `SaveBorrowed` is set: the results,
the shop and the Equipment page prune, move and sell no mark, the mark key and mods set none, and the remembered kinds
stay. The hold lasts 4 game updates past the restore, because a view may still show the host's gear until then. The
auto-sale watch forgets its table over a borrow and starts again from the player's own, so neither the borrow nor the
restore counts as gear arriving. Reading marks and loading another save's marks work as always. Tests:
`TheHostsGearChangesNoMarkOfThePlayers`, `TheAutoSaleWatchForgetsTheTableOverABorrow`.

`ffxu.equip_marks.set` answers `false` and "Not during a shared multiplayer battle." then.

## Loading a save while borrowed

A load from the Saves page first keeps unsaved progress as a quick save. While borrowed it does not: the guard would
refuse that save, and the load with it, and the live block is not the player's progress. The question before the load
then says that unsaved progress will be lost. Test: `ALoadWhileBorrowedKeepsNoProgressFirst`.

## Every exit

The native side restores by itself; C# need not ask.

| Exit | When | Spoils | Test in `tests/save_borrow.rs` |
|---|---|---|---|
| win | after the results screen has paid | yes (no AP if that screen never came) | `a_win_restores_after_the_results_have_paid` |
| flee | after its results screen is closed | none | `a_flee_restores` |
| game over | before the jump to the title | none | `a_game_over_restores_before_the_title` |
| abort (lost link, mod off or reloaded) before the battle's end | at once, or after the running battle and its results, or when the open menu is closed | none | `a_borrow_and_its_restore_give_the_block_back`, `an_abort_in_battle_restores_at_its_end`, `an_abort_in_the_sphere_grid_waits` |
| abort after a win | as the win | as the win | `an_abort_under_the_results_keeps_the_win` |
| a save load | before the loaded save replaces the block | none | `a_save_load_restores_first`, `a_load_from_the_sphere_grid_restores_at_once`, `a_load_before_the_results_brings_nothing`, `a_load_under_the_results_brings_nothing` |
| return to title | before the jump | none | `the_way_to_the_title_restores`, `the_title_from_the_sphere_grid_restores_at_once`, `the_title_before_the_results_leaves_no_reward` |
| developer save | that save is the player's own now | none | `a_developer_save_ends_the_borrow`, `a_developer_save_before_the_results_brings_nothing`, `a_developer_save_under_the_results_brings_nothing` |
| quit (`ffxu_stop`) | when the game's thread is gone | none | `a_stopped_game_holds_nothing` (guard), unit test (bytes) |
| a second borrow that fails (`failed`) | at once | none | unit test `a_second_borrow_that_fails_says_the_block_is_back` |
| no battle came | after 900 updates of free roam | none | unit test `a_borrow_nobody_uses_ends_by_itself` |

An abort during a battle waits: the battle's end writes the party into the live block (`MsSetSaveData`) and would
write it over the guest's. The guard stays on until then. After a battle the block goes back when no map change is
queued and the results are done. If gains are unpaid and no results screen comes, it goes back after 30 updates of
free roam, or 600 updates at most. These waits count the game's updates (30 a second at 1x). The hook that looks runs
twice in each, in the update and before the draw; the second look can give the block back but counts nothing.

What a shared battle earned lies in the game's reward record (`0x02310ea0`: who counts, AP, gil, items, gear) until
the results pay it. Every exit after a battle empties that record, or the results would pay it into the player's own
save. If the results screen is already up (a load or a developer save under it), its own rest of the gil and its gear
list are ended too. A developer save cannot reach the game's memory where it ends the borrow, so the next step of the
same frame clears the record, before any game code runs; if that battle is still on, its end clears it again. Gains in
memory when no battle was fought on the borrow are the player's own, whose results are still to come: they stay
(`a_borrow_without_a_battle_keeps_the_players_own_gains`).

An abort that comes after the battle's end (`AtelBattleEndCallback`) is not kept. The block goes back by itself then, and
what was won while the battle was shared is the guest's, whatever ends the sharing under the results. Who left before the
end gets nothing.

The block never goes back while a game menu is open. The sphere grid works on its own copy of the nodes, and
`AbmapStoreSave` (`0x00a5bb70`) writes that copy into the live block when the player leaves it. A restore under it
would put the host's nodes into the guest's own save. So any bit of `g_TkMenuMainActiveMask`, a menu asked for, or
`g_AbmapRunning` holds the restore, and the guard stays on until the menu is closed. A load, the title and a quit do
not wait, because the grid cannot run its quit handler after them. The title drops the screen. A load that is queued
under an open grid leaves it on the screen without input (the frontend closes the game's menus before it asks for a
load).

A restore writes the player's own bytes first and only then lets go of the copy and the guard. A fault before that
leaves both as they were; one after it finds the block back.

The `restored` event names the exit and counts the bytes that differ from the player's own, read back before the
spoils are paid. The tests ask for 0.

One exception to "byte for byte": if the player stands in another room than at the borrow, the event record's place
stays the live one (`0x00..0x10`, `0xC0..0xD0`, and `0xA8..0xAC` and `0xB8..0xBC` when the return point is in this
room). Otherwise the save would name a room the player is not in. The event then says `room_changed`.

## Spoils

Measured natively after a win: the block at the borrow against the block after the results.

- Gil: the gain, up to 999,999,999 in all.
- Items: the gain of each item, up to 99 of one. Each is marked as obtained.
- AP: read when the battle ends, before the results count them down, less what the counters (`0x02310f20`) held at
  the borrow, because a battle's start does not clear them. Only when the results screen came, as in the desktop mod:
  the game pays no AP without it (`a_win_without_results_brings_no_ap`). Only for characters this guest commanded who have joined
  in the guest's own save (`ply_save` flag `0x10`; `0x01` alone, in the party for now, is not enough), paid by the
  game's `MsSaveAddAP`.
- A guest who commanded nobody gets nothing.

Not taken home: dropped gear, kill and capture counts, overdrive counters, story flags, items used up.

## How to verify

```
tools/native.sh test linux --lib -- save_borrow
tools/native.sh test linux --test save_borrow -- --nocapture
tools/unity.sh test EditMode "SaveBorrowTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"
```

The native game tests need `FFX_GAME_DIR` and are skipped without it. The C# tests cover the argument checks and
`SaveBorrowState`, the gear marks and the load rule without the native library; the calls themselves are covered by
the native tests only.

In the win test the battle's end is forced and its earnings are written where the game keeps them; no monster is
fought. In the game over test the party's fall is planted the same way.

## Not covered

- A real battle against another player: no lane has joined two games yet. The host's block in the tests is made
  from the guest's own.
- A win fought to the end with real drops, and the "mod disabled or reloaded" caller: nothing in C# calls the abort
  yet.
- A crash or a kill of the process during a shared battle: nothing is written to disk, so the player's last save
  stays as it was and progress since then is lost.
- A stop that times out leaves the guard on, because the game's thread may still run.
- A shared battle that starts while the player's own last battle has not shown its results yet: that reward is cleared
  with the shared battle's.
- Two shared battles in a row without the field between them count as one borrow. Only the last one's AP are paid.
- Save files written by anything outside the game's process.
