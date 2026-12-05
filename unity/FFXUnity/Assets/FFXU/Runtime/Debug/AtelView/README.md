# Atel Script Viewer (Debug Launcher › Atel scripts)

Read-only in-game inspector for Final Fantasy X's Atel bytecode scripts and live VM workers (editor slice 1;
dev builds only via `~` › **Atel scripts**).

## What it shows

- **Top bar:** current room / battle identity, script archive path (or live memory block), active controller chips
  when more than one Atel controller is running, frame-boundary **Pause / Resume** and **Step 1** controls,
  **Follow PC** toggle, and disassembly/native **Search** with match stepping.
- **Left pane (Workers):** every worker of the active script (index, worker type such as `Actor`, `Logic`,
  `LineTrigger`, `BoxTrigger`, `LineSensor`, `BoxSensor`, `Function`, or `BattleWorker`, entry count, `CAM`
  and `ACTOR` badges), updated live from the VM:
  - workers whose PC moved on the latest update are **lit** (`MOVED`);
  - workers blocked on a wait state (`level::STATE != 0`) are **dimmed** (`WAIT N`).
- **Right pane (Disassembly):** entry point headers (`eN:`) with clickable jump pills, jump labels (`lN:`),
  byte offsets, decoded instructions, and native function names resolved via `FFX.exe` and `symbols/ffx.sym`.
  The selected worker's live PC line is highlighted (`▶`) and followed when **Follow** is enabled.

## Where the data comes from

- **Disassembly (`ffxu_atel_disasm`):** parsed with upstream `ffx-script` (`Container::parse`, `Script::parse`,
  `Script::decode`), native handler addresses resolved from the player's `FFX.exe` via `ffx_script::Natives`,
  and names looked up from `symbols/ffx.sym` (filtered to `.text` functions at build time). Built once per script
  and cached natively; room changes automatically drop the cache.
- **Live worker state (`ffxu_atel_workers`):** shares the frame-boundary worker sampler (`Shared::observers`)
  with `atel_stall.rs` (moved off `0x008688f0` because Rust-ported `AtelExec` bypassed the guest table chain),
  reading every active controller's workers via `ffx_script::vm::worker_offset` (including both `level::STATE`
  request waits and `level + 0x1e` native-poll waits) and encoding into a compact binary `"ATLW"` buffer
  (24 bytes/worker). When the viewer is closed, no native calls or allocations occur on the Unity main thread
  and the frame-boundary observer exits after two relaxed atomic loads.
- **Pause and single-step:** uses `GameHost.HoldPause(owner, on)` and `FfxGame.Step(1)` so releasing the viewer's
  pause hold never unpauses another tool's hold, and closing the viewer always releases its hold.

## Controls

- **Mouse:** click workers, entry pills, toolbar buttons, search box; wheel scrolls lists; back button closes.
- **Keyboard:** `↑`/`↓` (`W`/`S`) select worker, `PgUp`/`PgDn` scroll disassembly, `Space`/`P` Pause/Resume,
  `.` Step 1, `F` toggle Follow, `/` or `Ctrl+F` search, `Enter`/`F3` next match (`Shift` previous), `Esc`/`~` close.
- **Gamepad:** D-Pad / Left Stick select worker, Right Stick scroll disassembly, `L1`/`R1` switch controller,
  `X` (West) Pause/Resume, `Y` (North) Step 1, `A` (South) Follow, `B` (East) close.

## Self-test

```bash
tools/test-box.sh (not published) --host local-box run --headless --timeout 150 -- \
  --selftest-atel-view --devsave=7 --assume-focus --mute --atel-shots=atel-s7
```

## Next slices (design section 10.4)

1. **Breakpoints (including story-progress watches):**
   - Story progress (`g_SaveData + 0x0bec`, `u16`) is written by Atel scripts via variable storage 0
     (`ctrl + 0x2c`, opcodes `popv` `0x20` / `popv_1` `0x21` / `popva` `0x22` / `popva_1` `0x23`,
     through `AtelSetValue` / `AtelGetRealVarAdrs`). Catching writes requires hooking the store path in
     `Script_Run` (`0x008641e0`) or `AtelSetValue` when the resolved guest address equals `0x0112_ca90 + 0x0bec`
     (plus a boundary diff check in `Atel_ExecCtrlWorks` for native-function writes), then parking the frame
     boundary and reporting the offending `(controller, worker, entry, pc_offset, old_val, new_val)`.
   - Instruction breakpoints can leverage Atel's native breakpoint opcode `0x40` (`0x0086442e`) or a PC table
     checked in `Script_Run`.
2. **Editing & byte-exact assembly as a file mod:** edit worker text, assemble via `ffx_script::assemble`,
   rebuild container via `Container::replace_script`, and save to `mods/<mod>/files/<archive-path>` (never into
   the game folder).
3. **Find usages & control-flow view:** cross-references for native IDs, variables, labels, and worker `call`/request
   targets, plus a basic-block CFG view over decoded jump targets.
