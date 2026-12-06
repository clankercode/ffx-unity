review enemy-editor: land with follow-ups
f041d4b9

# Review of lane B134 `enemy-editor` (Opus, effort high)

Reviewed the branch at ca136df7 (code bc94c446, merged 663e5405), merged `ffxu-dev` (6b2a27c8, then 457e6a64; clean)
and fixed four bugs, one commit each.

## Findings and fixes

1. **Live Lua budget switched off by `ffxu.data.monster` (high, fixed bf5caaf8).** `ModHost.ReadOnly` began and ended
   the mod's budget around its call. Before API 3 only host code called it, but `ffxu.data.monster` calls it five times
   from inside a running mod call: the step count restarted and the budget was off for the rest of the call, so
   `ffxu.data.monster(1); while true do end` froze the game. `ReadOnly` now leaves a running budget alone. The read is
   also charged 4096 steps (it parses the monster file and kernel tables natively) instead of 64. New EditMode test
   `Api3MonsterReadsAreChargedToTheBudget`: a loop of reads and a loop after one read are both stopped.
2. **Torn reads of editor saves (medium, fixed e00d9665).** Saves were `fs::write` in place (truncate, then write) on
   the main thread, while the game's file thread can open or size the same file through the live overlay at any moment.
   A battle load during a save could read an empty or half-written file, or a size from one version and bytes from
   another. Saves now write `<file>.ffxu-tmp` and rename it over the target (an open handle keeps the old file).
