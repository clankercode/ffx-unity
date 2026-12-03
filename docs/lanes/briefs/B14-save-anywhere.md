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

**The owner's rules for the save file (2026-12-03), above everything below:**
- **Never change the game's save file.** Its format and contents are exactly what the game writes and reads.
- **Extra data lives beside it.** Use an auxiliary file next to it, or one container (a `.zip`, for example) that
  holds the untouched game file plus FFXU's own auxiliary file. FFXU controls and versions that file.
  - Choose one of the two. A sidecar next to `ffx_NNN` keeps the game file directly usable.
  - Whichever you choose, FFXU detects and loads plain game saves too: any `ffx_NNN` with no auxiliary data, and the
    player's imported Steam saves.
- **This version loads back into the same room, at its entrance.** Exact placement is not in this version: no
  position restore code. Record the position in the auxiliary file only if it's free, for later.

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
   - **Keys:** F5 is the game's own HUD toggle (the owner, 2026-12-04): never take it. Quick save goes on F6 if
     the game doesn't bind it (check first, as B7 did for Escape), otherwise on Ctrl+S. The Saves page has no key
     of its own; it opens from the Esc menu. Add the key to `GameInput.OwnKey` with a small named hunk.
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

## Addendum: the save screens become FFXU's own (the owner, 2026-12-03)

The owner, on the title's Load page and the save list:
> "add a clickable button on the 'load save' menu that lets you copy the autosave into the next available save
> slot. also, allow unlimited save slots, no need to limit it to 200. You may need some form of lazy loading ...
> saves have a screenshot in them right? we should render that in our list of saves. maybe have a thing on the side
> to show more details about the highlighted save, too."

Today the title's Load page and a save sphere's save page are the game's own Flash save screen (`saveload.swf`),
which `SaveLoadView` redraws. It lists `ffx_000`..`ffx_199` only. Replace it with FFXU's own screen, the way lane B7
replaced the Esc menu. It uses this lane's library, so there is one list for both books.

