# Lane B68 `atel-view`: the Atel script viewer with live workers (editor slice 1)

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

REQUIREMENTS.md: "Full Atel/Script/Story/Plot/Enemies/etc editor". The owner's order (REQUIREMENTS, question 9): "Atel
scripts with live debugging" first, then enemies, kernel tables and text, then story views. The design's section 10.4
(`docs/superpowers/specs/2026-12-03-ffx-unity-design.md`) lists what the Atel editor grows into: workers, entry
points, disassembly with names, edit and assemble, find usages, a control-flow view, live debugging. Nothing of it
exists yet. This lane is its first slice, **read-only**: see the running room's script and where each worker is.
Editing and breakpoints are later slices.

## What is known (read it first)

- **Disassembly is done upstream.** The pinned ffx-rust's `ffx-script` crate has `Script::parse`, `Script::decode`,
  `disassemble_annotated(script, annotate)` and `assemble(original, text)` (`crates/ffx-script/src/text.rs` from line
  36, the patched copy under `.build/ffx-rust-patched/`). `ffx-cli script disasm` (`crates/ffx-cli/src/main.rs`, the
  `ScriptCommand` enum near line 803) shows how a map's `.ebp` or a monster's script is found and printed, and
  `script natives` how native function ids get names (`symbols/ffx.sym`, `ffx_script::Natives`).
- **Live worker state is already read natively.** `native/ffx-unity-core/src/atel_stall.rs` samples every worker on
  the script thread (chained on `Atel_ExecCtrlWorks`, `0x008688f0`): controller, index, address, entry, level, PC,
  the instruction at the PC, and the wait. Reuse that reader (factor it out; keep the stall check working); don't
  write a second one.
- **The map's script data FFXU already exports:** `ffxu_classic_map_game_data` (workers, entrances, camera worker;
  `native/include/ffx_unity_classic.h` near line 81) and the room graph's `ffxu_classic_all_map_exits`.
- **Pause and step at the frame boundary exist:** `ffxu_set_paused`, `ffxu_step` (`ffx_unity_core.h` near line
  155), used by F12's panel and the operations menu. Use them through `GameHost` with an owner, as the other dev
  tools do (`GameHost.HoldPause`), never a raw `SetPaused(false)`.
- **Where dev tools live:** the debug launcher on `~` (`Runtime/Debug/Launcher/`, `LauncherBuiltIns.cs` registers
  entries), the room graph (`Runtime/Debug/RoomGraph/`, its README; a good model for a large panel with search, input
  hold and a self-test), the test helper (`Runtime/Debug/TestHelper/`).

## What to build

1. **Native: two exports.**
   - `ffxu_atel_disasm(g, which, buf, cap)`: the annotated disassembly of the current room's event script (and, with
     `which`, a named map's `.ebp` or a monster's script), as JSON the view can lay out: workers (index, kind, its
     entries with their offsets), and per instruction its offset, its text and the native's name where one is known.
     Built once per script and cached; a room change drops the cache.
   - `ffxu_atel_workers(g, out)`: the live state for every worker of the running script (entry, level, PC, the
     instruction at the PC, waiting or not), from the shared reader. Cheap enough to call every frame while the view
     is open (measure it) and costs nothing while it is closed.
   Native tests: a disassembly of a known room (Besaid beach, from the test game data the other tests use) round-trips
   through `assemble` byte-exact, and the worker reader's layout matches `worker_offset`.
2. **The view, "Atel scripts" in the debug launcher.** A panel in FFXU's dev style (see the room graph):
   - left: the room's workers (index, kind, entry count; the camera worker and actors marked), live: the one whose
     PC moved this update lit, waiting ones dimmed;
   - right: the chosen worker's disassembly, entry labels, natives named, the current PC's line highlighted and
     followed (a "follow" toggle);
   - top: the room's name and script path, Pause / Step 1 / Resume (the game's frame-boundary pause, held with an
     owner while the panel holds it, released on close), a search box (text in the disassembly, a native's name);
   - keyboard, mouse and pad, the input hold the room graph uses, Esc closes.
   Both looks; the view never changes the game (the sweep stays exact).
3. **Docs.** A section in `docs/dev-tools.md`, and a README in the view's folder: what it shows, where the data
   comes from, what the next slices are (breakpoints on story progress changes, editing as a file mod per design
   10.4, find usages, a control-flow view).

## Checks

- `tools/native.sh build linux && tools/native.sh install-unity linux && tools/native.sh test && tools/native.sh
  clippy`.
- EditMode tests for the view's model (worker list from a recorded JSON, PC highlight, search, follow).
- A self-test `--selftest-atel-view --devsave=7 --assume-focus`: opens the launcher, opens the view, checks it lists
  the room's workers with a disassembly, pauses, steps 1 update and sees a PC change or a wait, resumes, closes, and
  checks control is back; a picture each step. Hidden x-boss runs (`tools/xleft.sh --host x-boss run --headless`),
  then one on x-left. Then the same on save 18 (Kilika) and in one battle (`--battle=8,0,4`), where the view shows
  the battle's scripts or says it can't yet.
- Cost: with the view closed, nothing per frame (no allocation, no native call); with it open, main-thread work per
  frame (work minus waits, mean and p95; RULES' frame-time rule).
- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.
- The sweep (`tools/xleft.sh sweep 7 15 27`) stays exact.

## Files you own

- Native: a new `native/ffx-unity-core/src/atel_view.rs` (or similar), the worker reader factored out of
  `atel_stall.rs`, the exports in `native/include/` (a new `ffx_unity_atel.h` is fine), their tests, the `Interop/`
  calls.
- A new `Runtime/Debug/AtelView/` folder, its tests, its README; one entry in `LauncherBuiltIns.cs`.
- `docs/dev-tools.md` (a new section).

Other lanes now: room-warp (B66; `Runtime/Debug/RoomGraph/`, `ffxu_request_map_jump`), live-look (B67;
`GameSettings`, every remaster feature), falling-water (R10; `Runtime/Look/FallingWater/`), lua-mods (B62, review;
`Runtime/Modding/`), battle-cameras (B52, review; `BattleHudView.cs`). If you need a hook in their files, say so
instead of editing them. B66 also edits `docs/dev-tools.md`, `native/include/ffx_unity_core.h`, `Interop/FfxGame.cs`
and `Interop/NativeMethods.cs`: add your parts in their own places, and keep both sides on a merge.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES). Developer saves only; never an owner save. Nothing of the game in the
repository: no disassembly dumps, no script bytes in tests beyond what other tests already read at run time.

## When done

Write `.scratch/atel-view/REPORT.md` in the worktree: the exports and their JSON, the round-trip result, the view's
pictures (save 7, save 18, the battle), the self-test runs, the cost numbers, the checks with their numbers, and what
the next slice needs (breakpoints: where a story progress write can be caught). Commit on `lane/atel-view`.