3. **Symbolic links in file mods (medium, fixed b09c503e).** ffx-host's `FileIndex` walk follows links. A file mod could
   serve any readable file as a game file, and a link loop recursed until the stack overflowed at boot. A mod with a
   link anywhere under its files (or a linked `files/`) is skipped with a log line, and a unit test plants a loop.
   `ffxu.data.override_file` already used realpath containment (B62's `IsInsideFolder`): OK.
4. **Settings › Mods misstated file mods (low, fixed c08e49b9).** Files are mounted once at boot, but a file mod
   switched on mid-run read "On · N files" (nothing loaded until a restart), and one switched off read "Off" (its files
   stay until a restart). It now reads "On · N files next start" / "Off · N files until restart", from the ids mounted
   at boot (texts built once per page publish, not per frame).
5. **Lane evidence gap (fixed by test).** The native `enemy_editor` round-trip test returns early when `FFX_GAME_DIR` is
   unset, as it is under `tools/native.sh test`. So the report's "enemy_editor 2/2" did not exercise saves. Re-run with
   the game folder: it passes. The test now also checks that an HP edit changes exactly 2 bytes (the HP byte in the
   stats section and in its copy), keeps the size, leaves no temp file, and that saving the original value back deletes
   the mod file (in e00d9665).

Checked and fine (no change):
- **Fast path:** with no live entries, each hooked call costs one relaxed atomic load plus one chain step. No lock,
  allocation or string work. The overlay map sits behind an `RwLock` (the editor and Lua write on the main thread, the
  game's file threads read). An open with the overlay active resolves the path once under the read lock.
- **Size vs open:** both resolve the same slot (editor > last Lua owner > reverted size). A file replaced between the
  size call and the open is now always a whole file (fix 2). One that changes size between the two calls still gives
  a mismatched size (follow-up).
- **Path escape:** `safe_archive_path` and Lua's `NormalizeSafeRelative` refuse `..`, absolute paths, drive letters
  and NUL. Keys are lowercased the way the game's own paths are normalized. Lua host paths are realpath-contained. A Lua
  mod can't override another mod's files: entries are owner-tagged, an editor save outranks Lua, and a mod clears only
  its own. `override_file` is capped at 64 per mod and cleared on stop/reload (`StopApi3`).
- **Switches:** `FileModDiscovery.BuildPlan` uses B62's `ModsForRun`, so `--no-mods` wins, automated runs need
  `--mods`, and Settings › Mods off means no boot mounts. In dev builds the live overlay hook stays on (lane design,
  for the editor) even with mods off, but the overlay table is cleared at every boot, so a stale `ffxu-editor` folder
  changes nothing in a run without mods (live check below).
- **Game folder:** `ensure_editor_mod` refuses a mods folder inside the canonical game folder. Nothing writes there.
- **Restart notes:** the window says when kernel text (name/scan) and `btl.bin` need a restart. Monster and formation
  files apply at the next battle.
- **Preview:** created on Show, disposed on Close/OnDestroy/quit (RT released and destroyed, command buffer
  released, stage and pivot destroyed, pending instantiation cancelled or destroyed on completion). `Update` returns at
  once when closed.

## Checks

All checks ran on 8b94bafb (the four fixes plus `ffxu-dev` 6b2a27c8). The later `ffxu-dev` merge f041d4b9 (457e6a64)
adds only the brief `docs/lanes/briefs/B137-room-graph-3d.md`.

- **Native:** `tools/native.sh test` gives 328 passed, 0 failed, 3 ignored. The same run with
  `FFX_GAME_DIR="$(tools/find-game.sh)"` also gives 328/0/3, and this time the `enemy_editor` round-trip test really
  edits m001 and formations. Clippy (`-D warnings`) is clean.
- **Unity:** `tools/unity.sh check` says compile ok. The filtered EditMode run (ModdingTests + EnemyEditorTests) gives
  84 total, 83 passed, 0 failed, 1 skipped. The skipped test is the native round-trip, which needs `FFX_GAME_DIR`.
  Full EditMode gives 1957 total, 1949 passed, 0 failed, 8 skipped. `build linux64` (Mono) succeeded with 0 errors.
- **HP mod live on x-boss** (hidden, `FFX_NO_STEAM=1 --mute --devsave=7 --battle=3,0,0`, with an `ffxu-editor` mod
  that sets m068 HP to 7777 (original 50), written through the plug-in's own save ABI into a run-folder mods dir):
  - mods on (`--mods --mods-dir=`): "1 file mod(s) mounted at boot", enemy #20 HP 7777/7777, PASS
  - `--no-mods` (same folder): #20 at 50/50, PASS
  - automated without `--mods` (stale `ffxu-editor` folder still there): #20 at 50/50, PASS
  - each run exited 0, and log-scan found 0 exception/error lines
- **Editor self-test** (`--selftest-enemy-editor --devsave=7`, x-boss): PASS. m009 HP went 125 → 680 (Save, then
  Fight it) → 125 (Revert whole mod, then Fight it), `previewReady=True`, log-scan 0 errors. Main-thread frame work
  with the window closed: mean 6.63 ms, p95 9.82 ms (n=59, unloaded x-boss).
- **Sweep** (`tools/xleft.sh sweep 7 15 27`, x-left): 3/3 PASS, 3/3 exact map/update matches, mean RGB difference
  median 6.897 / worst 9.202 of 255 (all within 12).

## Follow-ups

1. **Size/open race:** if a file changes size between the game's size call and its open, the two disagree. This
   needs a per-path generation number, or a size taken from the same opened handle (native `file_mods.rs`).
2. **Lane tests can't see the game:** `tools/native.sh test` doesn't set `FFX_GAME_DIR`, so every game-gated
   native test (including `enemy_editor` round-trip) passes without running in lanes and releases. Set it from
   `tools/find-game.sh` when the game is present, and print a SKIP count.
3. **EditMode native round-trip is skipped** without `FFX_GAME_DIR` for the same reason (the 1 skipped in the
   filtered run).
4. **Upstream ffx-host `FileIndex` follows symlinks:** FFXU now refuses such mods before setup. The walk itself
   should use `symlink_metadata` and skip links. Write it up for upstream with the other carried-patch notes.
5. **Dev builds keep the live overlay hook with mods off** (by design for the editor). If the owner wants the
   "mods off = no hook at all" rule for dev builds too, gate it on `ModsForRun` and open the editor read-only.
