ready 24e57743

# C2 atel-vm, slice 1: report

## What landed on the lane

1. **The VM state in C#, and its interpreter** (`unity/FFXUnity/Assets/FFXU/Game/Atel/Vm/`, step 1, 78534d1b):
   - `AtelLayout`: the VM's state at the game's own addresses.
   - `AtelMemory`: a sparse 64-byte-line memory that never invents a byte, with per-line write masks.
   - `X87`: the x87 rules.
   - `AtelVm`: `Script_Run` with every opcode and the signal functions, ported from ffx-rust.
2. **The record** (`native/ffx-unity-core/src/atel_shadow.rs`, no ffx-rust patch, so carried-patches.txt is unchanged):
   - Only with `--shadow` (`ffxu_enable_atel_shadow` before the boot), the FFXU crate chains `Script_Run` and
     `AtelDecodeSignal` and runs ffx-rust's own interpreter over a recording host.
   - Off means off: the table entries are untouched and no observer is added. The one cost is one relaxed atomic
     load at registration, none per frame.
   - ffx-rust's native wrappers (`Script_CallNative`, `Script_PollNative`, `Script_FinishNative`) run over the
     recording host as interpreter work; only the native's handler is the external call (040f74cf).
   - The log records:
     - seeds (`S`) and written lines (`W`) per epoch;
     - the instructions (`I`);
     - each external call (`C`, and native `N`/`P`/`F`) with its arguments and result (`F`: the finish handler's
       kind and value, which the C# VM pushes itself);
     - after each external call, the interpreter's lines it changed (`A`).
3. **The replay** (`AtelLogReplay`):
   - The C# VM keeps its own memory across calls and updates.
   - It takes only what natives, game functions and the engine changed, and counts those bytes apart from the ones
     it computed.
   - A native writing over an opcode's byte is reported as an overlap.
   - `--shadow-reseed` is a debug fallback only.
4. **The checkpoint** (`atelVm`):
   - Paths such as `atelVm.ctrl[0].worker[3].level[0].pc`, with the first mismatch, the last 16 instructions and the
     record's call.
   - `--shadow-lockstep` holds the game at every boundary and checks it against ATLW (`IShadowNative.AtelWorkers`).
   - `--shadow-plant=N` flips the first two-operand integer result the interpreter computes (arithmetic, logic,
     compare, bit test; a flipped compare turns the jump that reads it).
5. **roomScript cost**: a `summary:` disassembly (counts, entries, labels) in place of every instruction's text.

## Live per-save table

x-boss hidden (tmc), one player at a time behind the 10 GB gate. Saves, battle and walk ran on player 040f74cf (the fixed
record) with `--shadow --shadow-lockstep --shadow-strict --shadow-seconds=240` (the walk without lockstep); the planted row
ran on 090d9f53 (the widened plant).
Computed: bytes the C# VM wrote itself and the game agreed with. Taken: bytes copied from the record, by kind.

| run | exit | updates (missed) | worker checks | instructions | calls (matched) | mismatches | re-seeds | natives replayed | computed B | taken B: call / outside / new / resync | overlap B |
|---|---|---|---|---|---|---|---|---|---|---|---|
| save 7 | 0 | 6,113 (0) | 407,710 | 506,349 | 816,915 (all) | 0 | 0 | 16,072 | 4,381,469 | 30,195 / 1,670,022 / 83,584 / 0 | 16,291 |
| save 15 | 0 | 5,977 (0) | 333,170 | 547,194 | 667,137 (all) | 0 | 0 | 47,617 | 4,294,755 | 48,109 / 1,359,727 / 70,592 / 0 | 47,764 |
| save 27 | 0 | 6,190 (0) | 271,166 | 273,308 | 543,223 (all) | 0 | 0 | 468 | 2,465,926 | 980 / 1,112,232 / 62,208 / 0 | 620 |
| save 7 + battle 8,0,4 | 0 | 6,099 (0) | 406,772 | 6,165 | 1,826,663 (all) | 0 | 0 | 899 | 9,212,802 | 1,830 / 1,324,599 / 102,464 / 0 | 1,141 |
| room walk (save 8, bsvr02 → bsvr00, no lockstep) | 0 | 473 (0) | — | 43,336 | 63,134 (all) | 0 | 0 | 2,324 | 378,073 | 4,356 / 137,580 / 189,376 / 0 | 2,968 |
| planted (save 7, `--shadow-plant=1000 --shadow-strict`) | 1 | 1,397 (0) | 91,738 | 116,220 | 184,569 (184,568) | 1 | 0 | 4,216 | 1,011,877 | 7,992 / 379,689 / 83,520 / 32 | 4,456 |

Per update (what the C# VM computed itself vs. took from the record):

- save 7: computed 716.7 B, 82.8 instructions, 339.9 call args checked; took 4.9 B from calls, 273.2 B changed
  outside the run before the run first touched the line, 13.7 B from new lines, 337.3 call results.
- save 15: computed 718.5 B, 91.5 instructions, 301.9 call args; took 8.0 B from calls, 227.5 B outside, 11.8 B new,
  294 results.
- save 27: computed 398.4 B, 44.2 instructions, 219.6 call args; took 0.2 B from calls, 179.7 B outside, 10 B new,
  219.5 results.
- save 7 + battle: computed 1,510.5 B, 1 instruction, 268.3 call args; took 0.3 B from calls, 217.2 B outside,
  16.8 B new, 268.1 results. During a battle the field scripts barely run (6,165 instructions in 6,099 updates), so this
  run mostly checks call order, call arguments and worker state, not opcode arithmetic.
- room walk: computed 799.3 B, 91.6 instructions, 348.1 call args; took 9.2 B from calls, 290.9 B outside, 400.4 B
  new (the new room's lines), 342.8 results.

**The planted mismatch (guardrail 3):** the first planted run (on 040f74cf) exited 0 because the plant never fired.
`--shadow-plant` then flipped only an integer add (`14`), and save 7's scripts ran none after instruction 1000. The
plant now flips the first two-operand integer result the interpreter computes (2e852c1f). On 090d9f53 it fired at
update 32 in worker 8 (pc `35404067`): `op 06(1, 1) = 1, planted 0`, an integer compare. The jump-if-true right after it
(`56 0002`) was then not taken. The replay reported it at once: first mismatch at update 32, `atelVm.instruction`, C#
ran `34` where the native ran `2f`, with the last instructions as the trail. That was 1 mismatched call out of 184,569,
32 bytes resynced, and every later call matched. `--shadow-strict` exited 1. Two cosmetic report faults showed up in that run:
the "planted" note was repeated each update, and the run total `atelVm.firstMismatch` named the last update (1400)
rather than 32. Both are fixed in f1d6466b, and the re-run is in the line below.

Re-run on f1d6466b (save 7, `--shadow-plant=1000 --shadow-strict`): exit 1. The plant is noted once (`planted at
update 32: worker 8 ... op 06(1, 1) = 1, planted 0`), and `atelVm.firstMismatch` names update 32 (`instruction C# 34,
native 2f`, the jump the flipped compare turned). 1 call of 188,053 mismatched, 30 bytes resynced, 1 mismatch in
563,203 checks.

Sweep (`tools/xleft.sh sweep 7 15 27`, player without `--shadow`): 7, 15, 27 PASS, checkpoint matched.

**Overlaps (guardrail 1, reported as they are):** on the fixed record, the bytes that both an opcode and a native
wrote in one run are the worker's `stack.depth`, plus one `flags` byte. The opcode pushes a native's arguments, and
the native's own handler pops them (`atel_pop_stack_integer` inside the handler: `Native_SetPartyIndex` 0x0042,
`CT_0241_ret` 0x0241, `Native_00b3/00b4_SetTkAnti*`, `Native_00e2_SetBattleStatusSys`, 0xc007, 0xc018).
0x0042 also changes the worker's `flags` through the game functions it calls. The same eight sites show up on
every save. These are genuine native writes, so the C# VM takes them from the record (counted as `call`) and
counts them here. Slice 2, with the natives in C#, computes them itself. Per save on the fixed record: 16,291 B on save 7 (2.7 B per update), 47,764 B on
save 15 (8.0), 620 B on save 27 (0.1), 1,141 B on save 7 + battle (0.2), 2,968 B on the room walk (6.3).

**A guardrail-1 breach in the first record, found and fixed:** the first record ran the game's native wrappers
(`Script_CallNative`, `Script_PollNative`, `Script_FinishNative`) as external calls. So the record also counted as
external the wrapper's group-6 `FLAGS2 |= 0x20` write and `Script_FinishNative`'s push of the result onto the
worker's stack. Those are interpreter writes: the C# VM was copying `stack.depth`, `stack[0]`, `stack.kind[0]`
and `flags` from the log (about 7 B per update on save 7, all reported as overlaps). Now only the handler runs as
the external call. The record logs the handler's result in `N`/`F` (`F` gives the kind and value), and the C# VM
does the flag write and the push itself (`AtelVm.cs`, opcodes 35/58). The first live numbers (saves 7, 15, 27)
were on the old record. They are kept in `.scratch/atel-vm/live-old-record/` and replaced by the table above.
On the old record, all with 0 mismatches:

| run (old record) | updates | taken from calls B | overlap B | overlap B / update |
|---|---|---|---|---|
| save 7 | 5840 | 55,442 | 41,522 | 7.1 |
| save 15 | 6145 | 243,732 | 231,234 | 37.6 |
| save 27 | 6241 | 1,308 | 930 | 0.15 |

After the fix: save 7 41,522 → 16,291 B (−61%), save 15 231,234 → 47,764 B (−79%), save 27 930 → 620 B (−33%).
Bytes taken from calls fell with them: save 7 9.5 → 4.9 B per update, save 15 39.7 → 8.0 B.

**roomScript cost:** the first call of a run pays a one-time 143 ms: the classic archive's map table
(`eventid.bin`, level and place names) loads lazily on first use. After that, every room is under the 30 ms
budget: `bsil0000` 8.2 + 7.4 ms native disassembly, 2.6 ms C# read and parse, 1.6 ms compare (19.8 ms in all);
`memochek` 1.4 ms. All of it runs only with `--shadow`.

## Checks

- .NET (`tools/game.sh test`), on 090d9f53 and the final merge 24e57743: 39 passed, 0 failed, 4 skipped (the corpus tests that need the game folder).
- Native (`tools/native.sh`), after the record fix (guardrail 1) on the ffxu-dev merge 779e008a: build linux +
  install-unity ok; test 294 passed, 0 failed, 3 ignored; clippy clean. An earlier test run died on a rustdoc ICE in
  files this lane never touched (a shared-target clash); the rerun was clean.
- Unity (filtered, as RULES asks for code a lane touched): `check` ok on 040f74cf, 090d9f53, f1d6466b and the final merge
  24e57743; EditMode `AtelVmShadowTests` 4/4 on all four, `ShadowTests` 24/24 on 040f74cf. The merge 090d9f53 brought no
  native change, so the native results above still stand.
- Off means off, x-left `--exclusive` bench besaid (devsave 7), work / render / GPU, mean/p95/p99 ms:

  | player | run | fps | work | render | GPU | GPU others |
  |---|---|---|---|---|---|---|
  | 064 (before) | r1 | 281.6 | 3.30/5.09/6.06 | 0.79/1.09/1.27 | 2.49/3.91/3.94 | 5.1% avg, 51.5% max (another FFXUnity) |
  | 064 (before) | r2 | 290.3 | 3.14/4.87/5.31 | 0.83/1.14/1.28 | 2.43/3.88/3.92 | 0.5% avg |
  | 779e008a (after) | r1 | 296.1 | 3.08/4.70/5.20 | 0.82/1.13/1.24 | 2.40/3.86/3.94 | 0.4% avg |
  | 779e008a (after) | r2 | 293.0 | 3.11/4.84/5.38 | 0.83/1.13/1.25 | 2.42/3.87/3.92 | 0.5% avg |

  After vs the clean before run: work mean −0.03..−0.06 ms, render and GPU within ±0.03 ms. The shadow code costs
  nothing when it is off (the cost is one relaxed load at registration).

## Commits after the first ready draft

- 040f74cf: native wrappers are interpreter work (guardrail 1): the record runs only the native's handler as the
  external call and logs its result in `N`/`F`; the C# VM does the group-6 flag write and the push itself.
- 2e852c1f: the planted mismatch flips any two-operand integer result (the add-only plant never fired live).
- f1d6466b: the plant is noted once, and `atelVm.firstMismatch` names the mismatch's own update.
- Merges of ffxu-dev: 090d9f53 and 24e57743 (final). Neither touched native, Atel or shadow code.

## What's left

- Slice 2: the natives and the driver (`Atel_RunCtrlWorkers`) in C#, so `takenBytes.call` and `.outside` fall to
  what the engine alone writes between runs.
- The record can't tell an engine write from an earlier call's write on a line a run first touches (`outside`);
  slice 2's own driver removes that ambiguity.
- Without lockstep, updates older than the native side's kept window (8) are counted as missed, not replayed.
- The A records diff only lines the interpreter wrote earlier in the run; a native writing a line the run only read
  shows up as the next epoch's S diff (counted as `call` when the run has seen the line).
