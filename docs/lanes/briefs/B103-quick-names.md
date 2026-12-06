# Lane B103 `quick-names`: every quick save has a short name, "Q-23"

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `Runtime/Saves/SaveLibrary.cs` (`SaveEntry.sequence`, `Save`, `Edit`, `QuickLabel`, `UndoLabel`, the rotation of
  unpinned quick saves), `Runtime/UI/AnywhereLoadView.cs` (the rows' heading and subtitle, lines ~350-366), the
  quick-save toast, and the F12 panel's save list (`Runtime/Debug/StateOverlay.cs`).

Write in English. One commit per step (or more).

## The request (owner, 2026-12-06)

> "we might want a better way of referring to quicksaves, like Q-52 or something"

Quick saves live in folders named by a random id, and most share the label "Quick save". The owner needs a short
name to write in a bug report, and the lead needs it to find the save.

## What to do

1. Each quick save's short name is `Q-<sequence>` (its `sequence` field, which already counts up: the owner's
   newest is 23). Make the number never repeat: today it is the highest remaining entry plus one, so it starts
   again at 1 if every quick save is deleted or rotated out. Keep a counter beside the quick saves (a small file in
   the `anywhere/quick/` folder, written atomically) that only grows; existing saves keep their numbers.
2. Show it everywhere a quick save is named: the load list (heading `Q-23 · <label or place>`; the subtitle no
   longer needs "Quick save" when the heading has the Q number), the quick-save toast ("Quick saved: Q-24"), the
   Keep/Rename dialogs, the "Before loading" undo saves (they are quick saves too), and the F12 panel's save list.
   The numbered game saves keep "Save N".
3. Small task: quick check (RULES).

## Checks

- An EditMode test for the numbering (new saves count up; rotation and deleting every quick save never reuse a
  number; old saves without the counter file start the counter from their highest number).
- One picture of the load list and one of the toast (x-left or x-boss hidden, a developer save).
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your test classes>` (RULES: test only what you touched).

## When done

Write `.scratch/quick-names/REPORT.md` in the worktree, first line `ready <sha>`: what changed, the pictures, the
test totals. Commit it with `git add -f` as the last commit, and stop.
