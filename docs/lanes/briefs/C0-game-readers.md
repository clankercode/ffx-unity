# Lane C0 `game-readers`: the C# game's first layer (archive, scripts, tables, text, saves)

Read, in order: `docs/lanes/RULES.md` (follow it throughout), `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`
(section 2a: "Recreate, not port" and the C-track table), and `REQUIREMENTS.md` ("Further details"). Write in English.

## Why

FFXU becomes a reimplementation: C# libraries will run the game's state, scripts, battles and saves, replacing the
native ffx-rust core subsystem by subsystem, each checked in shadow against it (design 2a). This lane lays the
first layer: reading everything those libraries need from the player's archive, in plain C#, tested against
ffx-rust's own readers on the same files.

## Deliverables

1. **The solution** `game/` at the repository root: `game/FFXU.Game.sln`, projects targeting **.NET Standard 2.1**
   (Unity 6.3's API level), **C# 9** (`<LangVersion>9.0</LangVersion>`; no records with `init`-only setters if they
   break under Unity's compiler, no `required`, no file-scoped namespaces, no collection expressions),
   `<Nullable>enable</Nullable>`, no reference to UnityEngine. Test projects target net10.0 (xUnit or NUnit) and
   reference the libraries. Build with the .NET SDK under `~/tools/dotnet-sdk-10` (`tools/game.sh build|test`,
   which finds it and runs through `tools/capped.sh nice -n 10`).
2. **`FFXU.Game.Archive`**: the VBF archive (open, list, find by path, read, decompress; MD5 path hashes; 64 KiB
   blocks), from Atel#'s `src/Ffx.Atel.Bytecode/Vbf` (MIT, Yutamago, itself ported from ffx-rust's `ffx-vbf`).
3. **`FFXU.Game.Atel`**: the script containers and bytecode (parse, disassemble, assemble; byte-exact round trip),
   the natives table, the text charset (decode and encode per language), from Atel#'s
   `src/Ffx.Atel.Bytecode/{Script,Code,Natives,Text,Analysis}`. Not the decompiler or compiler to C#, not the
   analyzers, not the Fahrenheit loader or linker.
4. **`FFXU.Game.Data`**: readers for the kernel tables (items, abilities, equipment, monsters, formations,
   encounters, the sphere grid's `panel.bin`, the text tables), ported from ffx-rust's `ffx-kernel`, `ffx-monster`,
   `ffx-battle` (encounter and formation parsers) and `ffx-text` (message tables) crates in `upstream/ffx-rust/crates`.
   Read-only for now (writing comes with the editors).
5. **`FFXU.Game.Saves`**: the save file (read, and write back byte-exact), from ffx-rust's save documentation
   (`docs/formats/save.md`) and its harness's decoder (`crates/ffx-harness/src/saves.rs`), and Atel#'s
   `src/Ffx.Atel.Game/Save.cs` and `docs/research/save-fields.md` for the field names.
6. **Tests**: unit tests on synthetic bytes (no game data, always run), and game-data tests that read the player's
   archive (`FFX_GAME_DIR`, skip when unset): list all 71,979 entries and check the count; parse every event and
   battle script and round-trip them byte-exact (Atel# reports 1,621 scripts); parse every kernel table; decode
   every message table of every language present; and **cross-check against ffx-rust**: for a sample (every
   kernel table, 50 scripts, 20 message tables) compare the C# reader's output with ffx-rust's CLI
   (`upstream/ffx-rust`: `cargo run --release -p ffx-cli -- kernel export ...`, `script disasm ...`,
   `text export ...`; build it once with `CARGO_TARGET_DIR=$REPO/.build/cargo-target`). Save tests use saves made
   by the game core in a sandbox (`.scratch/`), never the player's own saves.
7. **Docs**: `game/README.md` (what each library reads, how to build and test, the provenance of each port) and
   `THIRD-PARTY-NOTICES.md` (Atel#'s MIT notice, ffx-rust's MIT OR Apache-2.0).

## Rules for this lane

- Copied or ported code keeps its notice: a header comment naming the source (Atel# commit `eabe4b2`, or the
  ffx-rust crate and commit `0bdfabe4`) and the licence.
- Nothing of the game in git: no extracted files, no test fixtures made from the archive (tests read the archive
  at run time), no saves.
- `game/` only, plus `tools/game.sh`, `THIRD-PARTY-NOTICES.md` (append) and `.gitignore` (append `game/**/bin/`,
  `game/**/obj/`). No Unity files: Unity integration comes later (as a DLL or a package).
- The game folder: `export FFX_GAME_DIR="${FFX_GAME_DIR:-$(tools/find-game.sh)}"` (read-only).
- Commit on `ffxu-dev`, path-scoped, `lane(game-readers): ...`.

## Gate

`tools/game.sh build` with zero warnings, `tools/game.sh test` green with and without `FFX_GAME_DIR`, the
cross-check against ffx-rust passing on its sample, privacy clean. Report: at most 400 words, as RULES.md says,
with the counts the game-data tests found.
