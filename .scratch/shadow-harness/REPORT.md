# C1 shadow-harness: report

## Libraries in Unity

C0 lives at `Assets/FFXU/Game/{Archive,Atel,Data,Saves}` as source asmdefs (no engine references, nullable on).
Unity compiles it into the player, so the harness tests the code the game will run, with no DLL copy to drift.
`game/*.csproj` compiles the same files for .NET 10 tests. That choice found the bug below.

## Harness

`FFXU.Shadow` exists only with `--shadow`, so it costs nothing per frame when off. It compares on each new drawn
update, against native answers of that update. Options: `--shadow-seconds`, `--shadow-strict`. Output:
`shadow-report.json` plus summary and cost log lines. Docs: `docs/shadow.md`, game/README C1.

| Checkpoint | Compares |
| --- | --- |
| saveLoad | dev-save block (story, gil, party, items...), return map and entrance |
| roomScript | C0 script parse against B68's archive parse and controller 0 in memory |
| battleStart | formation file name, monster ids |
| message | `Charset.Glyphs` against `ffxu_message_text` |

## Runs (hidden on x-boss)

- save 7: `946 checks, 946 match, 0 mismatch, 0 missing, 2 unsupported`
- save 15: `866 checks, 866 match, 0 mismatch, 0 missing, 2 unsupported`
- save 27: `782 checks, 782 match, 0 mismatch, 0 missing, 2 unsupported`
- save 7 with `--battle=8,0,4`: `948 checks, 948 match, 0 mismatch`
- message self-test: `368 checks, 368 match, 0 mismatch`

Unsupported: `previousMap` (load rewrites it) and other storage-0 fields.

## Mismatches

One real C0 bug: 14 message mismatches, `{09:x2}` against `{09:30}`. Mono reads `{0:x2}}}` as the format "x2}";
.NET Core does not. Fixed in Charset and ControlCodes (cbe7e6dd), with an EditMode test. Result went from 354/368
to 368/368.

## Cost (ms)

| Checkpoint | Cost |
| --- | --- |
| saveLoad | about 7 |
| battleStart | about 7 |
| message | up to 5.8 per new text |
| roomScript | 175–306 per room |

roomScript's time splits into native disassembly about 155, controller 0 7–131, C# read and parse 9–14, and compare
up to 3. Idle calls average about 3 µs.

## Checks

- unity check: ok
- EditMode after the last merge: 1315 run, 1308 passed, 0 failed, 7 skipped
- game.sh test: 15/1 skipped with the game, 12/4 skipped without it
- sweep 7, 15, 27 with shadow off: 3/3 PASS, exact
- linux64 build: ok
- privacy: clean

## For C2

- A lockstep mode (pause, step, compare).
- An `atelVm` checkpoint against ATLW through `ShadowHarness.Register`.
- A cheaper or cached native disassembly.

Kept: logs and reports in `.scratch/shadow-harness/`.
