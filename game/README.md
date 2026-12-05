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

## Next: C1 — shadow harness

1. **Pair the inputs.** Start ffx-rust as the sole authority with Steam disabled
   and a fresh `.scratch/` Documents folder. Run the same archive, language,
   developer save or new-game seed, and recorded inputs in both paths. Capture
   input and request order by core update number. Compare against the current
   snapshot from `ffxu_snapshots_held` at the end of that same update, before
   rendering or interpolation. Use lockstep for verification; report missing
   samples separately rather than comparing different updates.
2. **Start where C0 has an independent answer.** On a save load, compare the
   C# decode with the native load input before transitions mutate it: destination
   map and entrance, scenario, gil and party where the reference exposes them.
   When a field, encounter or battle loads, use the native snapshot or a
   boundary probe to identify the resource and compare the selected records:
   script worker/entry and initial offsets, encounter group/formation and
   monster IDs, and message table/index/flags in the selected language. Only
   compare values that have a native counterpart at that phase; record gaps in
   the reference API explicitly. C0 does not predict per-update script or battle
   state. Compare those fields only as later C# subsystems begin computing them.
3. **Make mismatches replayable.** Keep a report per developer save and input
   replay, with counts of comparisons, missing samples and unsupported fields.
   For the first mismatch per field, record the replay/seed, update, checkpoint,
   resource key, field path and both values. Compare IDs, flags and serialized
   values exactly; define any clock normalization or numeric tolerance per
   field. Keep detailed traces local in `.scratch/`. Shadow mismatches fail
   verification runs but never alter native gameplay.
