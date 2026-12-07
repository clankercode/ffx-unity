ready acf9541e

# B138 kernel-text-editor

**Shared backend.** Native `editor_mod` is the one backend for every editor. It reads the game data and the `ffxu-editor` mod, saves atomically (an empty save reverts), and returns one record JSON. It sits behind one ABI, `ffxu_editor_call`. On the C# side, `GameEditorWindow` + `EditorRecord` + `EditorUi` are shared, and Enemies is moved onto them; its self-test passes (m009 HP 125→680→125).

**Windows (`~`).** Pictures are in `.scratch/kernel-text-editor/pics/`.
- **Kernel tables:** 30 grouped tables, search, field meanings, references by name, the original beside the edit, Save/Revert (01, 02, 07).
- **Text:** 458 documents (scene, battle, menu, macro, kernel text), 8 languages side by side. Control codes show as byte-exact tags. Search, Save/Revert (03, 04).

**Restart.** Kernel tables and menu, macro and kernel text need a restart, and both windows say so. Scene and battle lines apply at the next load.

**Live (x-left), all PASS.**
- **Edit:** Potion power 10 and Keepa's line with a marker. After a reload Keepa shows the marker (05).
- **Heal:** with `--mods` the Potion heals 500.
- **Revert Whole Mod:** removes 2 files; Keepa's line is the original (06) and the Potion heals 200.
- **Sweep 7 15 27, mods off:** 3/3 exact.

**Cost.** Closed windows do no work.
- Main-thread work with the windows closed: 1.61/p95 5.22 ms before opening, 1.24/2.98 ms after both were built and hidden. Render 1.17 ms, GPU 3.7–4.2 ms.
- Opens, cold/warm main thread: Kernel 122.6/32.5 ms, Text 110.6/35.4 ms, Enemies 254.1/77.1 ms.

**Lua API 4** (docs/modding.md, tests): `ffxu.data.kernel(table, id)` and `ffxu.data.message(document, key)`, read-only, 2048 steps each. Changes go through `override_file`.

**B134 follow-ups.** `file_mods` pins the bytes it sized, so an open after a save gets the same length (test). `native.sh test` sets FFX_GAME_DIR and prints the skip count (0).

**Checks (merged tree).**
- native 340/0/2, clippy clean;
- unity check ok;
- filtered 91/0/3;
- full EditMode 1974/0/10. The editor's game-gated tests skip there; their native twins ran with the game.

**Notes.** `--battle-ui-click-target` gets stuck at step 1 on devsave 7 even with mods off, which predates this lane, so the heal check uses `--battle-ui-walk --battle-ui-item`. Both boxes are cleaned.

**Next editor: story/plot.** Same backend and record view:
- `story.*` ops over the story progress value and flags;
- per-map event scripts using atel_view's decoder;
- jump-to-room via room-warp.

It writes developer saves, so no restart is needed.
