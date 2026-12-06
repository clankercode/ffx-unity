# Lane B138 `kernel-text-editor`: the kernel tables and text editor, on the editor mod

REQUIREMENTS: "Full Atel/Script/Story/Plot/Enemies/etc editor". The owner's order (REQUIREMENTS answer 9): Atel
scripts with live debugging (done: B68, B73), then enemies and formations (done: B134 `enemy-editor`, landed
225efd5b), then **kernel tables and text** (this lane), then story and plot.

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance", "Lua first, grow the API" and "Test only what you touched".
- `REQUIREMENTS.md`, and the design's section 10.4 "Editors (R13)" in
  `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`: "Kernel tables, text and dialogue: items, abilities,
  equipment, shops, the sphere grid's data, every message table, with the languages side by side." Edits are saved as
  a file mod in FFXU's mods folder, never into the game folder.
- B134's brief, report and review, read only: `docs/lanes/briefs/B134-enemy-editor.md`,
  `.scratch/landed/enemy-editor/REPORT.md` and `REVIEW.md` in the main tree (`/data/projects/ffx-unity`), and its
  BACKLOG entry ("Editors: enemies and formations, on file mods") with the follow-ups.
- B134's code: `native/ffx-unity-core/src/enemy_editor.rs` and `src/abi/enemy_editor.rs` (the editor backend: the
  editor mod `ffxu-editor`, atomic saves, revert), `src/file_mods.rs` (file mods at boot, live overrides),
  `Runtime/Debug/EnemyEditor/` (`EnemyEditorModel`, `EnemyEditorView`, `EnemyEditorSelfTest`, the README), and the
  Lua API v3 `ffxu.data.monster` in `Runtime/Modding/`.
- ffx-rust (read-only, `upstream/ffx-rust/`): `crates/ffx-studio/src/kernel.rs` (`schema`, `rows`, `record`, `save`,
  `Names`, the reference options), `dialogue.rs` (`list`, `get`, `save`: every message table), `lib.rs` (the table
  list with groups and titles), `crates/ffx-kernel/` (`SCHEMAS`: item, a_ability, weapon, shop_arms, buki_get,
  takara, important, command, sphere, panel, ply_rom, ply_save and the `*_txt` tables), `crates/ffx-text/`
  (charsets, languages, `MessageTable`). MIT OR Apache-2.0: fine to depend on.

Write in English. One commit per step (or more).

## What to do

1. **One editor backend, not a second copy.** Before adding tables, pull what B134 wrote for monsters that every
   editor needs (the editor mod root, `mod.toml` on first save, atomic writes, revert of a field, a record, a file
   or the whole mod, the original beside the edited value) into a shared native module, and move the Enemies editor
   onto it. Same for the C# side: one model base and one record view the Enemies editor and this one both use.
2. **Kernel tables window** on the `~` launcher (dev builds): every table `ffx_kernel::SCHEMAS` knows, grouped as
   ffx-studio groups them (items and key items, abilities and commands, equipment and shops, treasure, characters,
   the sphere grid's data). A row list with search, a record as editable fields from the schema: each field's game
   meaning, references shown by name (an item id shows the item's name; pick from the named options), the original
   beside an edited value. Save writes into the `ffxu-editor` mod through the shared backend. Say in the window and
   the report which tables apply at the next map or battle load and which need a restart (read once at boot).
3. **Text window**: every message table (`dialogue::list`: scenes, battles, menus, the `*_txt` kernel text), a
   message list with search across tables, and **the languages side by side** (the player's language editable, the
   others read-only beside it, from the same install). Edit a message's text with the game's control codes kept
   (shown as readable tags, round-tripped byte-exact when unchanged); Save into the editor mod; Revert. Prove one
   edited line shows in game (a scene or menu line on a developer save).
4. **Lua API**: what a content pack needs to do the same from a hot-reloadable script (read a kernel record and a
   message; register a file override), within the existing sandbox rules; grow the API only as far as this needs,
   and document it in `docs/modding.md`.
5. **Two B134 follow-ups every editor depends on:**
   - The size/open race: a file that changes size between the game's size call and its open gives a mismatched
     size. Fix it at the cause (a per-path generation, or the size from the opened handle), with a test.
   - `tools/native.sh test` doesn't set `FFX_GAME_DIR`, so game-gated native tests pass without running in lanes and
     releases: set it from `tools/find-game.sh` when unset, and print how many were skipped.

## Checks

- Native: `cargo test` for what you add (the shared backend, each table's round trip, a message round trip
  byte-exact when unchanged, the size race); `tools/native.sh` builds; clippy clean.
- `tools/unity.sh check`; `tools/unity.sh test EditMode 'EnemyEditor|KernelEditor|TextEditor|Modding'`; you change
  shared mod code, so run the full EditMode suite once.
- Live (x-boss hidden or x-left): an item edit (a Potion's HP restored) saved, then used in a developer battle, shows
  the new value; a message edit shows in game; Revert brings both back; the Enemies editor still saves, fights and
  reverts after the move to the shared backend (its self-test).
- Mods off: `tools/xleft.sh sweep 7 15 27` stays exact, and the release checks pass (automated runs load no mods).
- Cost: the windows closed cost nothing per frame; opening each cold and warm (main-thread work, ms).

## When done

Write `.scratch/kernel-text-editor/REPORT.md` in the worktree, first line `ready <sha>`: the shared backend, each
window (pictures of a table, a record, a message with languages side by side, in `.scratch/kernel-text-editor/`), what
needs a restart, the live tests, the Lua API added, the two follow-ups, and the next editor (story and plot). Commit
it with `git add -f` as the last commit, clean your run folders on both boxes, and stop.
