# FFXU.Game — C0 readers

These libraries read the player's Steam HD Remaster data without Unity or the
native game core. They target .NET Standard 2.1 and C# 9 with nullable references
enabled. No game content or test fixtures extracted from it are in the repository.

The sources live in Unity at `unity/FFXUnity/Assets/FFXU/Game/<Library>/`, each
with its own asmdef (`noEngineReferences`, so no UnityEngine) and a `csc.rsp`
turning on nullable references. Unity compiles them in the editor and the
player; the `game/FFXU.Game.*` projects compile the same files for .NET tests
and tools.

| Library | Reads | Provenance |
| --- | --- | --- |
| `FFXU.Game.Archive` | `VbfArchive`: archive directory, normalized path/MD5 lookup, raw and zlib-compressed 64 KiB blocks. Opens the archive read-only. | Atel# `Vbf` at `eabe4b2`, from ffx-rust's `ffx-vbf`. |
| `FFXU.Game.Atel` | `ScriptFile` and `ScriptBlock`: event, battle and monster AI containers, workers, instructions, labels, entries and constants. `Assembly` disassembles/reassembles against an existing file, retaining non-script sections. `NativeTables` reads handler slots from the player's executable. `Charset` and `MessageTable` decode text and expose flags and alternates; `ScriptMessages` resolves the Japanese fallback for display. | Atel# `Script`, `Natives`, and `Text` at `eabe4b2`; no decompiler, compiler to C#, survey analyzers, or Fahrenheit integration. |
| `FFXU.Game.Data` | `KernelTable` reads segmented tables (including items, commands, abilities, equipment, monsters, `panel.bin` and kernel text); `KernelSchema` names fields that ffx-rust exports. `MonsterFile`, `FormationFile`, and `EncounterTable` expose monster stats/spoils, formation slots and encounter groups; `EncounterTable.FormationFile` names the battle file a group's formation loads. | ffx-rust `ffx-kernel`, `ffx-monster`, `ffx-battle` at `0bdfabe4`. The message table reader in Atel is based on `ffx-text`. |
| `FFXU.Game.Saves` | `SaveFile` reads and writes back Steam PC saves, preserving unknown bytes and the mod tail; exposes header and state, Atel storage-0 fields, and verifies both copies of the game checksum. `SaveState` names the state block's fields (map, entrance, scenario, gil, party, items, characters) and `ViewerSave` reads the archive's developer saves. Neither field editing nor PS2 save containers are supported. | ffx-rust `docs/formats/save.md` and `ffx-harness/src/saves.rs` at `0bdfabe4`; save field names from Atel# at `eabe4b2`. |

`Charset.Decode` returns escaped, editable text; `Charset.Display` renders a
human-readable interpretation; `Charset.Glyphs` gives the glyph characters FFXU
draws. Charset bytes are read at run time. The assembly
round trip uses `ScriptFile.ReplaceScript(Assembly.Assemble(file.Script,
Assembly.Disassemble(file.Script)))`, not `ScriptImage.Write`; the latter is for
constructing or relaying out a block and does not promise preservation of all
original bytes. `SaveFile.Parse` accepts a correctly sized save even if its CRC
is invalid; callers can check `HasValidChecksum` before loading it into a game.

## Build and test

From the repository root, using .NET SDK 10 (the wrapper checks
`$HOME/tools/dotnet-sdk-10` first, then `PATH`):

```sh
tools/game.sh build
env -u FFX_GAME_DIR tools/game.sh test
```

The synthetic tests always run. The archive tests are skipped when
`FFX_GAME_DIR` is unset. To run the archive sweep and parity tests, build the
reference CLI once and use Python 3.11+ (for TOML parsing):

```sh
repo=$PWD
(
    cd upstream/ffx-rust
    CARGO_TARGET_DIR="$repo/.build/cargo-target" FFX_RUST_DIR="$repo/upstream/ffx-rust" \
        "$repo/tools/capped.sh" nice -n 10 cargo build --release -p ffx-cli -j 6
)
export FFX_GAME_DIR="${FFX_GAME_DIR:-$(tools/find-game.sh)}"
tools/game.sh test --logger 'console;verbosity=detailed'
```

`FFX_RUST_CLI` can override the default `.build/cargo-target/release/ffx`
executable. Tests round-trip every script, decode all localized message tables
and parse kernel and battle data from the archive. For parity they compare all
fields of each of the Rust CLI's 30 kernel schemas (English and shared copies),
50 scripts' opcode/operand text excluding comments, and 20 localized message
tables' entries and flags. The sweep also validates the envelope and IDs of
segmented kernel files without Rust schemas, including the original PS2 copies.
The other non-segmented kernel resources `item_get`, `magic`, and Chinese and
Korean `albhed` are not decoded by C0.

