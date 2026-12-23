ready 4250c9b5a

# B601 mp-save-borrow

A guest can play on the host's save block, and nothing written meanwhile reaches the guest's saves. All five items
are done, one commit each. Notes: `docs/multiplayer-save-borrow.md`.

| Item | Commit |
|---|---|
| 1 writer guard | 6d5f26b54 |
| 2 borrow and restore | b1441a3e0 |
| 3 every exit restores | 7425d9013 |
| 4 C# calls and state | 45ef1d2d9 |
| 5 docs | 4250c9b5a |

## Exposed

Native, new in `ffx_unity_core.h`: `ffxu_save_borrow_state`, `ffxu_take_save_borrow_events`,
`ffxu_request_save_borrow`, `ffxu_save_borrow_commanded`, `ffxu_request_save_abort`, `ffxu_request_save_restore`.
`ffxu_saves_test_hook` has two more actions (4 and 5) for the tests.

C#: `FfxGame.SaveBorrowed`, `RequestSaveBorrow`, `SaveBorrowCommanded`, `RequestSaveAbort`, `RequestSaveRestore`,
`TakeSaveBorrowEvents`; types `SaveBorrowState`, `SaveSpoils`, `SaveBorrowKeep`. No Lua API and no API number.

## Tests

| Command | Result |
|---|---|
| `tools/native.sh test` (at item 3; no native change since) | exit 0, 1210 passed, 0 failed, 4 ignored (base: 1178, 4 ignored) |
| `tools/native.sh test linux --test save_borrow` | exit 0, 10 passed |
| `tools/native.sh clippy` | exit 0 |
| `tools/unity.sh check` | exit 0, compile ok |
| `tools/unity.sh test EditMode "SaveBorrowTests\|QuitCodes\|SelfTestRetapGuard\|FloatSortGuard\|AllocationWindowsRuleTests\|UiOrderTests"` | exit 0, 35 passed (4 new) |
| `tools/native.sh build linux`, `build windows` | exit 0; both export the same 358 `ffxu_` names |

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

## Not done, not verified

- No live player run, and no battle between two games.
- Nothing in C# calls the abort yet, so "mod disabled or reloaded" is tested as the abort itself.
- Two shared battles in a row without the field between them count as one borrow; only the last one's AP are paid.
- A stop that times out leaves the guard on. A killed process loses progress since the last save, as without a borrow.
- The branch is not merged with the current ffxu-dev; no test ran on the merged tree.