1. **One save screen, for loading and saving.** It's used for the title's Load, the Esc menu's Load and a save
   sphere's Save.
   - Loading goes through `ffxu_request_load_pack`.
   - Saving at a sphere goes through this lane's pack. Intercept the game's save menu
     (`TkMenuCtrlSaveLoad`'s open) the way B7 intercepts `escmenu`: the game's Flash save screen never opens. The
     game's own rules still decide when saving is allowed: a sphere, or the game's own prompts.
   - The game's sphere save writes the classic book (or the anywhere book after an anywhere load, as before).
2. **Unlimited slots.** No 200 limit.
   - Files beyond `ffx_199` keep the game's naming: `ffx_200`, `ffx_201`, and so on.
   - "New save" takes the next free number.
   - The real game only sees `ffx_000`..`ffx_199`. Say so in the README, and in a hint on the screen if a player
     copies saves back.
3. **Lazy list.**
   - Read only each file's 0x40-byte header (and the sidecar) for the list, on a worker thread, in pages.
   - Virtualise the rows (UI Toolkit `ListView` with fixed row height).
   - Load pictures only for visible rows.

   It must open in one frame with 1,000 saves and scroll smoothly.
4. **Pictures.**
   - The game's save files hold **no screenshot**: the 0x6900-byte file has none. The PC version shows a picture
     of the location, chosen by map (`fix_mappic`: `m%d`, ffx-rust `docs/formats/system.md`), from the game's
     files. Show that picture for every save, read at run time from the player's install, never shipped.
   - For saves FFXU makes (anywhere saves, and sphere saves through FFXU's screen), also keep a real screenshot in
     the sidecar, taken from the frame before the save screen opened, and prefer it.
5. **A details panel beside the list** for the highlighted save:
   - the larger picture;
   - the location name;
   - the party, with names, levels and HP where the state block has them reliably;
   - play time, gil and the real date and time;
   - the book (Classic or Anywhere);
   - for anywhere saves, "loads at the room's entrance" until exact placement lands.
6. **"Copy autosave to a new slot":** a clickable button (and pad action) on the Load page. It copies `ffx_000`
   byte for byte to the next free slot in the same book, with its sidecar, and shows it highlighted in the list.
   It's disabled when there's no autosave.
7. **Esc and Back** close the screen, or go back one step. They never open the Esc menu (lane B7 handles the key).
8. **Every action** (load, save, overwrite, copy, delete, pin) works with mouse, touch, keyboard and pad. Overwrite
   and delete ask for confirmation.

Checks for this addendum:
- EditMode tests: lazy paging over 1,000 synthetic saves; numbering past 199; the autosave copy (byte-identical,
  next free number, the same book).
- A player run: the title's Load, then load a save, at the right map.
- A save at a sphere through FFXU's screen, which the game's own loader then reads back.
- Pictures of the screen with 3 saves and with 1,000.
- The visual-review-and-fix skill until both reviews pass.

## Follow-up round (after B7 lands): owner bug first

**"Load requires the title screen or free control in the field", shown on the title** (the owner, 2026-12-04,
progress build 010). Their session:
1. load a save from the title;
2. play;
3. return to the title;
4. pick Load again.

The log shows title → `znkd06` → title three times.

**What they picked** (the owner, later the same day): an autosave, and slot 1 too, both refused. Another autosave
loaded fine later, and so does a developer save (`--devsave`). So cover both books in the reproduction: the
Anywhere autosave and a Classic slot, each picked from a title reached by returning from play, not only from the
first title after start-up.

**Likely cause:** `native/ffx-unity-core/src/abi/saves/load.rs` `load()` treats the title as settled only while
`g_SaveData+2` still holds the opening map (`0x15c`). After a game has been loaded or played, `g_SaveData` holds
that game's map. So a later title is never "settled", and the field check (`eligibility`) refuses it.

**What to do:**
- **Reproduce first:** a self-check that loads from the title, returns to the title, and loads again (and a third
  time).
- **The check:** accept the title whenever the title map is up and its menu is idle, without depending on what
  `g_SaveData` holds. Upstream `ffx-hook/src/loadsave.rs` has no such guard. Find the game's own signal that the
  title menu can take input: the title script's state or its ctrl work, not the save data.
- **Keep refusing:** a pending jump, and a title that is still fading in.
- **Gate:** the repeated-load self-check passes, and both books (Classic and Anywhere) load from a second title.

**Second, before anything new: a save can be left empty (data loss).** The owner's Classic autosave `ffx_000` was 0
bytes after a session of build 011 (written 04:41, the player quit at 04:49). The game writes a save by opening it
with `CREATE_ALWAYS` (ffx-rust `crates/ffx-host/src/files.rs` `Files::open`, disposition 2: truncate) and then
writing 26,880 bytes. A stop, quit or crash between the two leaves an empty file, and the slot is lost. That may
also be the owner's "autosave won't load".
- **FFXU's side:** ffx-rust is read-only, so FFXU protects the books itself:
  - before the game's save writer runs (FFXU's own save requests, and the game's autosave path: find the hook that
    sees the write begin, or watch the folder), keep the slot's last good copy (`ffx_NNN.bak`, one per slot);
  - a slot found empty or short (not `SaveLibrary.SaveSize`) at start-up or when the list is read is restored from
    its `.bak`, with a notice; if there is no backup, the list shows it as damaged rather than failing to load;
  - FFXU's own writes (`SaveNumbered`, `CopyAutosave`, promote, quick saves) write to a temporary file and rename it
    into place.
- **Upstream:** write `docs/upstream/ffx-host-atomic-save-write.md`: buffer a write-opened documents file and
  rename it into place on `CloseHandle`, so a stop between open and write never truncates a save.
- **Gate:** a self-check that stops the game between the open and the write (a test hook) leaves the previous save
  readable, and the list shows the restored slot.

## Addendum 2: a Saves menu in the Esc menu (the owner, 2026-12-04)

> "from the esc pause menu (maybe as a menu unto itself): make a quicksave, copy autosave/quicksave to slot (promote
> to normal save), view saves (loading saves enabled if in the field/overworld/etc, otherwise show load button etc
> as disabled), and any other relevant features you can think of."