For the opt-in core save test, also build `ffx-host`, then run:

```sh
(
    cd upstream/ffx-rust
    CARGO_TARGET_DIR="$repo/.build/cargo-target" FFX_RUST_DIR="$repo/upstream/ffx-rust" \
        "$repo/tools/capped.sh" nice -n 10 cargo build --release -p ffx-host --no-default-features -j 6
)
FFXU_TEST_CORE_SAVE=1 tools/game.sh test --filter FullyQualifiedName~CoreSaveTest
```

The test launches a time-limited headless core with Steam disabled and a new
`.scratch/c0-save-*` Documents sandbox. It loads the game's built-in developer
state, asks the core's own packer and writer to produce a save, then reads only
that new file. No Steam account, user save or Steam prefix is accessed by the
save test. Sandboxes under `.scratch/` can be removed after testing.

## C1 — the shadow harness

Unity compiles these libraries from their folders (above), so the player can check
them against the native game while it runs. Start the player with `--shadow`
(nothing of the harness exists without it):

```sh
tools/test-box.sh (not published) --host local-box run --headless -- --shadow --shadow-seconds=90 \
    --devsave=7 --language=en --assume-focus
tools/test-box.sh (not published) --host local-box run --headless -- --shadow --shadow-seconds=120 \
    --devsave=7 --battle=8,0,4 --language=en --assume-focus
```

It compares four things, each on the update it happens: a developer save's
state block (`ViewerSave`, `SaveState`) with the game's after the load, a room's
event script (`ScriptFile`) with the native parse and the loaded block, a
battle's formation file and monsters (`EncounterTable`, `FormationFile`) with
the battle the game runs, and each message window's text (`Charset.Glyphs`)
with what FFXU draws. The log gets one line, `ffx shadow: N checks, M match,
X mismatch, Y missing, Z unsupported (runs: ...); report PATH`, and a cost line
per checkpoint. The report, `shadow-report.json` in the run's data folder
(`tools/test-box.sh (not published) fetch STAMP/data/shadow-report.json`), lists every field's
counts and its first mismatch: the update, checkpoint, resource, field path,
both values and the arguments that replay it. A mismatch never changes the game.

`docs/shadow.md` has the checkpoints, every field compared, how to read the
report and the interface the next C-track steps (C2, the Atel VM) add their own
checkpoints with.

## C2 — the Atel VM (slice 1)

`unity/FFXUnity/Assets/FFXU/Game/Atel/Vm/` is the game's script interpreter in
C# (no UnityEngine; built here as part of `FFXU.Game.Atel`): the VM's state at
the game's own addresses (`AtelLayout`: ctrl works, workers in five size
classes, levels, the 19-slot stack, signal nodes, variable descriptors), a
sparse 64-byte-line memory that never invents a byte (`AtelMemory`), the x87's
float rules (`X87`: NaN order, the default NaN, `fstp m32`, `_ftol2_sse`), and
`Script_Run` with every opcode and the signal functions (`AtelVm`), ported from
ffx-rust's `ffx-script`.

In slice 1 it runs beside the native game. With `--shadow` the native core
records each top-level `Script_Run` and `AtelDecodeSignal` (its own run of
ffx-rust's interpreter over a recording host): the memory lines each epoch
touched as they were before (the seeds), the lines it wrote, the instructions
and every external call (game functions, natives' start/poll/finish with their
arguments and results), plus, after each call, the interpreter's lines it
changed. `AtelLogReplay` replays that record through the C# VM and checks it
call by call. The VM keeps its own memory. It takes from the record only what
the natives, game functions and engine changed, and counts those bytes apart
from the ones it computed. The `atelVm` checkpoint does that for every update
(`docs/shadow.md`, "atelVm"):

```sh
tools/test-box.sh (not published) --host local-box run --headless -- --shadow --shadow-lockstep \
    --shadow-strict --shadow-seconds=120 --devsave=7 --language=en --assume-focus
```

`--shadow-plant=N` flips bit 0 of the first two-operand integer result (logic,
arithmetic, compare, bit test) from instruction N on, and the run must then fail
under `--shadow-strict`.

Tests: `AtelVmTests` (opcodes on synthetic workers, x87 cases, signal queue
order, level call/return slots) and `AtelReplayTests`, which replays
`Fixtures/atel-shadow.bin`, a record made by ffx-rust's own interpreter in the
native crate's test (`FFXU_WRITE_ATEL_FIXTURE=<path> cargo test -p
ffx-unity-core atel_shadow` rewrites it).
