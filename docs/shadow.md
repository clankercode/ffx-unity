# The shadow harness (lane C1)

The shadow harness runs the C# game libraries (C0, `unity/FFXUnity/Assets/FFXU/Game/`) beside the native game and
compares their answers with the native game's, update by update. It is how every later C-track step (the C# Atel VM,
saves, battles) shows it agrees with the game before it replaces a piece of the native core.

It is off unless the player starts with `--shadow`; without it nothing of the harness exists (no object, no
per-frame call). Code: `Assets/FFXU/Runtime/Shadow/` (assembly `FFXU.Shadow`), tests
`Assets/FFXU/Tests/EditMode/ShadowTests.cs`.

## Running it

```sh
tools/test-box.sh (not published) --host local-box run --headless -- --shadow --shadow-seconds=90 --devsave=7 --language=en --assume-focus
tools/test-box.sh (not published) --host local-box run --headless -- --shadow --shadow-seconds=120 --devsave=7 --battle=8,0,4 \
    --language=en --assume-focus
```

`--shadow-seconds=S` ends the run after S seconds: the report is written and the player quits with 0. Without it the
report is written when the player quits. The log has one summary line and one cost line per checkpoint:

```text
ffx shadow: 412 checks, 410 match, 1 mismatch, 1 missing, 2 unsupported (runs: message 3, roomScript 1, saveLoad 1); report <data>/shadow-report.json
ffx shadow cost: saveLoad: 2 active calls 4.1 ms (max 3.9), 2687 idle calls 0.4 ms (max 0.01), ...
```

Mismatches never change the game. With `--shadow-strict` a run that `--shadow-seconds` ends exits with 1 when
anything mismatched (a verification run), else 0.

## Reading the report

`shadow-report.json` in the run's data folder (`tools/test-box.sh (not published) fetch STAMP/data/shadow-report.json`):

| Key | Meaning |
| --- | --- |
| `replay` | The arguments that replay the run (`--shadow --devsave=7 --battle=8,0,4 ...`). |
| `run` | Facts of the run: build, developer save, archive open time, how updates are paired. |
| `summary` | `checks`, `match`, `mismatch`, `missing` (the native side had no answer at that phase), `unsupported` (a field one side has and the other not), `updatesSeen`, `skippedUpdates`. |
| `checkpoints.<name>` | Per checkpoint: `runs` (its trigger fired), the counts, and `cost` (active calls that compared something, idle calls that only looked for their trigger; total and largest, in ms). |
| `fields.<checkpoint>.<field>` | Per field: the counts, and `firstMismatch` / `firstMissing`: the update, checkpoint, resource key (archive path, battle, window), the exact field path (`saveLoad.party[3].hp`), both values (`csharp`, `native`) or the reason, and the replay arguments. |
| `unsupported` | Fields counted but never compared, with the reason. |
| `notes` | When each checkpoint sampled, the developer save's native answer, exceptions. |

A mismatch is replayed by running the `replay` arguments and reading the same field at the same update.

## Pairing

Each frame the harness takes the snapshot the player draws (`GameHost.View.Current`, the state at the end of its
update). It passes the snapshot to the checkpoints only when its update is new. Native answers used with it are of the
same update: `ffxu_message_text` answers only for the held update; the battle view carries its update and must equal
the snapshot's. Updates the player drew no frame for are counted in `skippedUpdates` and not compared. The harness
does not pause the game: the developer save and battle requests are served at the game's own frame boundaries.

## Checkpoints

