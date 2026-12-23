ready e17207c1e

# B601 mp-save-borrow

A guest can play on the host's save block, and nothing written meanwhile reaches the guest's saves. All five items
are done, and review round 1 is fixed (7 findings of 7). Notes: `docs/multiplayer-save-borrow.md`. Fix notes:
`.scratch/mp-save-borrow/fix-1.txt`. Merged with ffxu-dev at 156367325 (`f78adfc7b`).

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

## Exposed

Native, new in `ffx_unity_core.h`: `ffxu_save_borrow_state`, `ffxu_take_save_borrow_events`,
`ffxu_request_save_borrow`, `ffxu_save_borrow_commanded`, `ffxu_request_save_abort`, `ffxu_request_save_restore`.
`ffxu_saves_test_hook` has two more actions (4 and 5) for the tests.

C#: `FfxGame.SaveBorrowed`, `RequestSaveBorrow`, `SaveBorrowCommanded`, `RequestSaveAbort`, `RequestSaveRestore`,
`TakeSaveBorrowEvents`; types `SaveBorrowState`, `SaveSpoils`, `SaveBorrowKeep`. No Lua API and no API number.

## Tests

All on `e17207c1e`.

| Command | Result |
|---|---|
| `tools/native.sh test` | exit 0, 1217 passed, 0 failed, 4 ignored; `save_borrow` 15 of 15 |
| `tools/native.sh clippy` | exit 0 |
| `tools/unity.sh check` | exit 0, compile ok |
| `tools/unity.sh test EditMode "SaveBorrowTests\|QuitCodes\|SelfTestRetapGuard\|FloatSortGuard\|AllocationWindowsRuleTests\|UiOrderTests"` | exit 0, 35 passed (4 new) |
| `tools/native.sh build linux`, `build windows` | exit 0; both export the same 358 `ffxu_` names |

The 1217 leave out 15 result lines that the scenes' own child processes print into the same log.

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

- No live player run, and no shared battle between two games.
- Whether the bug report's `snapshot.txt` names the host's gil and items while borrowed.
- Only the sphere grid was run with a restore waiting. The other menus were read in the research notes; for the shops
  no note says whether they keep a working copy. The restore waits under all of them.
- A cloister skip already running when the borrow starts is stopped; no test runs that.
- Nothing in C# calls the abort yet, so "mod disabled or reloaded" is tested as the abort itself.
- Two shared battles in a row without the field between them count as one borrow; only the last one's AP are paid, less any
  AP an older battle had left unpaid.
- A stop that times out leaves the guard on. A killed process loses progress since the last save, as without a borrow.
