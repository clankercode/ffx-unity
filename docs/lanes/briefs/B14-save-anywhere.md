# Lane B14 `save-anywhere`: save at any free moment, in a book of its own

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`, sections 2a, 4.3 ("Two save books") and 8;
- ffx-rust's `docs/formats/save.md`, all of it: the 0x6900 file, the header `MenuSave_PackSave` fills, the CRC,
  the state block's `+0xb8`/`+0xba` return map and entrance, and what the game writes and when (`ffx_000` on
  map entry);
- ffx-rust's `crates/ffx-hook/src/loadsave.rs` (loading a save between frames, without the title menu),
  `crates/ffx-host/src/devsave.rs` (how `--devsave` runs `TkDebugLoadViewerSave`) and
  `crates/ffx-menu/src/save_load.rs` (`pack_save`, `write_save`);
- ffx-rust's `docs/formats/system.md` on `g_SaveData_PlayerPos` (`0x00ccb9a8`, copied each frame by
  `SaveData_Update`) and `docs/harness.md` ("Snapshots and replays": why a memory snapshot is not a save);
- in this repo:
  - `native/ffx-unity-core/src/game.rs` (`set_paused`, `enqueue_boundary_job`, `run_frame_jobs`);
  - `abi/core.rs` (`ffxu_request_devsave`);
  - `Paths.cs`, `GameHost.cs` (`ffxu_start`'s documents folder);
  - `Runtime/UI/SaveLoadView.cs`, `FlashScreens.cs` and `OpeningView.cs` (the autosave notice);
  - lane B7's `PauseView.cs` in `/data/projects/ffx-unity-wt/pc-menu` (the Esc menu, its `Home` rows, and the
    `Parameters` page's request pattern).

Write in English.

## Why

The owner, 2026-12-03:

> "save anywhere. We need to add like an option to the pause menu or something. It should work like autosave but
> let's have a different set of slots for these 'anywhere' saves, particularly because for the moment they're
> going to be dev saves. It's a convenience feature we want to make available to players but we don't want to mix
> saves so they can retain the 'pure' saves from the convenience ones."

## What exists (the lead's research, 2026-12-03)

- **Developer saves** (`--devsave=N`) are the game's own save files, inside the archive, loaded by the game's own
  `TkDebugLoadViewerSave` at the frame boundary. They restore the map and entrance, not an exact position.
- **There is no `ffxu_*` save call.** Today the game saves only through its own save screen. The files live in
  `<data>/documents/ffx_NNN`, and `ffx_000` is the game's autosave, written on every map entry.
- **The state block (`g_SaveData`) is the live game state:**
  - story, flags, party, items, gil;
  - the map and entrance to return to (`+0xb8`/`+0xba`), which map entry sets to the current ones.

  Packing it at any free moment in the field captures the present. The player's exact position is not in it.
- **A memory snapshot** (`snapshot`, 395 MB) restores everything, but is far too big and too fragile for a player
  feature. Don't use one.

## Design

1. **What a save is.** A game-format save file (0x6900 bytes, packed the way the game packs one: header, CRC,
   tail), plus a sidecar (`.json`):
   - the exact position, facing and walk-mesh triangle;
   - the map name and the place name (`AtelGetSaveDic`);
   - the play time and the party;
   - a label;
   - auto or kept;
   - a thumbnail (`.png`, a small capture of the frame before the menu opened).

   Build the file with the game's own packing. Call `MenuSave_PackSave` through a boundary job, or ffx-rust's port,
   whichever ffx-rust supports. Don't reimplement the CRC or the header by hand.
2. **When saving is allowed.** First version: wherever the game itself would let the player open the field menu.
   That means free control in the field: no event or cutscene running, no battle, no map transition, no menu
   open, no message window.
   - Find the game's own condition for that (the field menu's availability, the player's control flag) and use it.
     Don't invent one.
   - Where saving isn't allowed, the entry is shown disabled, with the reason ("Not during a cutscene").

   Saving mid-battle or mid-cutscene is out of scope: the game's save format can't hold it.
3. **Loading.** Run the same path `loadsave` uses at the frame boundary: buffer, CRC check, the manager's success
   steps, `TkMenuJumpToLoadedScene`, map jump to the saved map and entrance. Then, once the map is up and the player
   has control, place the player at the saved position and facing through the game's own setters, with the camera
   following.
   - **Verify the placement is safe:** the triangle is on the walk mesh, and no event zone fires that wouldn't
     have fired. If the exact position can't be restored safely, fall back to the entrance and say so in the
     toast.
4. **Two books, never mixed.** Design section 4.3.
   - Anywhere saves go to `<data>/anywhere/` (their own `ffx_NNN` files plus sidecars), never to `documents/`.
   - After loading an anywhere save, point the game's own save folder (`g_SaveFolder`, set by
     `SetUpDefaultSaveFolder`) at `anywhere/` for the rest of the session. The game's map-entry autosave and any
     sphere save then land in the anywhere book, and the classic book stays pure.
   - Loading a classic save, or a new game, points it back at `documents/`.
   - Show which book is active in the Esc menu, quietly (for example a small "Anywhere" tag beside the play time).
5. **Slots.**
   - Ten rotating quick slots, the oldest replaced first, plus kept saves: pin a quick save to keep it, or save
     with a name.
   - Delete with confirmation. No hard cap on kept saves.
   - Each entry shows the thumbnail, place name, play time, party and real time.
6. **The Esc menu (lane B7's `PauseView`).**
   - A **"Save here"** row on the home page saves at once and shows a toast with the thumbnail. On a slow disk,
     it's quick and never blocks a frame.
   - A **"Load"** row opens a page listing both books, anywhere saves first, each labelled. Loading asks for
     confirmation when there is unsaved progress.
   - Mouse, touch and pad on everything.
   - **Keys:** F5 saves here and F6 opens the load page, but only if the game binds neither. Check that first, as
     B7 did for Escape. Add them to `GameInput.OwnKey` with a small named hunk.
7. **The title.** If it's simple, add an entry "Continue from an anywhere save" to the title's choices (FFXU draws
   them). Otherwise leave it for later and say so.
8. **Builds.** Available in development and release builds. A setting (B7's Gameplay or Interface page, a
   `UserSettings` key) hides the menu rows and keys for players who want a pure run. The default is on.

## Checks

- **Native tests** (on real game state with the game installed; synthetic without):
  - pack → file → CRC is valid;
  - the file loads through the game's own `SaveDataCheckCrc`;
  - a round trip restores the map, entrance, gil, flags and party.
- **Player runs** (`--language=en`, private Xvfb, `--data-dir` under `.scratch`):
  - from `--devsave=7`, walk a few steps, save here, quit, start again, load it: the same map and position
    (report the distance) and the same gil and party;
  - the book switch: after an anywhere load, the game's map-entry autosave writes `anywhere/ffx_000`, and
    `documents/` is byte-for-byte unchanged (hash it before and after);
  - the disabled state during a cutscene (a developer save that starts in one) and in battle.
- **EditMode tests:** the slot rotation, the sidecar format, and the enabled rules.
- **Pictures** in `.scratch/b14/`: the Esc menu with "Save here", the toast, the load page with both books.
- **Visual review:** use the `visual-review-and-fix` skill on the load page until both reviews pass.
- Linux and Windows builds. The privacy check passes. Nothing of the game in git: the test saves stay in
  `.scratch`.

## Files

- **You own:**
  - a new native ABI file (`abi/saves.rs`) and its header block;
  - `Runtime/Saves/`;
  - the load page's view.
- **Small, named changes are allowed in:**
  - `GameInput.cs` (F5 and F6);
  - `UserSettings.cs` (your key);
  - B7's `PauseView.cs` (two home rows and the page).

  Make the PauseView change after lane B7 lands. Until then, build the native side, the model and the load page
  as a standalone view, and keep the PauseView hunk ready.
- `enqueue_boundary_job` is the PC-menu lane's seam; use it, and don't change its contract.

Commit in your worktree, `lane(save-anywhere): ...`. When a slice is green, ask the lead to land it. Report at most
400 words.
