land
Reviewed at e16033b64 (Opus 5.6 xhigh independent review 1)

# Review 1: menu-instant-select

0 blockers, 0 majors, 4 minors. The player's own path (a pick on the board, a click on the first menu) is sound.
Minors 1 to 3 are all in how mod API 67 behaves while FFXU's own airship screen (Glass, the default, or Minimal) is up.
The lane listed Lua under that screen as not run live, so I ran it. Minor 1 is a one-line fix and worth doing before a
mod uses the API.

## Findings

| # | Class | Where | Finding |
|---|---|---|---|
| 1 | Minor | `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModRuntime.cs:3021-3024` | While the board closes, a call for `airship_menu` is applied to the list |
| 2 | Minor | same, `:3021-3025`; `docs/modding.md:3915-3917` | Under the board, a paused game or another capturing screen is not refused, though the docs say it is |
| 3 | Minor | `unity/FFXUnity/Assets/FFXU/Runtime/AirshipMap/AirshipMapBoardHost.cs:256-262` | Under the board, `state().first` stays the game's while `index` is ours |
| 4 | Minor | `docs/modding.md:3878-3879`; `AirshipMapBoardHost.cs:233` | Two lines of wording are wrong |

### 1. A call for the first menu goes to the closing list
`SelectGameMenu` hands every call to `board.SelectMenuRow(row, trigger)` while the flow is Board or Driving, and drops
`kind`. After Cancel on the list, the native side reads `airship_menu` a few frames before the board leaves Board.

Live, Glass, on the first frame `state().kind` was `airship_menu` (one run each):
- `select(3, {kind="airship_menu"})` gave `false the airship's list is busy`. The same call 30 frames later worked.
- `trigger(1, {kind="airship_menu"})` gave `true`, and nothing happened in the next 120 frames. No request reached the
  native side.

A mod that acts as soon as the first menu appears hits this. No wrong flight was seen: the call is only lost.

Fix: take the board branch only when `kind == GameMenuKind.AirshipList`. The capture check below it will then refuse
while the board still holds the input, which is a true reason. Add an EditMode test for this routing; it has none.

### 2. Paused or captured is accepted under the board
The board branch returns before `host.Captured || host.PcCaptured`, and nothing on that path looks at the pause.

Live, Glass, game paused: `trigger(3)` gave `true`. The native side then refused it (`the game is paused`), the board fell
back to the keys, sent five Down taps into the paused game, and gave up after 177 frames with `selectable` false
throughout. One tap got through after the pause and moved the game's hidden cursor from row 0 to row 1. The next trigger
still asked about the right row.

By reading only: the bug report box over the board (it captures and pauses) is accepted the same way from a `frame`
handler.

Fix: refuse in the board branch when the game is paused, or when anyone but the board holds the input.

### 3. `first` does not follow the board's cursor
Live, Glass, after `select(20)`: `index 20/24 first 1 visible 15`, still so 20 frames later. Entry 20 is outside entries
1 to 15. `OverlayMenu` replaces `Row` and leaves `Top` and `Visible` as the game's hidden list has them.

Fix: overlay the board's own first row and row count, or move `Top` so the row is in view, or document the two fields as
the game's own.

### 4. Wording
- `docs/modding.md:3878`: "a mod at `api = 65` or lower does not see `ffxu.game_menu`". The gate is 67, so 66 does not
  see it either.
- `AirshipMapBoardHost.cs:233`: "one walk of the cursor sounds once (B476)". Every tap there is quiet, and 0x47 is now
  recognised, so a fallback walk makes no cursor sound at all (seen live, 6 of 6 dropped).

## What I verified

**Native, against the game's own script.** I disassembled `hiku2100` and compared worker 9 with the `MENUS` table.
- State values (`v29` 0, 1, 2), cursor `v7`, last row `v16`, drawn row `v9`, scroll `v25` with 15 rows, silent flags `v33`
  and `v34`, and picked row `v36` all match.
- `v17` is stored in one place, the list's fill, which has no wait in it. So `v16 == v17` does tell the list from Input
  and Search, and a half-filled list is never seen between passes.