| Name | Trigger | C# side (C0) | Native side | Fields |
| --- | --- | --- | --- | --- |
| `saveLoad` | `--devsave=N`: the first update after the native side answers the request, then the first settled room | `ViewerSave` (archive `savesforviewer/N`), `SaveState` | the snapshot's `Save` and `World` | `story`, `storage0.storyProgress`, `gil`, `playTime` (native − C# within 0..60 s: it ticks), `frontline`, `backline`, `keyItems`, `sharedCommands`, `items.used/id/count` per slot, `party.*` per character (name, joined, HP/MP and maxima, stats, AP, sphere levels, limit gauge, weapon, armour, commands, overdrive modes), then `map`, `entrance` against the save's return map and entrance |
| `roomScript` | a new map or event with no map change under way, once B68 names its archive script | `ScriptFile.Parse` of that archive file | B68's parse of the same file (`archive.*`) and controller 0's block in memory (`memory.*`) | `workers` count; per worker `kind`, `entries`, `labels` (offsets, hex), `instructions` (decoded count; the native side is asked for `summary:`, counts without text) |
| `battleStart` | `--battle=F,G,N`: asks for the battle after 36 updates of field control, compares once the battle runs | `EncounterTable.FormationFile` (the formation file's name), `FormationFile.MonsterSlots` | the battle cameras' file name (FXBC bytes 56..67), the battle view's monsters (index ≥ 20, their id) of the same update | `file`, `monsters` (ids `0x1000|n` in slot order) |
| `message` | a message window shows new text | `Charset.Glyphs` of the snapshot's `Message.Text` in the game's language | `ffxu_message_text`, what FFXU draws | `text` (opening quotes folded: FFXU turns U+201D into U+201C by context), `quotes` (exact) |

Not compared (no native counterpart at that phase, or not in the snapshot): the save's previous map (the load's jump
rewrites it), Atel storage-0 fields other than story progress, the message table and index (a window holds the
expanded bytes, not where they came from), battle scripts (B68 reads them from memory only). On a developer-save boot
the native core runs the game's load-path rebuild of the sphere grid totals on the frame the save block is copied in
(`devboot.rs`: `eiAbmParaGet` ending in `MsSetSaveParamAll`, lane B490), so `saveLoad` does not compare the six party
fields that writes in `ply_save` -- max HP, max MP, stats, the merged commands, and the current HP and MP it clamps to
the rebuilt maximums -- with the save file; they are counted as unsupported with that reason. Every other party field
(AP, total AP, sphere levels, limit gauge, weapon, armour, overdrive modes, name, joined) is still compared. The
rebuild's own line is a `devboot:` note in the native request results, not a request answer (lane B496).

## What it has found

The first run with messages found a C0 bug that the .NET tests could not show. `Charset` wrote control codes as
`$"{{{b:x2}:{arg:x2}}}"`, and Unity's Mono reads `x2}}` as the format and prints `{09:x2}`, where .NET Core prints
`{09:30}`. C0 now builds such strings without composite formatting, and an EditMode test runs them under Unity's
runtime. Don't write a format specifier directly before `}}` in C0 code.

## Extension point (C2)

A checkpoint implements `FFXU.Shadow.IShadowCheckpoint`:

```csharp
public interface IShadowCheckpoint
{
    string Name { get; }                  // "atelVm": fields are "atelVm.<path>"
    bool Observe(ShadowContext context);  // once per new update; true when it compared something
    void Finish(ShadowContext context);   // the run ends: report what never came as missing
}
```

and is added before the player starts its first scene with `ShadowHarness.Register(checkpoint)` (a
`[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]` in the C2 assembly, guarded by
`GameSettings.Flag("shadow")`). `ShadowContext` gives the update's `Snapshot`, the `Report`
(`Compare`, `CompareWithin`, `MissingSample`, `NotComparable`, `Ran`, `Note`), the archive through `Sources` (read once,
charsets and the encounter table cached) and the native answers through `Native` (`IShadowNative`: B68's disassembly,
message text, battle view and cameras). Rules: compare only fields both sides have at that update; give each kind of
field one name and the exact place as the path; never write to the game; keep `Observe` cheap when the trigger has not
fired (it is timed as idle).

## atelVm (C2)

The C# Atel VM (`FFXU.Game.Atel.Vm`, game/README.md "C2") runs beside the game on the game's own record of its
interpreter. With `--shadow` the player calls `ffxu_enable_atel_shadow` before the boot; the native core then chains
`Script_Run` and `AtelDecodeSignal` (both ported in ffx-rust) and runs each top-level call on the main thread through
ffx-rust's own interpreter over a recording host (`native/ffx-unity-core/src/atel_shadow.rs`). Without `--shadow`
nothing is hooked. The record of an update is filed at the next frame boundary under that boundary's snapshot count and
kept for the last eight updates (`ffxu_atel_shadow_log`; the format is in `native/include/ffx_unity_atel.h`).

The record splits each call into epochs at its external calls: the game functions and the native handlers (a native's
start, poll and finish function, run on the game). The game's wrappers around them, `Script_CallNative`,
`Script_PollNative` and `Script_FinishNative`, are interpreter work and run on the recording host: the table reads,
the camera group's `FLAGS2` flag, and the push of the finish handler's result onto the worker's stack. The record keeps
the handler's result (`N`'s `EAX`; `F`'s kind and value), and the C# VM makes the flag and the push itself. Per
epoch it holds every 64-byte line the interpreter touched, as it was before the first touch (`S`), every line it
wrote, as it was at the epoch's end (`W`), the opcodes run and the external call with its arguments and result. After
each external call it reads again every line the interpreter wrote earlier in the run and logs the ones the call
changed (`A`).

`AtelLogReplay` runs the C# VM on its own memory, kept across calls and updates, checks each external call's address
and arguments, answers it from the record, and compares what the interpreter does:

