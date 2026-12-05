# Lane B44 `debug-launcher`: a debug launcher on `~`, and a test helper window with a Cloisters tab

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines). A Kiro job (`kiro-cli-jobs`).

## Update, 2026-12-06 02:15 (read this first)

- **An Opus lane now, not Kiro.** Same brief.
- **FFXU's keys live in one table since `0b7dd00`** (lane B54 controls-extra): `Runtime/FfxuKeys.cs`. Add the launcher
  as a **fixed** `FfxuAction` row there (`~`, `Key.Backquote`, shown greyed on Settings › Controls like F12), withheld
  from the game, instead of a raw `GameInput.OwnKey` entry. Add `Key.Backquote` to `FfxuKeys.Reserved` so no rebind
  can take it. Check the game's default key table first (DIK 0x29). `GameInput.cs` itself should need no edit.
- **Sphere grid's tutorial skip** (Kiro B32, under review) edits `CutsceneSkip.cs`; you only read cloister code, so
  there is no overlap. Don't edit `CutsceneSkip.cs`.
- Other lanes now: battle-cameras (B52, Opus; `OptionsPanel` Battle row, native battle camera reads), flora (R9),
  intro-fire (B59), blob-shadows and map-chests (under review), sphere-grid (under review).

## Why

The owner, 2026-12-05 evening:
- "new feature: debug launcher menu (`~`). kind of like a start menu for debug features."
- "new feature: test reply/helper window, has an option in the debug launcher. when you choose this, it should open a
  UI window with tabs for a bunch of different tests. the first one should be 'Cloisters' that then lets you pick
  from any of the cloisters and: warp to it; warp + skip (no destruction sphere); warp + skip (with destruction
  sphere); maybe in the future we add more tests or something."

## What FFXU has now (read it first)

- **Debug screens, each on its own key:** F12's developer panel (`DeveloperPage.cs`, dev builds only:
  `BuildFlavor.IsDev`), the operations menu (`\` twice, `Runtime/Operations/`, rows added with `OperationRows`),
  F9's frame times, `-` the FPS HUD, M the room map. `docs/dev-tools.md` lists them.
- **Own keys:** `GameInput.OwnKey` lists the keys the game never gets. `` ` `` / `~` is DIK 0x29 (`ScanCode.cs`);
  check the game's default key table before taking it.
- **The cloister skip** (lane B33, landed e130387; lane B38 `cloister-all`, landing soon): `Runtime/UI/Cloister/`.
  `CloisterView` offers the skip on entering an unfinished cloister; the skip's steps and the six cloisters' rooms,
  chests and bits are in that folder. B38's self-test (`CloisterSelfTest.cs`) reaches each cloister by loading a
  developer save and walking (`--cloister-walk=MAP,...`), and can capture a save pack inside the room
  (`--cloister-savepack`). Read B38's `WASM-DIFFS.md` and its report when it lands.
- **Map jump is off:** `ffxu_request_map_jump` refuses ("nothing checks that a jump is safe from the current field,
  battle or event state"). Don't switch it on without that check.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **The launcher (`~`).** A small window, like a start menu: a list of debug features with a name and a one-line
   description each, opened and closed with `~` (and Esc, and an X at its top right). Each entry opens a feature:
   F12's panel, the operations menu, the room map, the FPS HUD, F9's frame times, and the new test helper. A feature
   adds its entry with one call (as `OperationRows` does), so later tools appear on their own. While it's open the
   game gets none of the player's keys, mouse or pad (as the operations menu). Dev builds only, as F12. Both looks;
   the same style as the operations menu.
2. **The test helper window**, opened from the launcher: tabs along the top, one per test area, each added with one
   call. The first tab is **Cloisters**:
   - the six cloisters (Besaid, Kilika, Djose, Macalania, Bevelle, Zanarkand), with each one's state from the
     game's save (finished or not, Destruction Sphere taken or not);
   - for the chosen one: **Warp to it**, **Warp + skip (no Destruction Sphere)**, **Warp + skip (with Destruction
     Sphere)**;
   - a warp lands the player inside that cloister's first room with the game in a sane state. Choose how and say why:
     load the nearest developer save and walk there (B38's walker), load a save pack the player's own game made
     earlier (cached in FFXU's data folder, never shipped), or a native jump with the safety check the native side
     asks for. Skips then run the existing skip code (the same as choosing it in the offer panel).
   - The window says what it's doing and fails loudly (a red line, and the log) when a step doesn't complete within
     its time.
3. **Docs:** `docs/dev-tools.md` gets the launcher and the helper; the operations menu's and F12's docs point to it.

## Checks

- A self-test, `--selftest-debug-launcher`: opens the launcher with `~`, opens the helper, and runs "Warp + skip
  (with Destruction Sphere)" for Besaid and one other cloister, checking the game's bits after each (as B38's
  self-test does). Stops in about 5 s when stuck (RULES).
- The 3-save sweep (7, 15, 27) stays exact at ×1 (nothing changes unless the launcher is used).
- Gates:
  - `tools/unity.sh check`;
  - `tools/unity.sh test` (EditMode, 0 failed);
  - native tests and clippy if native changed, and the plug-in's export count in the report.

## Files you own

- New: `Runtime/Debug/` (the launcher, its registry, the test helper and its Cloisters tab), the self-test.
- One `OwnKey` entry in `GameInput.cs` for `~` (nothing else there: lanes B39 and B41 work in that file).
- One entry each from F12's panel, the operations menu and the room map registering themselves with the launcher.
- `docs/dev-tools.md`.
- The cloister code (`Runtime/UI/Cloister/`) is read-only for you: call it, don't change it. If it needs a hook, ask
  the lead.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/debug-launcher/REPORT.md` in the worktree: what the launcher and the helper do, how a warp works and
why, the self-test's result, the checks with their numbers, and anything left. Commit on `lane/debug-launcher`.
