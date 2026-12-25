land

# Review 4: ui-api66-wire (fix round 3)

Reviewer: `claude-opus-5-6`. HEAD `681595138`, code `1f4ef2008`, compared with `3b9c0d06f`.

**0 blockers, 0 majors, 1 new minor (Q1).** P1 to P4 are closed. P5 is still open, as agreed.

**Merge `ffxu-dev` into the lane first.** It moved to `027a15dbe` at 12:38, during this review, and `git merge-tree` now exits 1.
Against `d71fcf605`, at 12:01, it exited 0. There are two conflicts, and in both each side only added lines at the same place, so
keep both sides:

| File | From `ffxu-dev` | From this lane |
|---|---|---|
| `ModHost.cs`, constructor | `_battle.Notice = BattleNotice;` | `Clipboard = ...` and `Question = ...` |
| `ModRuntime.cs`, shutdown | `PauseView.SharedBattleRuns = PauseView.LeaveSharedBattle = null;` | `_host?.Question.Dispose();` |

I did not make or test that merge. Run the compile check and the EditMode filter again after it.

## Review 3's findings

| # | Status | Evidence |
|---|---|---|
| P1 | Closed | The lane's 17 cases. 7,227 windows of mine: 11 mixes of fields with buttons, checkboxes, numbers, sliders, choices, rows, bars and text; no, short and long labels; no width, 60 and 300; five places. No field was too narrow, out of its place or over another item. Review 3's own field probes pass too |
| P1, stale width | Closed for a field that leaves its line, and for a window that gets narrower | 288 moves between line and column, 216 window widths, 24 cases of a resized window: no field out of place. **One other way to get a stale width is left: Q1** |
| P2 | Closed | The lane's 4 cases. 5,400 windows of mine with the control second, third, right-aligned or after a space: 0 past the line |
| P3 | Closed | The lane's 12 cases. 120 of mine, opened by the player, by the mod, with the window, after a resize, and twice: each looks like one that was open from the start |
| P4 | Closed | The lane's 4 cases. 270 of mine by button, slider and keys, with `ui.set`, a redraw or `disabled` during the edit: 0 past the column, and `on_change` came once, or not at all where the mod had ended the edit |
| P5 | Open, deferred | Same failures as in review 3 |

## New finding

**Q1 (minor). A field in a `line` keeps its old least width when only its section gets narrower**
(`ModWindows.Api66.cs:682`, where `minWidth` is set)

- **Reproduce:** a 520 wide window with two columns. The left section has `width = 340` and holds
  `{ "line", items = { { "text_input", "Name", id = "n", width = 260 } } }`. Then `ffxu.ui.set("w", "l", { width = 200 })`.
- **What happens:** the field stands out of its column, over the next one or past the window's edge, and stays there.
- **Cause:** the row is already at its least width, so its own width does not change and nothing measures it again.
- **When:** a mod changes a section's `width` or `grow` (by `ui.set` or a redraw), the field has a long label or a width of its
  own, and the section holds no other control. With a checkbox in the same section it came right by itself in every case.

| Section made narrower, field alone in its line | Now | Before this round |
|---|---|---|
| Field with `width = 260`: out of its column | 27 of 28 | 0 of 28 |
| Same: least of it that a press still reaches | 28% | 100% |
| Field with a 30-letter label | 18 of 28 out of its column | 12 of 28 squeezed under 40 wide |
| Same, 520 wide window: a press cannot reach it at all | 2 of 29 | 3 of 29 |

**Why minor:** it needs a mod that narrows a section while the window is open, a press still reached part of the field in all but
4 of the 78 windows I measured, and no mod in the repo uses API 66 yet. For a field with its own width it is new in this round. Over all my changes in place, 153 of about
2,000 windows had something out of place, against 303 before.

**Fix that worked in my copy:** one line in `Make66`, case `Line`: `FitsAgain(v, line);`. With it, every case where a section's width or `grow`
changes had 0 bad, and all 310 `Api66` tests passed. It can go in with the merge or later.

**Not counted:** a control moved from a column into a line can keep its label a little wide (64 units, not 52). A field given a new
width by `ui.set` can keep a wider empty row around it. Nothing is out of place in either, and the old code differed more often.

## Checks

| Check | Result |
|---|---|
| `git status --short` | Clean before and after |
| Files changed since `3b9c0d06f` | Only the five expected |
| `check-privacy.py` | `privacy: clean` |
| `tools/unity.sh check` | `FFXU compile ok` |
| `check-test-filter.py --base d71fcf605` | ok, all 9 selected |
| The brief's EditMode suite | 1511 tests: 1510 passed, 0 failed, 1 skipped (needs the game's files) |
| `git merge-tree --write-tree ffxu-dev HEAD` | Exit 0 at 12:01, **exit 1 now** (see the top) |
| Red to green | True: 30 of the 37 new cases failed in the lane's red results; all 37 pass in my run |
| Review 3's probes | 10 failures, the same 10 the report lists: 6 are P5, 2 a column 19 units wide, 2 never reach their value on the real clock (the same case on a test clock passes) |
| Any window at random | 960 windows: 0 with a control out of place, 0 that flicker |
| Interface scales 0.4 to 1.62 | 1,400 windows: 0 bad |

`TasksGoWithTheirModOverAHundredReloads`, which failed once for the fix round, passed in my one run.

## Not verified

- The merge with the new `ffxu-dev`.
- Anything live: I built and ran no player. Windows, IL2CPP and the pad were not tried either.
- Presses inside a section that scrolls: there I checked places and widths only.
- Why two of my long probe runs were ended from outside after about 340 s (exit 143). I split them, and every probe then ran to its end.

## My files

The private project copy is deleted. The probes, the trial fix (`trial.diff`), logs and results are in `/tmp/r4-api66.yknfdR/`.