Do this after the owner bug above, in the same round. Most of it reuses what this lane has already landed:
`SaveLibrary` (quick saves, `Keep`, `Delete`, `CopyAutosave`), `SaveController` and the save screen.

1. **A "Saves" row on the Esc menu's Home page**, after Resume (`PauseView.HomeRow`, `HomeLabels`). It opens the
   Saves page. It has no key of its own (F5 is the game's HUD toggle; see design item 6).
2. **The Saves page is the save screen from addendum 1**, opened from the Esc menu, with an action bar above the
   list:
   - **Quick save** (also its key from design item 6): writes a rotating quick save in the Anywhere book, shows the toast with its
     thumbnail, and never blocks a frame.
   - **Load the latest quick save.**
   - **Last saved:** a quiet line, for example "Last saved 12 min ago (quick save)". It counts game time since the
     last save of any kind: autosave, quick, sphere or kept.
3. **Per-save actions** on the highlighted save (buttons, plus pad and keys, as in addendum 1 item 8):
   - **Load:** enabled only where loading is allowed: free control in the field or on the world map, or the title.
     It uses the same check as the native `eligibility`, fixed by the owner bug above. Elsewhere it's shown disabled
     with the reason ("Not in battle", "Not during a cutscene").
   - **Keep as a save** (the owner's "promote"), for the autosave and quick saves: copy it byte for byte, with its
     sidecar and picture, to the next free numbered slot of the same book, then highlight the new row. Books never
     mix: a quick save becomes a kept Anywhere save, and the Classic autosave a Classic slot. This generalises
     `CopyAutosave`.
   - **Rename** (the sidecar's label), **Pin/Unpin** a quick save, and **Delete** with confirmation, all through
     the library's existing calls.
   - Browsing, details, keeping, renaming and deleting work everywhere the Esc menu opens, battle included. Only
     Load and Quick save depend on where the player is.
4. **Safety, other useful parts:**
   - **Undo a load:** before a load from the Esc menu, if saving is allowed and there's unsaved progress, write a
     quick save labelled "Before loading <name>" first. The confirmation then says the current progress is kept as
     a quick save, not lost.
   - **Save and quit:** the Quit page gets a "Quick save and quit" row where saving is allowed.
   - **Settings** (B7's Gameplay page): the number of rotating quick slots (default 10). The existing setting
     hides the Anywhere rows and keys for a pure run (design item 8), and it hides this page's Quick save and
     Keep rows too, but never the list or Load.
5. **Checks:**
   - EditMode: "keep as a save" for the autosave and a quick save in both books (byte-identical, next free number,
     the same book, sidecar and picture copied); the enabled rules per place (field, world map, battle, cutscene,
     title); the "before loading" quick save.
   - A player run from `--devsave=7`: Esc → Saves → Quick save → keep it as a save → load it. Then the same page
     opened in a battle (`--battle=3,0,0`): Load and Quick save are disabled with the reason, and Keep still works.
   - Pictures of the Saves page in the field and in battle, then the visual-review-and-fix skill until both
     reviews pass.

**Already built by the lead (2026-12-04), for this round to reuse:** the F12 developer panel's "Save now" and
"Copy every new autosave to a new slot" (see `Runtime/Saves/AutosaveKeeper.cs`). The Saves page's "Keep as a save"
uses the same copy.

**Game controls on the save screen** (the owner, 2026-12-04: "I would like to be able to press 'c' (confirm) to
select the create new save option"). Built by the lead in `dev-saves`: `AnywhereLoadView.Navigate` with arrows
or the pad's d-pad and stick to move, C or pad South to choose, Left and Right for the book and for Cancel and
Confirm in a confirmation, X and Esc for Back. The Saves page in addendum 2 uses the same controls.
