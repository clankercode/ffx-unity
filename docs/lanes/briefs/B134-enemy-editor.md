# Lane B134 `enemy-editor`: file mods load in FFXU, and an Enemies editor that writes them

REQUIREMENTS: "Full Atel/Script/Story/Plot/Enemies/etc editor". The owner's order (REQUIREMENTS answer 9): Atel
scripts with live debugging first (done: B68 `atel-view`, B73 `atel-breaks`), then enemies and formations, then
kernel tables and text, then story and plot. This lane does enemies and formations, and the one piece every editor
needs first: FFXU loading file mods.

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance", "Lua first, grow the API" and "Test only what you touched".
- `REQUIREMENTS.md`, and the design's section 10.4 "Editors (R13)" in
  `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`: edits are saved as an ffx-rust **file mod** in FFXU's
  mods folder (`<data>/mods/<mod>/files/<archive path>`), never into the game folder, and the game reads them from
  the next map load or start.
- `docs/modding.md` (FFXU's Lua mods: the same `<data>/mods/` folder, `mod.toml`, Settings › Mods).
- ffx-rust (read-only, `upstream/ffx-rust/`): `crates/ffx-host/src/mods.rs` (`discover`, `select`, `FileIndex`,
  `setup`: it hooks the game's file open and size lookups so a mod's `files/` replace the archive's),
  `crates/ffx-host/src/bin/ffx-rust.rs:259` (the only caller of `mods::setup` today), and `crates/ffx-studio/`
  (FFX Studio's editor logic as JSON commands: `monsters.rs` `rows`/`names`/`record`/`save`, `battles.rs` the
  encounter editor, `game.rs` `write_mod_file`), `crates/ffx-monster/` (monster files edited in place, TOML export and
  import), `crates/ffx-kernel/` (tables, schemas), `crates/ffx-battle/` (encounter table, formations). All MIT OR
  Apache-2.0: fine to depend on.
- FFXU: `native/ffx-unity-core/src/game.rs` (the boot, `ffx_host::boot_opts` near line 886: no `mods::setup` call),
  `Runtime/Debug/Launcher/` (the `~` debug launcher, where a new window is listed), `Runtime/Debug/AtelView/` (the
  pattern for a dev window over native JSON), `Runtime/Modding/` (Lua mods, `ModRuntime`).

Write in English. One commit per step (or more).

## What to do

1. **File mods load in FFXU.** At boot, call ffx-host's mod setup with FFXU's mods folder as the root, so a mod's
   `files/` replace the game's files the same way they do in ffx-rust. One folder for both kinds of mod: a mod may
   have Lua scripts, game files, or both. Respect the same on/off switches as Lua mods (Settings › Mods, `--no-mods`,
   automated runs have mods off unless `--mods`), and log each mod and its file count. Prove it with a test mod that
   replaces one monster's HP (a developer battle, `--devsave=7 --battle=3,0,0`): the HP shown in battle changes, and
   with the mod off it does not. Note what needs a restart (files read once at boot) and what applies at the next
   map or battle load.
2. **Enemies editor window** on the `~` launcher (dev builds): the monster list (id, name, the battles it is in),
   a monster's record (stats, elements, statuses, rewards: steal, bribe, drops, AP, gil) as editable fields from the
   schema, with each field's game meaning and the original value shown beside an edited one. Save writes the file
   into an editor mod (`<data>/mods/ffxu-editor/files/...`, created with a `mod.toml` on first save) through
   ffx-studio's logic or the crates directly, never into the game folder. Revert one field, one monster, or the whole
   mod. A "Fight it" button starts a developer battle with that monster (the existing `--battle=` path or the room
   warp's battle request) so an edit can be tried at once.
3. **Formations and encounters**: the battle fields of the current map (from the encounter table), their groups,
   rates and formation weights, and each formation's monsters, editable the same way (ffx-studio's `battles.rs`).
4. **Lua API**: what a content pack needs to do the same from a hot-reloadable script (read a monster record, register
   a file override), within the existing sandbox rules; grow the API only as far as this needs.
5. **The model preview** (design 10.4 "with the model preview"): the monster's model turning in a small view beside
   the record, if it fits in the lane; otherwise list it as the next step in the report.

## Checks

- Native: `cargo test` for what you add (the mod root, the switches); `tools/native.sh` builds; clippy clean.
- `tools/unity.sh check`; `tools/unity.sh test EditMode '<your filter>'` (the editor's model: list, record, edit,
  save, revert, the mods-off rule). If you change the boot or shared mod code, run the full EditMode suite once.
- Live (x-boss hidden or x-left): the HP mod test in step 1, on and off; an edit made in the window, saved, then a
  "Fight it" battle shows it; the mod deleted and the game back to the original values.
- Mods off: the sweep `tools/xleft.sh sweep 7 15 27` stays exact, and release checks pass (automated runs load none).
- Cost: with no mods, boot time and frame work unchanged; the window closed costs nothing per frame.

## When done

Write `.scratch/enemy-editor/REPORT.md` in the worktree, first line `ready <sha>`: how file mods load (and which
switches), the window (pictures of the list, a record and a formation, in `.scratch/enemy-editor/`), the live tests,
the Lua API added, what needs a restart, and the next editor steps. Commit it with `git add -f` as the last commit,
clean your run folders on both boxes, and stop.
