ready 2eba355c2

# B601 mp-save-borrow

A guest can play on the host's save block, and nothing written meanwhile reaches the guest's saves. All five items
are done, and review rounds 1 (7 findings), 2 (5) and 3 (3) are fixed. Notes: `docs/multiplayer-save-borrow.md`.
Fix notes: `fix-1.txt`, `fix-2.txt` and `fix-3.txt` in `.scratch/mp-save-borrow/`. Merged with ffxu-dev at 34592fe48
(`d7b494771`).

| Item | Commit |
|---|---|
| 1 writer guard | 6d5f26b54 |
| 2 borrow and restore | b1441a3e0 |
| 3 every exit restores | 7425d9013 |
| 4 C# calls and state | 45ef1d2d9 |
| 5 docs | 4250c9b5a |

## Review round 1

| Finding | Fix | Commit |
|---|---|---|
| 1 blocker: an abort under the sphere grid let the host's nodes into the guest's save | a restore waits until every menu and the grid are closed | 38da1b216 |
| 2 major: a second borrow lost the first one's room and commanded mask | both are kept, and the player's place too | 94a491728 |
| 3 major: the save editor, grants and curator wrote the borrowed block | refused with a text, and six more writers like them | 1d5264070 |
| 4 minor: the player's waiting autosave was lost | the borrow is refused until it is written | e17207c1e |
| 5 minor: older unpaid AP were paid again | only the gain is paid | e17207c1e |
| 6 minor: the commanded mask sent right after the borrow was lost | queued behind the borrow | e17207c1e |
| 7 minor: the only copy was dropped before it was written | written first | e17207c1e |

`ffxu_save_borrow_commanded` now returns 1 for queued; whether it was accepted is in the request results.

## Review round 2

| Finding | Fix | Commit |
|---|---|---|
| 1 major: the guest's gear marks file was changed from the host's gear | the store takes no change while borrowed and for 4 game updates after; the auto-sale watch starts again | 1436ef119 |
| 2 minor: a restore cleared the guest's own unpaid gains | cleared only when a battle was fought on the borrow | c1efd4d08 |
| 3 minor: a failed second borrow left C# `Borrowed` true | it sends a `restored` event, exit `failed` | c1efd4d08 |
| 4 minor: a load from the Saves page could be refused | no quick save first while borrowed | 1436ef119 |
| 5 minor: AP paid on flag `0x01` alone | `0x10` (has joined) only | c1efd4d08 |

## Review round 3

| Finding | Fix | Commit |
|---|---|---|
| 1 major: the Esc menu's boosters wrote the borrowed block, and a win paid it to the guest | refused at the request and when served; the rows are grey | 13bb5c48e |
| 2 major: a load or a developer save before the results paid the shared battle's gains into the guest's save | every exit after a battle empties the reward record, and a results screen that is up pays no more | 44d0d4400 |
| 3 minor: AP paid when no results screen came | none then, as in the desktop mod | 320790ec4 |

All 363 exports, the boundary jobs and the game's job queue were gone through; `fix-3.txt` has the table of writers.
That found one more ungated writer, `ffxu_set_battle_party`, now refused with the self-checks' edits (13bb5c48e). One
scene calls every writer during a borrow and compares the whole block after each. `writers.py` beside the notes lists
exports the table does not name.

## Exposed

Native, new in `ffx_unity_core.h`: `ffxu_save_borrow_state`, `ffxu_take_save_borrow_events`,
`ffxu_request_save_borrow`, `ffxu_save_borrow_commanded`, `ffxu_request_save_abort`, `ffxu_request_save_restore`.
`ffxu_saves_test_hook` has two more actions (4 and 5) for the tests.

C#: `FfxGame.SaveBorrowed`, `RequestSaveBorrow`, `SaveBorrowCommanded`, `RequestSaveAbort`, `RequestSaveRestore`,
`TakeSaveBorrowEvents`; types `SaveBorrowState`, `SaveSpoils`, `SaveBorrowKeep`. No Lua API and no API number.

## Tests

All on `2eba355c2`, clean tree. Logs: `final3-*.log`.

| Command | Result |
|---|---|
| `tools/native.sh test` | exit 0, 1253 passed, 0 failed, 4 ignored, no game-gated skip; `save_borrow` scenes 22 of 22 |
| `tools/native.sh clippy` | exit 0, no warnings |
| `tools/unity.sh check` | exit 0, compile ok |
| `tools/unity.sh test EditMode "SaveBorrowTests\|EquipmentMarks\|AutoSale\|AutoBattleResultsSkip\|SavesMenu\|SaveRules\|QuitCodes\|SelfTestRetapGuard\|FloatSortGuard\|AllocationWindowsRuleTests\|UiOrderTests"` | exit 0, 194 of 194 (8 `SaveBorrowTests`) |
| `tools/native.sh build linux`, `install-unity linux`, `build windows` | exit 0; the Linux library exports 363 `ffxu_` names |

The 1253 leave out 32 passes that the tests' own child processes print into the same log.

## What a reviewer should know

- After a flee, or an abort during a battle, the player's block goes back when the results screen is closed. The
  guard stays on until then. The battle's own end writes into the live block, so an earlier restore would be undone.
- The win and game over scenes are staged: the win is forced and its gil, items and AP are written where the game
  keeps them; the party's fall is planted too. No monster is fought.
- The host's block in the tests is made from the guest's own, with other gil, items, names, config and marks.
- After `ffxu_stop` a test can read the guard only. The bytes are checked by a unit test on the function it calls.
- The C# calls into the library are compiled but not run by a test; EditMode covers the argument checks and the state.
- If the room changed during the borrow, the event record's place stays live, so those bytes differ from the snapshot.
- One writer beyond the brief is guarded: `debugSave` `0x00646df0`.

- `ffxu_set_battle_party` answers 0 during a borrow; the host's block brings the party with it.

## Not done, not verified

- No live player run, and no live shared battle between two games.
- The grey rows of Change parameters and the refusal's text were not seen in a player: the page says "Not available now." for any
  refused request. The native answers are tested.
- The rewards in the round 3 scenes are planted, after a normal battle that is left. The longer wait after a script
  battle was not run.
- Two writers are not refused: the game's own name entry screen (the player would be stuck in it) and the developer
  builds' `ffxu_eval_write`.
- A developer save during a battle hangs the game, with or without a borrow. Not this lane's; not fixed.
- Whether the bug report's `snapshot.txt` names the host's gil and items while borrowed.
- The gear marks and the load rule are tested with a borrowed flag the test sets. Their connection to a running game
  (`FfxGame.SaveBorrowed`) is compiled, not run.
- `ffxu.equip_marks.set` in Lua returns the name it was given even while the store refuses it. That file is outside
  this lane; the battle API lane should make it say so.
- A shared battle that starts while the player's own last battle still owes its results clears that reward too.
- Only the sphere grid was run with a restore waiting. The other menus were read in the research notes; for the shops
  no note says whether they keep a working copy. The restore waits under all of them.
- A cloister skip already running when the borrow starts is stopped; no test runs that.
- Nothing in C# calls the abort yet, so "mod disabled or reloaded" is tested as the abort itself.
- Two shared battles in a row without the field between them count as one borrow; only the last one's AP are paid, less any
  AP an older battle had left unpaid.
- A stop that times out leaves the guard on. A killed process loses progress since the last save, as without a borrow.