- The script clears its silent flag in the redraw, so `end`'s check that the script really ran is valid.
- Writes go only to the event's own block (storage 6), after the menu, row, kind, Confirm mapping and save borrow are
  checked again on the game's thread. The question has no `select`, so it cannot be moved or answered.
- A pass the script sits out is put back byte for byte (tested), and the pad words are always restored.

**Sound 0x47.** Dropped only inside a three-update quiet window that only FFXU's own quiet taps open. Live fallback walk:
6 rows, 6 sounds dropped, and the question's own sound played. Cancel (0x04) and other sounds are not matched.

**Airship wiring.**
- The clicked place maps to its row by destination id, taken from the game's list. A place not in the list is never
  selected.
- One selection per pick. A refusal walks with the keys, seen live: row 6 asked for, and the question was about row 6.
- Back during a selection answers the question No. The press that made the pick is blocked until it is let go.

**API 67.** Counting from 1, NaN, infinity, fractions, wrong types, budget charge, read-only question and the version gate
are right. The docs' example runs as a test. Under Glass, `select`, `trigger` and the refusal on the question work live.

**ABI and scope.** The header, Rust and C# agree (28-byte struct, three exports). No file under `Settings/`,
`ProjectSettings/`, `Packages/` or `upstream/` changed, and no machine path was added.

## Checks run

| Check | Result |
|---|---|
| `git status --short` | clean, before and after |
| `check-privacy.py` | clean, exit 0 |
| `tools/native.sh clippy` | exit 0 |
| `tools/native.sh test linux -p ffx-unity-core --lib -- menu_select cursor_sound game_menu` | 25 passed, 0 failed, 0 game-gated skipped |
| `check-test-filter.py` with the brief's filter | **exit 1**: it leaves out `NavMapTopMenuMouseTests` (23 tests) |
| the same with `\|NavMapTopMenuMouse` added | exit 0, all 4 changed classes |
| EditMode, the brief's filter plus `NavMapTopMenuMouse\|ModdingTests\|CursorWalk` | 940 passed, 0 failed, 1 skipped (`Api41...`, needs the game folder) |
| EditMode, neighbours (`BattleInfo\|LuaEval\|MagicUrn\|AirshipUi\|ModdingApi24\|GameInput\|CursorSound\|AirshipLook`) | 170 passed, 0 failed, 0 skipped |
| Exports of the lane's built plug-ins | Linux 366, Windows 366, identical |
| Three live Lua runs, Glass, hidden on this machine | findings 1 to 3; 0 exceptions |

**Use the widened filter when landing.** The brief's filter would skip the first menu's tests.

I did not rebuild the plug-ins. Their stamp is `4e04ffcb4` because they were built before the commit. Both contain every
message of the final `menu_select.rs` and `abi/game_menu.rs` that I searched for, and `native/` has not changed since
`d03c9d511`.

**The lane's live logs.** Glass 6 of 6 and Minimal 6 of 6 (merged), lock-step 9 of 9: 0 direction keys each, and only the
question's own sound. Lua: three 0x47 sounds, one per screen opened. There are no exceptions. The five error lines in each
completed run (four font files, one sound project) are in the log from before the lane too. The one failed
`--airship-top-mouse` run stopped on map 374 before any menu; `.scratch/airship-game-menu-mouse/REPORT.md:115` records
the same stall from an earlier lane.

## Notes, no action needed to land

- `lane/ui-api66-wire` conflicts with this lane in `ModHost.cs` (two places) and `ModManifest.cs`. Keep both sides, with
  `CurrentApi = 67`. Until it lands, a mod that says `api = 66` loads here without 66's features.
- On a fallback walk, the question's sound can come just as the last quiet window ends (update 219, window until 219 in my
  run). A slightly earlier Confirm would lose that one sound.
- `NavMapTopMenuMouseHost` stops polling when the menu closes, so an old answer can be read on the first frame back. By
  reading, a click in exactly that frame could be dropped.

## Not verified

Windows at run time; Lua under Minimal; a live click on a first-menu row away from the cursor (EditMode and the lane's Lua
run cover that selection); the bug report box case in finding 2.

My probes, traces and logs are in `.scratch/menu-instant-select/r1/` (ignored by git). The live runs also synced this
lane's player into the shared `lua-eval` run folder.