| Field | C# | native | rule |
| --- | --- | --- | --- |
| `instruction` | the opcode and operand the C# VM runs next | the record's `I` | exact, in order |
| `call` | the game function and words the C# VM calls | the record's `C` | exact |
| `native.args` | native id, worker, argument block, stack | the record's `N`/`P`/`F` | exact |
| `ctrl.worker.<field>` (and `ctrl.storage0`, `ctrl.0x...`, `memory`) | each byte the C# VM wrote in the epoch | the record's `W` lines | exact, lines in address order; the path names the first byte that differs |
| `result` | `Script_Run`'s return | the record's `E` | exact |
| `call` (a match) | one check per top-level call that replayed to its end with all of the above the same | | |

A line is the unit: a line written on one side and not the other is a mismatch of that line. Reads of lines the record
never seeded fail as `memory` (the VM read something the game's interpreter did not). An `idiv` fault the game would
take fails as `fault`.

### What the VM computes and what it takes

The VM takes from the record only bytes the interpreter does not write itself. Each kind is counted in bytes:

| Taken | from | run total |
| --- | --- | --- |
| bytes an external call changed | the `A` lines after it, and `S` bytes of a line the run had seen that differ from the C# memory | `takenBytes.call` |
| bytes changed outside the interpreter before the run first touched the line (the engine between runs, or an external call of the run; the record cannot tell which) | `S` bytes of a line the run touches for the first time that differ from the C# memory | `takenBytes.outside` |
| lines the VM never held (script code, blocks the engine loaded) | the `S` line, whole | `takenBytes.new` |
| a call's or a native handler's result | `C`'s `EAX`, `P`'s byte, `F`'s kind and value (the VM pushes it) | `takenResults` |
| after a mismatch, the rest of that call | each line's last state in the call | `takenBytes.resync` |

Everything the interpreter writes (PC, stack, levels, wait state, registers, variables) is computed and compared with
`W`, never taken (`computedBytes`; with `checkedInstructions` and `checkedCalls`, the opcodes and call arguments the
VM decoded itself). If an external call writes a byte the interpreter wrote earlier in the same run, that is an
overlap: `overlapBytes`, plus a note with the field and the call. The call's value is kept, since the game's next
reads see it. `run.atelVm.perUpdate` gives the same figures per update.

A mismatch stops its call. The rest of that call's lines put the memory right, counted as resync, so the next call
starts from the game's state. The first mismatch is kept with the call it happened in, the worker's last 16
instructions (C#'s) and the record's arguments of the external call where it showed (`run.atelVm.firstMismatch` and
the notes).

`--shadow-reseed` is a debug fallback only. It drops the memory at every call and after every external call and
fills it from the record's seeds, as the first draft did (`reseeds` counts them; nothing is counted as taken).

`--shadow-lockstep` holds the game at every boundary through the shared pause gate (`GameHost.HoldPause`), checks the
update that just ended, then steps one (`ffxu_step(1)`), so no update is skipped. In lockstep the workers that ran are
also compared with B68's live sample at the same boundary (`ffxu_atel_workers`, "ATLW"): `worker.entry`,
`worker.level`, `worker.wait`, `worker.pc` (paths `atelVm.ctrl[N].worker[I].level[L].pc`), from the C# VM's view of the
update's end. Without lockstep the checkpoint replays every update since the last one it replayed while the native
side still keeps its record (the last eight), so a frame the player skipped is still replayed in order; updates older
than that are counted (`run.atelVm.updatesMissed`), and the bytes they changed then show up as taken (`outside`).

`--shadow-plant=N` flips bit 0 of the first integer result the C# VM computes from two operands (logic `01`/`02`,
arithmetic `03`-`05` and `12`-`18`, an integer compare `06`-`0f`, a bit test `10`/`11`) from instruction N on, once (a
flipped compare also turns the jump that reads it): the replay must report it (`atelVm.ctrl.worker.local` or the stack slot it lands in) and `--shadow-strict` exits 1.

Run totals (`run.atelVm.*`):
- Calls and checks: `calls`, `callsMatched`, `callsMismatched`, `instructions`, `externalCalls`, `nativesReplayed`,
  `linesCompared`, `workerChecks`.
- Modes: `lockstep`, `reseed`, `reseeds`.
- What was computed vs. taken (above): `updates`, `updatesMissed`, `computedBytes`, `takenBytes` (`.call`,
  `.outside`, `.new`, `.resync`), `takenResults`, `overlapBytes`, `checkedInstructions`, `checkedCalls`, `perUpdate`.

What slice 1 does not do: the natives themselves and the driver (`Atel_RunCtrlWorkers`) stay the game's. Their
writes are taken, and counted as taken. Slice 2 moves the natives and the driver to C#, so `takenBytes.call` and
`.outside` shrink to what the rest of the engine writes.
