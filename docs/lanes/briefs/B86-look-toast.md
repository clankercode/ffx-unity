# Lane B86 `look-toast`: F7 says which look is on (small task)

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `Runtime/Look/LiveLook/LiveLook.cs` (`Set`, `Toggle`, `Changed`, `Label`, `Pinned`; the F7 handler in `Update`);
- `Runtime/UI/Ui.cs` (the save notice: `ShowSaveNotice`, `PlaceNotice`) and `Runtime/UI/PickupToasts.cs` (toasts);
- `Runtime/UI/OptionsPanel.cs` (Settings › Graphics › Look also calls `LiveLook.Toggle("Settings")`).

Write in English. One commit (or more).

## The bug (owner, 2026-12-06)

> "toggling gfx via f7 should show a message confirming the status (remastered or classic)"

- On every F7 press that switches the look, show a short message on screen: **"Remastered"** or **"Classic"** (for
  example "Look: Remastered" with "F7" as a hint), in FFXU's own notice or toast style, for about 2 seconds. A second
  press while it shows replaces it (no stack of messages).
- When the look is pinned by the command line (`--look=`), F7 changes nothing; show that instead ("Look: Classic
  (set by the command line)").
- It shows in the field, in battle, in menus, in movies and on the title, wherever F7 works, and it doesn't sit on
  the FPS counter (top left), the save notice or the battle command window. Check it at 16:9 and 4:3.
- The Settings row doesn't need the message (the row itself shows the look), unless it is simpler to show it for
  every switch; say which.
- The look switch's own cost (lane B75: the switch frame) must not grow by more than a frame's text update: no
  allocation each frame while the message is up beyond what the notice already does.

## Checks (small task: quick check only)

- `tools/unity.sh check`, `tools/unity.sh test` (an EditMode test: the text for Classic, Remastered and pinned; a
  second press replaces the first).
- One live picture of each look's message (x-left windowed or x-boss hidden), from a developer save in the field,
  and one in battle (developer save 7, `--battle=8,0,4`). No sweep, no review round, no clip.

## When done

Write `.scratch/look-toast/REPORT.md` in the worktree, first line `ready <sha>`: what changed, where the message
sits, the pictures (paths), the EditMode totals. Commit it with `git add -f` as the last commit, and stop.
