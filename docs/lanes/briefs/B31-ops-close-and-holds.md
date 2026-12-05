# Lane B31 `ops-close`: an X on the operations menu, and pause holds that don't undo each other

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test box through `tools/xleft.sh`, commit messages without attribution lines).

Two small dev-tooling fixes for the owner. Do part 1, then part 2, as separate commits.

## Part 1: a close button on the operations menu

The owner, 2026-12-05: "the operations dev menu should have an X in top right to close it."

**What exists:** `Runtime/Operations/OperationsMenu.cs` builds the menu (`Build`): a `pc-shell` panel on the left with
the heading "Operations", the rows (`MenuList`), a status line and a two-line help. `Close(host)` closes it (the
double `\` tap, Esc, Backspace, pad B or Select, and the mouse's back button already do). The panel's styles come from
`Runtime/UI/Resources/pc-menu.uss`. While the menu is open it captures the input and the mouse cursor shows.

**What to do:**
1. Add an X button at the panel's top right, in line with the heading. A left click closes the menu exactly as Esc
   does: through `Close(host)`, so the input stays the menu's until the click is let go and no click reaches the game.
2. Hover gives it a clear hover look (as the PC menu's buttons have), and it has a hit area of at least 28×28 px at
   1080p. Keep it inside the panel and away from the rows.
3. Same look in both looks (the operations menu isn't themed per look). Don't change the menu's keys.

**Checks:** an EditMode test that the button exists after `Build` and that clicking it (a `ClickEvent` sent to it, or
its `clicked` handler) closes the menu. On the test box (`tools/xleft.sh`, developer save 7): the existing self-check
`--selftest-ops-cameras --devsave=7 --assume-focus` still passes, and a picture of the open menu shows the X (crop
and look at it yourself).

## Part 2: F12's pause and the room map use pause holds

From ops-cameras' review (`docs/lanes/BACKLOG.md`, "The F12 panel's 'Pause updates' and the room map can let a held
game run"). The native pause is one shared flag. `GameHost.HoldPause(owner, on)` keeps a set of owners and resumes
only when all have let go. The operations menu's Pause row (`BuiltInRows.SetPaused`) and the Free camera use it. But:

- `Runtime/Debug/StateOverlay.cs` (F12's "Pause updates" button, near line 196, and `ResumeNative`, near line 267)
  calls `game.SetPaused(...)` directly;
- `Runtime/Map/MapView.cs` (`Hold`, near line 597/603, and `OnDestroy`, near line 1090) calls `game.SetPaused(...)`
  directly.

So releasing either one unpauses the game even while the Free camera or the Pause row still holds it.

**What to do:** move both onto `GameHost.HoldPause` with their own owner objects, keeping what each does today:
- F12's button shows "Resume updates" while F12 holds; if F12's hold is released but another owner still holds,
  the status says the game is still held (by whom, if easy).
- The map's `MapPauseClaim` logic stays (the Esc menu's pause comes first); only the calls that pause and resume
  change. The map's "the game did not take the pause" warning still works (`HoldPause` returns whether the set
  changed; if you need the native result, read `game.IsPaused` after).
- Leave the self-tests' and benchmarks' direct calls (`FxSelfTest`, `MapSelfTest`, `DreamSelfTest`, `ScreenBench`)
  alone: they run alone.

**Checks:** EditMode tests with a fake owner order: Free camera holds, then F12 holds and releases, and the game is
still paused; the map pauses and closes while the Pause row holds, and the game is still paused. If `GameHost` is hard
to use in EditMode, pull the owner-set logic into a small pure class (`PauseHolds`) that `GameHost` uses, and test
that. On the test box: `--selftest-ops-cameras` still passes, and the map's self-check (`--map-shots=DIR --devsave=7`,
`Runtime/Map/MapSelfTest.cs`, which also holds the game) still passes.

## Gates before you say ready

`tools/unity.sh check`, `tools/unity.sh test` (EditMode, 0 failed). No native changes are expected; if you make
any, `tools/native.sh test` too.

## Files you own

`Runtime/Operations/OperationsMenu.cs`, `Runtime/UI/Resources/pc-menu.uss` (only a new class for the X; don't change existing
rules), `Runtime/Debug/StateOverlay.cs` (the pause button and `ResumeNative` only), `Runtime/Map/MapView.cs` (the
pause calls only), `Runtime/GameHost.cs` (`HoldPause` only), a new small file if you need one, and your tests.
Unity re-saves settings assets during checks: restore them before committing (RULES.md).

## When done

Commit on `lane/ops-close` (one commit per part), then write `.scratch/ops-close/REPORT.md` in your worktree: what you
changed (files), the checks with their numbers, the picture paths, and anything left over. Write the report last:
the lead's watcher wakes on it. The lead reviews and lands it.
