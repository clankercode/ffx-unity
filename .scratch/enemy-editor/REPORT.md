ready 663e5405

# Lane B134 `enemy-editor`

## File mods & switches
`<data>/mods/` holds Lua mods, file mods (`files/`, `ffx_ps2/`, `ffx_data/`), or both. `FileModDiscovery.ConfigureBeforeStart` resolves enabled file/hybrid mods (Settings › Mods, `--no-mods`, `--mods`, `--mods-dir=`, automated runs off) and mounts them via `ffx_host::mods::setup` (`native/ffx-unity-core/src/file_mods.rs`), logging each mod and file count. A chained live-overlay hook on `OPEN_FILE` / `CD_FILE_SIZE_*` (atomic fast path, zero cost when empty) applies editor saves and Lua overrides without restart.

## Enemies & Formations editor (`~` › Enemies editor, dev builds)
- **Enemies** (`.scratch/enemy-editor/01-monster-record.png`, `02-monster-edited.png`): 361 monsters, battle index, turning 3D preview (`EnemyModelPreview`, disposed on close), schema fields (stats, elements, 25 statuses, steal/bribe/drops/AP/gil, text) with game meaning and original beside edited value, Save to `<data>/mods/ffxu-editor/files/...` (`mod.toml` on first save; game folder untouched), field/monster/mod revert, and **Fight it** (`RequestBattle`, guarded against battle/menu/`BattleEnd`).
- **Formations** (`03-formations.png`): 96 battle fields highlighting current map, groups (`btl.bin` rate/map/weights), formation slots/underwater/footsteps, Save/Revert, **Fight it**.
- **Restart vs next load**: `mNNN.bin` and `battle/btl/<file>/<file>.bin` apply on next battle load; boot-read `btl.bin` and kernel `monster1`–`3` text need a restart.

## Lua API v3 (`docs/modding.md`, `ModHost.Api3.cs`)
Added read-only `ffxu.data.monster(id)` and sandboxed `ffxu.data.override_file(archive_path, relative_path)` / `clear_override(archive_path)` (case-preserving in-mod path, symlink/`..`/NUL refused, 64/mod cap, cleared on reload/stop).

## Checks & cost
- Native: `tools/native.sh build linux && install-unity linux`; `cargo clippy -p ffx-unity-core --all-targets -- -D warnings` clean; `file_mods` 4/4, `enemy_editor` 2/2.
- EditMode (`8ce322e7`): full suite 1944/1952 pass, 0 fail, 8 skipped; filtered 95/97 pass, 0 fail.
- Live HP mod (`x-boss`, `a2b0c088`, `--devsave=7 --battle=3,0,0`, m068 orig 50): ON `7777`, `--no-mods` `50`, default `50`, Lua API v3 `7777` (all PASS, `log-scan` 0 errors).
- Live editor (`x-boss`, `663e5405`, `--selftest-enemy-editor --devsave=7`): PASS (`m009 HP 125 -> 680 -> 125; previewReady=True`, `04-battle-edited.png`, `log-scan` 0 errors).
- Sweep (`x-left`, `0ea0d705`, mods off): `sweep 7 15 27` 3/3 PASS (mean 9.167/6.897/6.667, exact map/update).
- Cost (`x-left --exclusive --bench=besaid --bench-seconds=5`, `0ea0d705`, mods off, closed, 1861×1024 remastered): main work 3.75/5.11/5.48 ms, render 1.16/1.52/1.69 ms, GPU 2.92/4.60/4.86 ms (mean/p95/p99; 243.7 fps); `GPU during the run: others 0.5% on average, 1.3% at most (08:24:00 gnome-shell:1.3), over 7 samples; GPU busy 48% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 31% at most`.

## Leftovers & next steps
- `.scratch/enemy-editor/`: `PROMPT.md`, `REPORT.md`, 4 PNGs (`01`–`04`). Remote run folders cleaned (`x-left`, `x-boss`).
- Next: kernel tables/text editor, then story/plot and Atel script round-trip via `ffxu-editor`.
