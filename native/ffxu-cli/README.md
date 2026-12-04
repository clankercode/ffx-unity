# ffxu: first-run classic import

Build from the `native/` workspace with the pinned toolchain (`cargo build -p
ffxu-cli`), after `tools/ffx-rust-source.sh --write-config` has written the
workspace's ffx-rust path (once per checkout; `tools/native.sh` and `tools/wt.sh new` do it). Run through the repository's resource cap on the development machine.
`--game-dir` defaults to `FFX_GAME_DIR`; use the folder containing `FFX.exe` and
`data/FFX_Data.vbf`. The command does not launch the game or Steam.

```sh
ffxu doctor --game-dir "$FFX_GAME_DIR" --cache "$FFXU_CACHE"
ffxu import --game-dir "$FFX_GAME_DIR" --list
ffxu import --game-dir "$FFX_GAME_DIR" --cache "$FFXU_CACHE" --map bsil00 --character c001 --jobs 2
ffxu import --game-dir "$FFX_GAME_DIR" --cache "$FFXU_CACHE" --all --jobs 4
```

Use a cache outside the game and Steam libraries. It is the same directory Unity
passes to `ffxu_classic_open`. The CLI and runtime both populate `map/`, `map2d/`,
`chr/` and `chr-motions/`, and reuse GLBs with the current importer version. A
map request imports its 3D model and 2D layers when present; character requests
can include a preview with motions using `--include-motions`. By default,
`--all` omits the editor-only motion previews. Full import includes addressable field and
battle maps and character models in the archive. The worker count defaults to
one and is limited to six. Progress lines report each entry's success, skip
(no drawable content), or failure; import exits nonzero if any entry failed.
A failed import does not remove successful entries. `doctor` also exits nonzero
if it cannot open the archive or the executable differs from the pinned core's
supported Steam build. With `--cache`, it checks the nearest existing
parent filesystem without creating a directory. Allow about 128 MiB to start
on demand (the cache grows with play) or 9.7 GiB for the measured full import
with previews. Less than the startup estimate is an error; less than the full
estimate produces a warning.

`--list` counts what `--all` would import, with the same `--include-motions`
choice; it needs no cache and writes no files. On the available Steam archive
it finds 296 3D maps, 146 2D map layers and 872 characters (1,314 jobs), and
872 motion previews more with `--include-motions` (2,186 jobs).

Full import, measured (2026-12-03, release build, equivalent to `--all --include-motions --jobs 4`, 32-thread
Linux machine, cold cache): **270 s, 9.7 GiB** (10,136,432 KiB), peak memory
1.6 GB. By folder: `map/` 6.0 GiB (292 GLBs), `chr-motions/` 1.9 GiB (857),
`map2d/` 1.15 GiB (117), `chr/` 0.6 GiB (857). Embedded PNG textures are 86 % of
`map/` and 99 % of `map2d/`; each GLB embeds its own copies (the unique PNG
bytes across `map/` are 3.7 GiB of its 5.2 GiB). Models with no drawable mesh
(4 battle maps, 15 skeleton-only characters, 29 empty 2D layers) are skipped,
not failed. A Besaid map (`bsil00`, 3D and 2D) imports in 2.8 s to 24 MiB.

Stock movies are opt-in: `ffxu import --game-dir "$FFX_GAME_DIR" --cache DIR
--movie lci_us` extracts one named WebM to `DIR/movies/`. Movies are not
part of `--all`; the Unity player uses the same importer on demand.
