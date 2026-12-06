# Lane B133 `alloc-counter`: one allocation counter that works in players, and `--shot` with `--loadpack`

A dev-tooling lane. It changes how the project measures, not what the game does.

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance", "Frame time is work, not the gap" and "Test only what you touched".
- `docs/lanes/BACKLOG.md`, the entry "B100 kilika-flora" under "Follow-ups from reviews landed 2026-12-06 evening",
  items 5 (`--shot` with `--loadpack` writes black pictures) and 7 (the bench's GC counter is invalid in this player
  flavour), and the B107 drops-3d item 1 (the results screen allocates about 1.4 KB per frame).
- The code that measures managed allocation today, four different ways:
  - the profiler recorder `"GC Allocated In Frame"`: `SelfTests/BenchTest.cs:235` (`gc_alloc_kb_per_frame`),
    `SelfTests/FormationSelfTest.cs`, `SelfTests/ShopSelfTest.cs`, `UI/Battle/BattleUiSelfTest.cs`,
    `Effects/Remaster/FxSelfTest.cs`;
  - `GC.GetAllocatedBytesForCurrentThread()`, which reads 0 in players: `Debug/FpsHud.cs`,
    `Effects/EffectsRuntime.cs` (`AllocatedBytes`), and others (`grep -rn GetAllocatedBytesForCurrentThread`);
  - Boehm's running total through `DllImport("libmonobdwgc-2.0.so", "GC_get_total_bytes")`, Linux Mono players
    only: `Look/LookTest.cs:295`, `UI/Battle/Spoils3DSelfTest.cs:519`;
  - the heap's growth with the collector off (`Profiler.GetMonoUsedSizeLong`): `UI/PcMenuMeasurements.cs`.
  Under `unity/FFXUnity/Assets/FFXU/Runtime/`; the full list is `grep -rln "GC Allocated In Frame\|GC_get_total_bytes\|
  GetAllocatedBytesForCurrentThread\|GetMonoUsedSizeLong" unity/FFXUnity/Assets/FFXU`.

Write in English. One commit per step (or more).

## The problem

1. **Allocation per frame can't be trusted in a player.** Reviews keep finding a lane's "0 B per frame" was a counter
   that reads 0 in this player flavour (kilika-flora, drops-3d). Each self-test picked its own way to measure, two of
   the four read nothing in players, and the one that works (Boehm) is copied by hand into two files and only covers
   Linux Mono.
2. **`--shot` with `--loadpack` writes black pictures** (seen on the release 067 player), so a picture of a state an
   owner save reaches can't be taken the simple way.

## What to do

1. **Census.** For each way of measuring above, say in which builds it gives a real number: the Linux Mono player
   (the hourly progress build), the Linux IL2CPP player (production), and the editor. Prove each answer with a tiny
   planted allocation (a known number of bytes allocated in one frame) in a hidden self-test, not from the docs.
2. **One counter.** A small shared helper (for example `Runtime/Debug/AllocCounter.cs`) that returns bytes allocated
   so far, or says plainly that it can't (no fake 0), picking the working source per build: Boehm's total in Mono
   players, the matching source under IL2CPP (IL2CPP's Boehm or `il2cpp_gc_*`, whatever the census shows works),
   and the editor's own. It must not allocate itself, and must be IL2CPP-safe (no reflection the linker can strip).
3. **Move every user onto it**: the bench's `gc_alloc_kb_per_frame`, `FpsHud`, `EffectsRuntime`, the self-tests
   above, `LookTest` and `Spoils3DSelfTest` (drop their copies). Where a source isn't available, the report line
   says "allocation: not measurable in this build", never 0. Keep `PcMenuMeasurements`' collector-off window only if
   the census shows it measures something the counter can't; say which.
4. **Prove it**: the hidden planted-allocation self-test (for example `--selftest-alloc-counter`) passes in the
   Mono player and, if a production build fits in the lane's time, the IL2CPP player; an EditMode test covers the
   helper's "not measurable" path. Then measure one real number with it: the results screen's per-frame allocation
   (B107 follow-up 1, `--drops-3d-cost`), and put it in the report.
5. **`--shot` with `--loadpack`.** Find why the picture is black (the shot is taken before the loaded room is drawn,
   or the load's fade is still up, or a camera is missing) and fix the cause, so a shot waits for the same "room
   drawn" condition a `--devsave` shot waits for. Check it with a developer save turned into a pack if the code allows
   (never an owner save): the picture must show the room.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode '<your filter>'` with the helper's tests. If you change
  `GameHost` or `Boot`, run the full EditMode suite once.
- On the boxes (`tools/xleft.sh`, x-boss hidden or x-left): the planted-allocation self-test PASSES with the planted
  number (within a few percent) in the Mono player; `--bench` prints a real `gc_alloc_kb_per_frame` (or "not
  measurable"); the release checks still pass; one `--shot --loadpack` picture shows the room.
- `tools/xleft.sh sweep 7 15 27` stays exact.

## When done

Write `.scratch/alloc-counter/REPORT.md` in the worktree, first line `ready <sha>`: the census table (method × build
→ real or not, with the planted numbers), the helper, every file moved onto it, the results-screen number, the
`--shot --loadpack` cause and fix, and the test totals. Commit it with `git add -f` as the last commit, clean your run
folders on both boxes, and stop.
