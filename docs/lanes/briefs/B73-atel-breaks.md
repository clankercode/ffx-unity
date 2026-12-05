# Lane B73 `atel-breaks`: breakpoints and story-progress watches in the Atel view (editor slice 2)

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

REQUIREMENTS.md: "Full Atel/Script/Story/Plot/Enemies/etc editor"; the owner's order (question 9): "Atel scripts with
live debugging" first. B68 (`atel-view`, landed d3470ad, owner check 67) built the read-only slice: `~` › Atel scripts
shows the running script, its workers and their PCs, with Pause / Step 1 / Resume. Live debugging needs the next step:
**stop the game where something happens**, at an instruction, or when story progress changes, and show who did it.

## What is known (read it first)

- **B68's view and native side:** `Runtime/Debug/AtelView/` (its README's "Next slices" names this one),
  `native/ffx-unity-core/src/atel_view.rs` (`ffxu_atel_disasm`, `ffxu_atel_workers`, the "ATLW" rows),
  `atel_stall.rs` (the shared frame-boundary sampler on `Shared::observers`), `native/include/ffx_unity_atel.h`,
  `Interop/FfxGame.Atel.cs`. Evidence and the review in `.scratch/landed/atel-view/` in the main tree.
- **The ported interpreter calls itself in Rust, not through the hook table.** ffx-rust runs `Script_Run`
  (`0x008641e0`) as Rust (`crates/ffx-script/src/vm/bridge/run.rs` in the patched copy under
  `.build/ffx-rust-patched/<rev>-<hash>/`), and `atel_exec_ctrl_works` calls it directly, which is why B68 found the
  old `Atel_ExecCtrlWorks` chain dead. A `table.chain` on an address inside that path will not fire; check before
  you rely on one.
- **The game has its own breakpoint table.** Opcode `0x40` (`0x0086442e`, `fn breakpoint` in `run.rs`): the
  controller's work at `+0x64` holds four entries of `0x10` bytes (`+0` >= 0 when set, `+8` the PC, `+0xe` the byte
  the `0x40` replaced, `+0xf` armed). A hit sets bit 15 of the run's result and puts the worker into single-step
  mode; the next run executes the saved byte. Using it means writing `0x40` over a script byte in game memory and
  restoring it; that is a write into the game, so it must be exact and undone.
- **Story progress** is `g_SaveData + 0x0bec` (`u16`, `0x0112_ca90 + 0x0bec`). Scripts write it through variable
  storage 0 (`ctrl + 0x2c`), opcodes `0x20`/`0x21`/`0x23`/`0x24` (`script_store_var` in `run.rs`); native functions can
  write it too.
- **Carried patches** to ffx-rust are allowed when a seam is missing (`docs/upstream/README.md`, "How carried
  patches are applied"; two exist). A small observer hook in `script_store_var` or `Script_Run`, off unless armed, is
  a reasonable patch if no other seam works. Write it up in `docs/upstream/` like the others.
- **Pause** is the frame boundary (`ffxu_set_paused`, `ffxu_step`), through `GameHost.HoldPause` with an owner, never
  a raw `SetPaused(false)`. A breakpoint that stops mid-update must either stop at the next boundary (and say the
  hit happened in the update just run) or hold the script thread safely; choose, measure, and say why.

## What to build

1. **Story-progress watch.** In the Atel view: "Break when story progress changes" (and a value field: "... becomes
   N"). On a change the game pauses at the boundary and the view shows: old and new value, the controller, worker,
   entry and PC offset that wrote it (or "a native function" with its name when the write didn't come from a store
   opcode), the update number, and the line in the disassembly selected. Off: no per-frame cost. Armed: one read a
   boundary plus whatever the store seam costs; measure it.
2. **Instruction breakpoints.** Click a line's gutter (or a key/pad button on the selected line) to set or clear a
   breakpoint; up to four per controller (the game's table) or more if you use your own seam; shown in the gutter and
   listed in a small panel. A hit pauses, selects the worker and the line, and Resume / Step 1 continue from it (the
   replaced instruction runs exactly once). Breakpoints clear on a room change and on close, and every byte written is
   restored (a test proves the script bytes are back byte-exact).
3. **A watch on any storage-0 variable** if the story-progress seam gives it for free (the address is a parameter);
   else name it as the next slice.
4. **Docs:** the view's README and `docs/dev-tools.md`: how to set each kind, what a hit shows, what stays off.

## Checks

- Native: tests for the seam (a store to the watched address is reported with its worker and PC; a store elsewhere is
  not), the breakpoint write and restore (bytes back exact after set/clear, room change and close), and that nothing
  runs when nothing is armed. `tools/native.sh build linux && tools/native.sh install-unity linux && tools/native.sh
  test && tools/native.sh clippy` (with `FFX_GAME_DIR` set; a doc-test failing on a missing `--extern` rlib is
  another lane's build on the shared cargo target: wait until no other `rustc --crate-name` runs, then re-run).
- EditMode tests for the view's breakpoint list, gutter state and hit display (synthetic data).
- A self-test `--selftest-atel-breaks --devsave=7 --assume-focus --mute`: arms a story-progress watch on a save where
  progress changes soon after load (find one among the developer saves; say which), sees the hit with a worker and
  PC, resumes; sets an instruction breakpoint on a line the room runs, sees the hit, steps once, clears it, checks the
  bytes are restored and the game plays on; a picture at each hit. Hidden x-boss runs (`tools/xleft.sh --host x-boss
  run --headless`), then once on x-left.
- Cost: nothing armed, no per-frame work (check it); armed, main-thread work minus waits (mean and p95).
- The sweep (`tools/xleft.sh sweep 7 15 27`) stays exact with nothing armed. `tools/unity.sh check`,
  `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.

## Files you own

`atel_view.rs` (and a new native file for the seam if you prefer), `ffx_unity_atel.h`, `Interop/FfxGame.Atel.cs`,
`Runtime/Debug/AtelView/` and its tests, a carried patch under `docs/upstream/` with its write-up and
`carried-patches.txt` line if you need one, `docs/dev-tools.md` (your section).

Other lanes now: shadow-harness (C1; `game/`, a new `Runtime/Shadow/`), live-look (B67; `GameSettings`, looks),
hidden-power (B69, review; `hidden.rs`, `BackgroundPower.cs`, `game.rs` a few lines), click-to-move (B70;
`GameInput.cs`), frame-audit (B71; bench code), graph-keys (B72, review; `RoomGraph/`). If you need a hook in their
files, say so instead of editing them.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES). Developer saves only; never an owner save. Nothing of the game in the
repository: no script bytes or disassembly in tests or docs that are committed.

## When done

Write `.scratch/atel-breaks/REPORT.md` in the worktree: the seam you chose for each kind and why (and the patch if
any), the hit pictures, the self-test runs, the byte-restore proof, the cost numbers, the checks with their numbers,
and what the next slice (editing as a file mod) needs. Commit on `lane/atel-breaks`.
