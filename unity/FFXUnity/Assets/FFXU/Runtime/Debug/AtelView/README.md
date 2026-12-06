# Atel Script Viewer & Live Debugger (Debug Launcher › Atel scripts)

In-game inspector and live debugger for Final Fantasy X's Atel bytecode scripts and VM workers
(editor slices 1 & 2, lanes B68 & B73; dev builds only via `~` › **Atel scripts**).

## What it shows

- **Top bar (row 1):** current room / battle identity, script archive path (or live memory block), frame-boundary
  **Pause / Resume** and **Step 1** controls, **Follow PC** toggle, and disassembly/native **Search** with match stepping.
- **Top bar (row 2 — Watch & Breakpoints):**
  - **Break on story change** toggle button, **becomes** target field (`any` or a number `N`), **S0+** storage-0 offset
    field (defaults to `0x0a00` = story progress `g_SaveData + 0x0bec`, editable to any storage-0 offset `0x0000..0x0fff`),
    width cycle button (`u8` / `u16` / `u32`), live **Story: N** readout, and **Clear BPs (N/4)**.
  - Optional controller chips appear on row 3 when more than one Atel controller is active.
- **Left pane (Workers & Breakpoints):**
  - Top: every worker of the active script (index, kind such as `Actor`, `Logic`, `LineTrigger`, `BoxTrigger`,
    `LineSensor`, `BoxSensor`, `Function`, or `BattleWorker`, entry count, `CAM` / `ACTOR` badges), updated live from the VM
    (moved workers **lit**, waiting workers **dimmed**).
  - Bottom: **BREAKPOINTS (N/4)** list of active opcode-`0x40` instruction breakpoints (click to jump to worker & line,
    `×` to clear).
- **Right pane (Hit Banner & Disassembly):**
  - **Hit banner** (visible when a watch or breakpoint hits): shows old → new value (for watches), controller, worker,
    entry, PC offset (or native function name), and update number, with **Jump** and **Dismiss** buttons.
  - **Disassembly:** clickable breakpoint gutter (`●` applied, `○` queued for next boundary), live PC highlight (`▶`),
    entry jump pills (`eN:`), jump labels (`lN:`), byte offsets, decoded instructions, and native function names resolved
    via `FFX.exe` and `symbols/ffx.sym`.

## How to set watches & breakpoints (and what stays off)

- **Story-progress watch (and any storage-0 variable):** click **Break on story change** (optionally enter a target
  value in **becomes** for "... becomes N", or change **S0+** / width to watch any other storage-0 offset). On a hit,
  the game pauses at the frame boundary, auto-opens the view if closed, claims `GameHost.HoldPause`, selects the
  offending worker and disassembly line, and displays the hit banner (showing `native <name>` when a script native wrote
  it, or `a native function (outside Atel VM)` when engine code outside `Script_Run` wrote it). Story/storage-0 watches
  stay armed if you close the view so you can walk around to trigger a change; disarming returns to zero per-frame work.
- **Instruction breakpoints:** click any instruction line's gutter (or select a line with click / `J` / `K` and press `B`
  or `F9`, or gamepad `Select` / `R3`) to set or clear an opcode-`0x40` breakpoint (up to 4 per controller, using the
  game's `ctrl + 0x64` table). A hit pauses at the frame boundary, selects the worker and line, and **Step 1** /
  **Resume** execute the replaced instruction exactly once and continue. All instruction breakpoints clear automatically
  on room change (`atel_remove_ctrl_work` + boundary check) and on closing the view, restoring every written byte
  byte-exact.
- **What stays off by default:** when the view is closed and no watch is armed, zero native calls, zero memory reads,
  and zero allocations occur per frame; `Script_Run` and the frame-boundary observer exit after relaxed atomic loads.

## Where the data comes from

- **Disassembly (`ffxu_atel_disasm`):** parsed with upstream `ffx-script` (`Container::parse`, `Script::parse`,
  `Script::decode`), native handler addresses resolved from `FFX.exe` via `ffx_script::Natives`, and names from
  `symbols/ffx.sym`. Cached natively per script; room changes drop the cache. Active `0x40` bytes are masked out of
  live worker reads and in-memory disassemblies so the original instruction is always shown.
- **Live worker state (`ffxu_atel_workers`):** shared frame-boundary sampler (`Shared::observers` in `atel_stall.rs`),
  encoding `"ATLW"` binary records (24 bytes/worker).
- **Watches & breakpoints (`atel_breaks.rs`, carried patch `docs/upstream/ffx-script-debug-hooks.patch`):**
  `ffx-script` emits `DebugEvent::WatchWrite` on store opcodes (`0x20`/`0x21`/`0x23`/`0x24`) and script native calls
  (`0x35`/`0x58`), `DebugEvent::BreakpointHit` on opcode `0x40`, and `ctrl_remove` inside `atel_remove_ctrl_work`.
  Engine writes outside `Script_Run` are caught by one read per boundary when armed.
- **Pause and single-step:** always uses `GameHost.HoldPause(owner, on)` and `FfxGame.Step(1)`.

## Controls

- **Mouse:** click workers, entry pills, disassembly gutter (toggle BP), disassembly row (select line), breakpoint list
  rows (jump / `×` clear), watch bar controls, toolbar buttons, search box; wheel scrolls lists; back button closes.
- **Keyboard:** `↑`/`↓` (`W`/`S`) select worker, `J`/`K` (`Shift+↑`/`Shift+↓`) select line, `B`/`F9` toggle breakpoint,
  `PgUp`/`PgDn` scroll disassembly, `Space`/`P` Pause/Resume, `.` Step 1, `F` toggle Follow, `/` or `Ctrl+F` search,
  `Enter`/`F3` next match (`Shift` previous), `Esc`/`~` close.
- **Gamepad:** D-Pad / Left Stick select worker, Right Stick scroll disassembly, `Select`/`R3` toggle breakpoint,
  `L1`/`R1` switch controller, `X` (West) Pause/Resume, `Y` (North) Step 1, `A` (South) Follow, `B` (East) close.

## Self-tests

```bash
# Slice 1 (viewer, live workers, pause/step/resume)
tools/test-box.sh (not published) --host local-box run --headless --timeout 150 -- \
  --selftest-atel-view --devsave=7 --assume-focus --mute --atel-shots=atel-s7

# Slice 2 (instruction breakpoint + byte-exact restore on save 7; story-progress watch on save 6)
tools/test-box.sh (not published) --host local-box run --headless --timeout 150 -- \
  --selftest-atel-breaks --devsave=7 --assume-focus --mute --breaks-shots=breaks-s7
```

## Next slices (design section 10.4)

1. **Editing & byte-exact assembly as a file mod:** edit worker text, assemble via `ffx_script::assemble`, rebuild
   container via `Container::replace_script`, and save to `mods/<mod>/files/<archive-path>` (never into the game folder).
   Before hot-reloading or re-entering a room with a modded script, ensure any active instruction breakpoints are
   cleared so written `0x40` bytes never leak into re-read memory blocks.
2. **Find usages & control-flow view:** cross-references for native IDs, variables, labels, and worker `call`/request
   targets, plus a basic-block CFG view over decoded jump targets.
