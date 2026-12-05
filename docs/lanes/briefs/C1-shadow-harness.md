# Lane C1 `shadow-harness`: the C# game checked against the native core, update by update

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An Opus lane.

## Why

REQUIREMENTS.md, "Further details": FFXU should end up with its own C# libraries that run the game state, the story
and Atel scripts, battles and saves, replacing the ffx-rust core one subsystem at a time. The design's section 2a
("Recreate, not port") and the C-track table (section 15) put it in order: C0 readers (landed: `game/`, .NET Standard
2.1, archive, Atel scripts, kernel tables, text, saves), then **C1, the shadow harness**: C# subsystems fed the same
inputs as the native core each update, their state compared with the core's snapshot, a report per developer save.
Every later C-track step (the C# Atel VM, saves written in C#, battles, menus, field movement) is switched over only
when its shadow run matches, so this harness is what the whole track stands on. It has waited since build 003.

## What is there (read it first)

- `game/README.md`: the C0 libraries, how to build and test them (`tools/game.sh build|test`, .NET SDK 10 under
  `~/tools/dotnet-sdk-10`), and **"Next: C1 — shadow harness"**, the C0 lane's own plan (pair the inputs by update
  number, start where C0 has an independent answer, make mismatches replayable). Follow it.
- `game/FFXU.Game.*`: `VbfArchive`, `ScriptFile`/`Assembly`, `KernelTable`/`KernelSchema`, `Charset`, `SaveFile`.
- The native side: snapshots per update (`ffxu_snapshots_held`, `native/include/ffx_unity_core.h`), the frame
  boundary seams (`ffxu_set_paused`, `ffxu_step`), and lane B68's new `ffxu_atel_disasm`/`ffxu_atel_workers` (in
  review now; worker entry/PC per update, a good second checkpoint once it lands).
- How Unity uses C# libraries today: `Assets/FFXU/*/*.asmdef`. The C0 libraries are not yet referenced from Unity.
- The sweep and self-tests (`tools/xleft.sh sweep 7 15 27`, `docs/dev-tools.md`) show how a run on a developer save
  is driven and reported.

## What to build

1. **The libraries in Unity.** Bring `game/` into the Unity project as precompiled DLLs or as source asmdefs
   (decide; say why), with no UnityEngine reference in the core libraries, building in both the editor and the
   Linux player. Keep `tools/game.sh test` as the libraries' own test path.
2. **The harness** (`Runtime/Shadow/` or a new asmdef): off by default, on with `--shadow` (and a dev-only Settings
   row if cheap). Each core update it pairs the C# side's answers with the native snapshot of the same update, and
   compares only fields both sides have at that phase, as the C0 plan says. First checkpoints (C0 has independent
   answers for these):
   - **On a save load:** the C# `SaveFile` decode vs the native load (map, entrance, story progress, gil, party,
     the Atel storage-0 fields both expose).
   - **On a room load:** the room's event script from the C# `ScriptFile` (worker count, entries and their offsets)
     vs the native side's (the map game data FFXU already reads; B68's disassembly once landed).
   - **On a battle start:** the encounter's formation and monster ids (C# kernel tables) vs the native battle
     snapshot.
   - **On a message window:** the message table, index and decoded text (C# `Charset`) vs what FFXU draws.
3. **The report:** per run, counts of comparisons, matches, mismatches, missing samples and fields neither side
   has; for the first mismatch per field the update, checkpoint, resource key, field path and both values, enough to
   replay. Written as JSON under the run's data folder and one summary line in the log
   (`ffx shadow: N checks, M match, ...`). Mismatches never change the game.
4. **Cost:** with `--shadow` off, nothing per frame (no allocation, no call). With it on, measured per checkpoint;
   checkpoints run on loads, not every frame, so the per-frame cost should be close to zero.
5. **Docs:** `game/README.md`'s C1 section becomes "how to run the shadow harness and read its report"; a short
   `docs/shadow.md` (or a section in `docs/dev-tools.md`) with the checkpoint list and how a later C-track lane adds
   one (the extension point C2's Atel VM will use).

## Checks

- `tools/game.sh build`, `tools/game.sh test` (the archive tests with `FFX_GAME_DIR` set).
- EditMode tests for the comparison and report code (synthetic values; no game bytes in tests).
- `--shadow` runs on developer saves 7, 15 and 27 and one battle (`--battle=8,0,4`), hidden on x-boss: the report
  for each, all checkpoints matching or each mismatch explained (a real C0 reader bug is fixed in `game/` with a test;
  a native-side gap is named).
- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`; the sweep
  (`tools/xleft.sh sweep 7 15 27`) stays exact with `--shadow` off; the Linux player builds with the libraries in it
  (`tools/unity.sh build linux64`).

## Files you own

`game/` (fixes and the README), the new harness folder and its asmdef and tests, the Unity project's reference to the
C0 libraries (asmdefs or `Plugins/`), `docs/shadow.md`. Add one line to `Boot.cs`/`GameHost.cs` for `--shadow` if
needed, kept small.

Other lanes now: live-look (B67; `GameSettings`, looks), atel-view (B68, review; `atel_view.rs`, `AtelView/`),
hidden-power (B69, review; `hidden.rs`, `BackgroundPower.cs`), click-to-move (B70; `GameInput.cs`), frame-audit (B71;
bench code), graph-keys (B72; `RoomGraph/`), falling-water (R10). If you need a hook in their files, say so instead of
editing them.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES). Developer saves only; never an owner save. Nothing of the game in the
repository: no script bytes, tables or text in tests or reports that are committed (reports stay in `.scratch/`).

## When done

Write `.scratch/shadow-harness/REPORT.md` in the worktree: how the libraries reach Unity and why, the checkpoints and
what each compares, the per-save reports' summary lines, every mismatch and what it was, the cost numbers, the checks
with their numbers, and what C2 (the Atel VM in C#) needs from the harness next. Commit on `lane/shadow-harness`.
