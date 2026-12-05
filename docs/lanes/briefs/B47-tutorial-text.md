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
5. **Al Bhed letters coloured as the game does** (added 2026-12-05 20:43; the owner: "text coloration for al bhed
   translated/untranslated, like in the base game"). In an Al Bhed window (`+0x10` 0x4000) the game colours each
   letter by `TOConvAlbhedWord`'s result: 1 translated to Al Bhed, 2 a letter the player knows, left in the player's
   language (ffx-rust `docs/formats/system.md`, `TOConvAlbhedWord`). FFXU's `albhed_text`
   (`native/ffx-unity-core/src/message_text.rs` about line 171) throws that result away, so every letter is drawn
   in the window's one colour.
   - Find the game's colours: where its draw path (`TODrawAMES_EVJIMAKU_ALBHED`, the message draw for windows with
     0x4000; `upstream/ffx-rust/crates/ffx-system/src/tolib.rs`, read-only) picks a colour from that result.
   - Carry it through: mark the known letters in the converted text (a colour run in the markup `MessageView`
     already parses, e.g. the game's own colour code), so `MessageView` draws them in the game's colour, in both
     looks, in messages, subtitles and battle lines.
   - Native tests: no letters known (all one colour), some known (runs), all known.
   - Live: the owner's save 32 is just before the Klikk fight (`.scratch/owner-2026-12-05/klikk/ffx_032-before-klikk`, read-only, the
     same copy rules as save 47); Rikku's Al Bhed lines after it. A picture with some letters known, if a developer
     save has primers found (say which), or a run with `0x018763e0` forced by a test flag.
   This step is separate from steps 1-4: commit it on its own.
6. **A cursor in the game's number entry** (added 2026-12-05 21:23; the owner, save 58: "when lending o'aka money,
   there is no indication of where the cursor is so it's hard to input. works okay otherwise though"). The window reads
   "Lend 0001500 gil to O'aka." with "↑↓←→: Select amount"; Left/Right pick a digit and Up/Down change it, but FFXU's
   message window draws the digits as plain text, with nothing marking the selected digit.
   - The owner's save: `.scratch/owner-2026-12-05/oaka-58/ffx_058-oaka-lend` (Kilika, `slik`; the same copy rules as
     save 47), their `Player-owner.log` and their picture `owner-shot.png` beside it.
   - Find where the game keeps the selected digit and how it marks it (ffx-rust, read-only: the number-entry window
     the event script opens, its cursor and draw; `docs/formats/`). Read it live (the snapshot's message window or a
     native read, with a native test).
   - Draw the selected digit the game's way in FFXU's style, in both looks: for example a highlight box behind it or
     the digit in the accent colour, with small ▲▼ marks above and below. It moves when Left/Right move it.
   - The other number entries (O'aka's later loans and any other shop or event that asks for an amount) use the same
     path; say which you found.
   - Quick check only (the owner: "for small tasks like this, quick verification is enough"): an EditMode test for
     the digit mark, and one live picture on save 58 with the cursor on two different digits. Commit it on its own.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1.
- `--selftest-message-fade` (docs/dev-tools.md) still passes.
- Gates: `tools/unity.sh check`; `tools/unity.sh test` (EditMode, 0 failed); native tests and clippy if native
  changed, and the plug-in's export count in the report.

## Files you own

- `Runtime/UI/MessageView.cs`'s placement (`Anchor`, `Place`, how `X`/`Y` are chosen) and its Al Bhed colour runs;
  `albhed_text` in `native/ffx-unity-core/src/message_text.rs`; the message capture's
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
