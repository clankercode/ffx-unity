# Lane B47 `tutorial-text`: the battle tutorial's subtitles and help text all sit in the top left (owner's save 47)

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

The owner, 2026-12-05 evening: "in the battle tutorial with wakka and lulu; save 47, the subtltes and explainer text
all appears in top left corner of the screen."

## The owner's save and log (read-only)

- The save: the main tree's `.scratch/owner-2026-12-05/tutorial-text-47/ffx_047-battle-tutorial-text` (an FFXU save,
  26880 bytes), and the owner's `Player-owner.log` beside it (the session that showed the bug; Besaid battles
  `bsil07_50` and `bsil07_51` are in it).
- Copy the save into your lane's run folder and load it with `--loadpack=<copy>`. Never write to the original. Delete
  every copy (x-left and x-boss) when you're done.

## What FFXU does now (read it first)

- **Message windows:** `Runtime/UI/MessageView.cs`. `Render` draws each of the snapshot's `Messages` at its `m.X`,
  `m.Y`; `Anchor` (about line 257) maps them from the PS2 screen (512×448) to the view and clamps the window to 8 px
  from the edges. So a window at (0, 0), negative or unset lands in the top left. Find where `X` and `Y` come from
  (the snapshot's message capture: `native/ffx-unity-core/`, `Interop/`, and ffx-rust's under `upstream/`, read-only)
  and what they hold for these windows.
- **Lane B29 `message-text`** (landed f5616b7; `.scratch/landed/` and its brief) added the game's own open/close
  frames per window (`FfxGame.MessageWindows.cs`, `ffxu_message_windows`); those frames may carry the game's real
  position for windows whose `X`/`Y` don't.
- **Battle text:** the battle HUD and menus are FFXU's own (`Runtime/UI/Battle*`, `UI/Battle/`). The tutorial's
  explainer boxes may be battle help windows rather than field message windows: find which the game uses.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Reproduce.** Load the save on x-left (windowed) and get to the tutorial's text. Pictures of each window that
   lands wrong. Log, per window: its id, mode, flags, `X`/`Y` as captured, and what the game's frame for it says.
2. **Find the cause.** Why these windows' positions read as top left: unset in the capture for battle windows, a
   different coordinate base (screen centre, the battle's own layout, a window's anchor flag), or a window kind the
   capture doesn't know. Say where the game keeps the real position (ffx-rust, read-only).
3. **Fix.** Place them where the game does (the PS2 layout scaled as other windows are), in both looks. Field
   messages, the title and chest windows must not move. An EditMode test for the placement rule.
4. **Check.** Pictures before and after of each window from step 1, and a field scene with subtitles (developer save
   7 or the owner's save 44's cutscene) unchanged.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1.
- `--selftest-message-fade` (docs/dev-tools.md) still passes.
- Gates: `tools/unity.sh check`; `tools/unity.sh test` (EditMode, 0 failed); native tests and clippy if native
  changed, and the plug-in's export count in the report.

## Files you own

- `Runtime/UI/MessageView.cs`'s placement (`Anchor`, `Place`, how `X`/`Y` are chosen) and the message capture's
  position fields (native and interop), and their tests.
- Other lanes now: always-1x (`Runtime/Effects/EffectDrawView*`, `AlwaysAtOne.cs`), third-person-view
  (`Runtime/Cameras/`), resume-control (`MovieView.cs`, the load path), sword-tassels (`StateView3D.cs`,
  `ClothView.cs`), foliage, upscalers, the shadows review, first-person-turn review (`GameInput.cs`, heading seam),
  the Kiro sphere-grid job (`sphere_grid.rs`). Don't edit their files.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/tutorial-text/REPORT.md` in the worktree: which windows, the cause, the fix, the pictures (paths), the
checks with their numbers, and anything left. Commit on `lane/tutorial-text`.
