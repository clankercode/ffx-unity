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
| `roomScript` | a new map or event with no map change under way, once B68 names its archive script | `ScriptFile.Parse` of that archive file | B68's parse of the same file (`archive.*`) and controller 0's block in memory (`memory.*`) | `workers` count; per worker `kind`, `entries`, `labels` (offsets, hex), `instructions` (decoded count) |
| `battleStart` | `--battle=F,G,N`: asks for the battle after 36 updates of field control, compares once the battle runs | `EncounterTable.FormationFile` (the formation file's name), `FormationFile.MonsterSlots` | the battle cameras' file name (FXBC bytes 56..67), the battle view's monsters (index ≥ 20, their id) of the same update | `file`, `monsters` (ids `0x1000|n` in slot order) |
| `message` | a message window shows new text | `Charset.Glyphs` of the snapshot's `Message.Text` in the game's language | `ffxu_message_text`, what FFXU draws | `text` (opening quotes folded: FFXU turns U+201D into U+201C by context), `quotes` (exact) |

Not compared (no native counterpart at that phase, or not in the snapshot): the save's previous map (the load's jump
rewrites it), Atel storage-0 fields other than story progress, the message table and index (a window holds the
expanded bytes, not where they came from), battle scripts (B68 reads them from memory only).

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

C2's first checkpoint: run the C# Atel VM for the update the snapshot ended, then compare each worker's PC, wait state
and entry with B68's live workers (`ffxu_atel_workers`, "ATLW") and the snapshot's script variables. The native side
gives those per update already; what C2 needs from the harness is a lockstep mode (pause, step one update, compare) for
the VM, since a VM that falls one update behind must not be compared against the next update's state.
