# Lane B53 `name-limit`: type past the name limit, shown in red, Confirm disabled

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines). An agy lane. A small change: the owner
asks for a quick check only (an EditMode test and one live picture), no sweep, no clip, no review round beyond the
lead's usual one.

## Why

The owner, 2026-12-05 evening: "text input should let you type more than 8 chars but after 8 they go red and confirm
button disabled" (`docs/lanes/BACKLOG.md`, "Name entry: type past the limit").

## What FFXU does now (read it first)

- FFXU's own naming screen (lane name-entry, landed fed2676): `Runtime/UI/NameEntryView.cs` (`TypeGlyph` adds a
  character) and `Runtime/UI/NameEntryRules.cs` (around line 130 it stops at the game's `max_chars` and shows
  "Maximum 8 characters."). It names Tidus, the aeons and the airship password, with the keyboard, a pad or the
  mouse, in every language the game ships (full-width and Japanese tabs too).
- `--selftest-name-entry` and the airship password self-test are in `docs/dev-tools.md`.

## What to do

One commit.

1. Keep accepting characters past `max_chars` (up to a sane cap, e.g. twice the limit, so the field can't grow
   without end). Draw the characters past the limit in red, and the counter in red while over.
2. While over the limit, Confirm (the button, Enter and the pad's confirm) is disabled and greyed, with the hint
   "Maximum N characters" (the game's text if it has one, else FFXU's); Backspace brings it back under and Confirm
   comes back. The name passed to the game is never longer than `max_chars`.
3. Same rules for the aeons and the airship password (its own limit), in both looks, with the keyboard, pad and
   mouse (the on-screen grid's characters too).
4. EditMode tests for the rule (under, at, over the limit; Confirm state; what is sent to the game), and one live
   picture on x-left of a name typed past the limit (`--selftest-name-entry` with `--name-entry-value=` and
   `--name-entry-shots=`; see `Runtime/SelfTests/NameEntrySelfTest.cs`).

## Checks

- `tools/unity.sh check` and `tools/unity.sh test` (EditMode, 0 failed).
- `--selftest-name-entry` still passes.

## Files you own

`Runtime/UI/NameEntryView.cs`, `Runtime/UI/NameEntryRules.cs`, their USS block and tests. Nothing else.
Other lanes now: battle-cameras (battle UI), sensor and tutorial-text (under review), underwater, results-glass and
third-person-view (under review), the Kiro sphere-grid job (`CutsceneSkip.cs`, `SphereGridView.cs`). Don't edit
their files.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/name-limit/REPORT.md` in the worktree: the rule, the commit, the picture (path) and the checks with
their numbers. Commit on `lane/name-limit`.
