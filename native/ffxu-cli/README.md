# ffxu: first-run classic import

Build from the `native/` workspace with the pinned toolchain (`cargo build -p
ffxu-cli`). Run through the repository's resource cap on the development machine.
`--game-dir` defaults to `FFX_GAME_DIR`; use the folder containing `FFX.exe` and
`data/FFX_Data.vbf`. The command does not launch the game or Steam.

```sh
ffxu doctor --game-dir "$FFX_GAME_DIR"
ffxu import --game-dir "$FFX_GAME_DIR" --list
ffxu import --game-dir "$FFX_GAME_DIR" --cache "$FFXU_CACHE" --map bsil00 --character c001 --jobs 2
ffxu import --game-dir "$FFX_GAME_DIR" --cache "$FFXU_CACHE" --all --jobs 4
```

Use a cache outside the game and Steam libraries. It is the same directory Unity
passes to `ffxu_classic_open`. The CLI and runtime both populate `map/`, `map2d/`,
`chr/` and `chr-motions/`, and reuse GLBs with the current importer version. A
map request imports its 3D model and 2D layers when present; character requests
include a preview with motions. Full import includes addressable field and
battle maps and character models in the archive. The worker count defaults to
one and is limited to six. Progress lines report each entry's success, skip
(no drawable content), or failure; import exits nonzero if any entry failed.
A failed import does not remove successful entries. `doctor` also exits nonzero
if it cannot open the archive or the executable differs from the pinned core's
supported Steam build.

Full import duration and final cache size: **not measured**. A partial run
encountered battle-map models with no drawable mesh, which the importer
now reports as skipped. On the available Steam archive, `--list` identified 296 3D maps, 146 2D map layers, and 872 each
of characters and motion previews (2,267 MiB of source model bytes, not a
measurement of GLB disk use). A selected Besaid/Tidus import produced four GLBs
using 46 MiB on disk. Embedded textures, shaders and animations can substantially
change the size; listing needs no cache and writes no files.
