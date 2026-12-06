# Lane C2 `atel-vm`, slice 1: the Atel VM core in C#, in shadow, in lockstep with the game

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An Opus lane (high).

## Why

REQUIREMENTS.md, "Further details": FFXU ends up with its own C# libraries that run the game, replacing the ffx-rust
core one subsystem at a time. The design (`docs/superpowers/specs/2026-12-03-ffx-unity-design.md`, section 2a and the
C-track table in section 15) orders it: C0 readers (landed), C1 the shadow harness (landed b4279e36, 2026-12-06), **C2
the Atel VM in C# (events, then battle AI), in shadow until it matches the sweep**, then C3 saves, C4 battles/menus/
field, C5 ECS. The Atel VM runs FFX's events, cutscenes, field logic and monster AI, so everything after C2 stands on
it. This slice builds the VM core and proves it, update by update, against the game. Nothing it computes changes the
game yet.

## What is there (read it first)

- `docs/shadow.md`: the harness, its rules, and "Extension point (C2)": `IShadowCheckpoint`,
  `ShadowHarness.Register`, `ShadowContext` (`Snapshot`, `Report`, `Sources`, `Native`). C1's report
  (`.scratch/landed/shadow-harness/REPORT.md` in the main tree, "For C2") asks for: a lockstep mode, an `atelVm`
  checkpoint against ATLW, and a cheaper or cached native disassembly.
- `game/README.md` and `unity/FFXUnity/Assets/FFXU/Game/Atel/`: C0's `ScriptFile`, `ScriptBlock`, `Opcodes`,
  `StackEffects`, `HandlerTable`, `NativeTables`, `Assembly` (Atel#-derived, MIT; notice in THIRD-PARTY-NOTICES).
  Libraries there have no UnityEngine reference and build for .NET with `tools/game.sh build|test`.
- The reference: ffx-rust's own VM (read-only, `upstream/ffx-rust/`):
  - `docs/formats/script.md`: "The VM in memory" (ctrl works, workers, levels, the stack, variables, globals and
    the save data) and "The interpreter" (`Script_Run`: skip rules, the speed accumulator, wait states, the fetch
    loop, signals and requests `REQ`/`REQSW`/`REQEW`, trigger entries).
  - `crates/ffx-script/src/vm/` (`mod.rs` layout constants, `exec.rs` arithmetic incl. x87 float rules) and
    `crates/ffx-hook/src/ported/script.rs` (the ported opcode handlers and natives, about 7.7k lines).
  - ffx-rust is MIT OR Apache-2.0: you may follow its logic; credit it in the code's header comments and keep
    THIRD-PARTY-NOTICES right. Write C#, not a transliteration that drags Rust idioms in.
- The native side today: `native/include/ffx_unity_atel.h`: `ffxu_atel_workers` ("ATLW": per worker controller,
  level, wait, flags, index, entry, pc, pc_offset, opcode, operand, per boundary seq), `ffxu_atel_disasm`, watches and
  breakpoints (lanes B68/B73, carried patch `docs/upstream/ffx-script-debug-hooks.patch`). The frame-boundary seams:
  `ffxu_set_paused`, `ffxu_step` (`native/include/ffx_unity_core.h`).

## What to build

1. **The VM state in C#** (`Assets/FFXU/Game/Atel/Vm/` or a new `FFXU.Game.AtelVm` library beside it, no UnityEngine):
   ctrl works, workers (the five size classes), levels with their PCs and wait states, the 19-slot tagged stack,
   registers, variables (descriptors, storage areas, arrays), signals (queue and free lists, the node fields, their
   order rules). A **seed** that fills it from the native game's memory at one frame boundary (a read-only native
   export that copies the ctrl works, worker headers and the storage areas the VM touches into a buffer; add it to
   the carried patch or as a new FFXU export, with a test).
2. **The interpreter.** Every opcode handler (integer and float arithmetic at x87 precision with its NaN rule,
   pushes/pops, registers, variables `1f`-`27`, jumps, calls/returns between levels, requests `39`-`3b`, the ends,
   the skip rules, the speed accumulator). **Natives are not reimplemented in this slice:** each native call
   (`35`, `58`) takes its result from a **native-call log** the native side records for that update (which native,
   its arguments as the script pushed them, its int/float result, done or still polling). The C# VM checks its own
   arguments against the log (a mismatch is a finding) and pushes the logged result. Record the log in the same
   patch (opt-in, only while the shadow asks; zero cost otherwise).
