# Enemies & Formations Editor (Debug Launcher › Enemies editor)

In-game editor for Final Fantasy X's monsters, battle formations, and encounter tables
(lane B134, design section 10.4; dev builds only via `~` › **Enemies editor**).

## What it does

- **File mods at boot:** FFXU mounts enabled file mods from `<data>/mods/` (or `--mods-dir=PATH`) through
  `ffx_host::mods::setup` before the game boots, honoring Settings › Mods, `--no-mods`, `--mods`, and the
  automated-run rule (automated runs load no mods unless `--mods` is passed). A mod folder may contain Lua scripts,
  replacement files under `files/`, or both.
- **Enemies tab:**
  - Filterable monster list (id, code `mNNN`, name, HP with original HP beside edited values, battle count).
  - Full editable monster record from the schema: **Text** (Name, Scan text), **Stats** (HP, MP, Overkill, Strength,
    Defense, Magic, Magic Defense, Agility/Luck/Evasion/Accuracy, special flags, poison %), **Elements** (Weak,
    Halved/Resist, Immune, Absorb bitmasks for Fire/Ice/Lightning/Water/Holy), **Statuses** (all 25 status resistances),
    and **Rewards** (Gil, AP, Overkill AP, drop/steal/equipment chances, drops, overkill drops, steal, bribe with item
    picker).
  - Each field shows its game meaning, the original archive value beside any edited value, and a per-field **↺** revert
    button.
  - **3D model preview:** renders the selected monster's turning 3D model (`chr/mNNN`) beside the record via a
    camera-less `CommandBuffer` and releases all GPU resources immediately on close.
  - **Battles & "Fight it":** lists every battle formation containing the monster; **Fight it** calls
    `FfxGame.RequestBattle(field, group, formation)` and closes the window so edits can be tested at once.
- **Formations & Encounters tab:**
  - Lists every battle field from `btl.bin`, highlighting the current map's battle field(s).
  - Edit encounter group settings (`rate`, `battle_map`, formation `weights` 0–15) and each formation's 8 monster slots,
    `underwater` flag, and `footsteps` bank, with **Fight it** on any formation.
- **Where edits are saved:**
  - Every save writes exclusively into `<data>/mods/ffxu-editor/files/<archive path>` (creating `mod.toml` on first
    save), never into the Steam game folder.
  - **Immediate on next battle:** monster files (`battle/mon/_mNNN/mNNN.bin`) and formation files
    (`battle/btl/<field>_<id>/<field>_<id>.bin`) apply on the next battle load via the live overlay hook.
  - **Requires restart:** files read once at boot (`battle/kernel/btl.bin`, kernel `monster1`–`3` name/scan tables)
    take effect on the next game start.
  - Revert a single field, one monster, one formation, `btl.bin`, or the whole `ffxu-editor` mod.

## Self-tests

```bash
# 1. File mod HP test (mod on vs mod off) on devsave 7 battle 3,0,0
tools/test-box.sh (not published) --host local-box run --headless --timeout 150 -- \
  --selftest-file-mod-hp --devsave=7 --battle=3,0,0 --assume-focus --mute --mods --mods-dir=<dir>

# 2. Full Enemies & Formations editor live test (list, record + 3D preview, formations shots, edit/save/Fight it, revert/Fight it)
tools/test-box.sh (not published) --host local-box run --headless --timeout 180 -- \
  --selftest-enemy-editor --devsave=7 --assume-focus --mute --enemy-editor-shots=enemy-editor
```