3. **Lockstep in the harness** (C1's follow-up): `--shadow-lockstep` pauses the game at the frame boundary
   (`ffxu_set_paused`), runs the C# VM for one update from the state it holds, compares, then `ffxu_step(1)`. The
   C# VM is seeded once (room load, or on a seed mismatch after a reported divergence: re-seed and count it) and then
   runs on its own state. `ShadowCheckpoint.cs:13` already names the flag. Add `ffxu_atel_workers` (ATLW) to
   `IShadowNative`.
4. **The `atelVm` checkpoint:** after each stepped update, per worker: entry, level, PC offset, wait state, stack
   depth and top slots; the storage-0 bytes and the worker-local variables the update wrote (diff against the
   native side's). Field paths as `atelVm.ctrl[N].worker[I].pc` etc.; first mismatch with the update, the last 16
   instructions the C# VM ran for that worker, and the replay arguments.
5. **The disassembly cost:** C1 measured `roomScript` at 128-349 ms per room with `--shadow` (B68's native
   disassembly). Use C0's own `ScriptFile` for the C# side and ask the native side only for what it alone knows, or
   cache it, so a shadow room change stays under 30 ms of harness work.

## Checks

- **.NET tests** (`tools/game.sh test`): opcode handlers on synthetic workers, x87 float cases (NaN operand order,
  f32 rounding of a native's float result), signals queue order, the level call/return slots.
- **Live, lockstep, developer saves only** (`tools/xleft.sh --host x-boss run --headless -- --shadow
  --shadow-lockstep --shadow-strict ...`): saves 7 (Besaid), 15 (Kilika woods), 27, and save 7's battle
  (`--battle=8,0,4`), at least 600 updates each. Report per save: updates stepped, workers compared, instructions run,
  mismatches (target 0), re-seeds (target 0), native calls replayed. Plus a walk between two rooms (the room-change
  path: workers created and removed).
- **Planted mismatch:** flip one opcode's result in a debug-only switch; the report names the update, worker, PC and
  both values, and `--shadow-strict` exits 1.
- **Off means off:** without `--shadow` no object, no per-frame work, no native log (bench before/after on x-left
  `--exclusive`, frame time is work, not the gap); the sweep `tools/xleft.sh sweep 7 15 27` exact.
- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `tools/native.sh build linux && test && clippy` if
  `native/` changed, `python3 -I tools/check-privacy.py`.

## Out of scope (say what's left in the report)

Reimplementing natives in C#; battle AI controllers (if they come free, report them, don't chase them); switching any
part of the game over to the C# VM; ECS.

## Files you own

`unity/FFXUnity/Assets/FFXU/Game/Atel/` (new VM files; C0's readers only where the VM needs a hook, said in the
report), `game/` (projects and tests), `Assets/FFXU/Runtime/Shadow/` (lockstep, the checkpoint, `IShadowNative`),
the native Atel exports and the carried patch they need (`native/`, `docs/upstream/`), `docs/shadow.md`,
`game/README.md` (a "C2" section).

Other lanes now:
- B76 fx-capture-cost (`Runtime/Effects/EffectDrawView*.cs`);
- B77 pose-cost (`StateView3D.cs` BoneDriver, `UpdateObjects`);
- B79 intro-pyreflies (`Look/Fire/`, `Effects/Remaster/PyreSmoke*`);
- B80 gear-compare (battle UI);
- B81 min-pause (`BackgroundPower.cs`, `OptionsPanel.cs`);
- B82 host-wakes (`ffx-host` `sync.rs` carried patch: a different patch file; if you both touch
  `docs/upstream/carried-patches.txt` or `native/` build files, keep your lines separate);
- B83 frame-leftovers (blob shadows, foliage, `GameStateView.Actors()`);
- B78 il2cpp (build step);
- R10 falling-water.
If you need to touch a file another lane owns, name it in the report instead.

Merge `ffxu-dev` before you start and again before you say ready. Developer saves only.

## When done

Write `.scratch/atel-vm/REPORT.md` in the worktree, first line `ready <sha>`:
- the VM's layout and how it maps to the game's memory;
- how natives are replayed and what the log costs;
- lockstep: how it pauses, steps and re-seeds;
- the live table per save (updates, workers, instructions, mismatches, re-seeds, native calls) and the planted
  mismatch;
- off-means-off numbers and the sweep;
- the roomScript cost before/after;
- what C2 slice 2 needs (natives in C#, battle AI).

Commit on `lane/atel-vm` (REPORT.md with `git add -f`; `.scratch` is ignored) as the last commit.
