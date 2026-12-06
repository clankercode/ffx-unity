ready 3d6921b1
# B105 build-speed

## Steps and commits
- Lock log/holders `9ba570e7`; quick no-slot check `33c7a353`; scripts-only reuse `e39a8253`; warm worktree Library `24a31927`; small-job queueing `291590f6`; docs `9b0e90e1`.
- Hardening/review fixes: `7996a331`, `5cb85f33`, `59889f5b`, `8bc9c2e3`, `2a5a4973`, `6f0391c4`, `95a2d4bb`, `e3dec13e`, `753d12e7`, `9e1483c4`, `04827c94`, `d0cb207c`, `4340d7a4`, `2084db82`, `cfd0ff76`, `deb32d3b`, `3d6921b1`.
- Step markers: `8178c258` (1), `fb590179` (2), `b87417bb` (4), `65926c49` (5), `164376ba` (6), `941a7dbf` (7), `3b97dc83` (8). Integration merges: `f88a4ffc`, `f4769c00`, `fe7f1b5a`.

## Measured gains and costs
- `tools/unity.sh check`: 15 projects, 21 s, no build/Unity slot (`verify-unity-check-final.status`). The queued forced-editor baseline was 6:10.13 (`verify-baseline-editor.log`), not a clean like-for-like compiler comparison.
- Full warm Linux player: 63 s (`verify-build-full-finish.status`); earlier cold/queued baseline 7:42.10. Scripts-only: 24 s, 11 assemblies compiled in 23 s (`verify-scripts-only-fixed-2.*`): about 39 s saved (2.6x), no build/Unity slot. Its unsafe 3.11 s predecessor is not claimed.
- x-boss sync: initial 61,896,563 bytes/0.74 s; final delta 10,754 bytes/0.32 s; player size 179,733,903 bytes. Native build cost 143 s including queue/another checkout, rustc 14.83 s; install passed.
- This lane's logged lock waits: 23, median 0 s, p95 154 s, worst 716 s; 21 holds, median 23 s, p95/worst 369 s. Warm-Library seeding has functional test coverage, but no comparable cold/warm first-check timings were recorded.

## Verification
- All five shell tests PASS (`verify-shell-tests-final.log`): build locks, quick check, scripts-only, worktree seed, and tmc exit-75 retry. `bash -n` over the tools shell scripts and `python3 -I tools/check-privacy.py` passed. No C# changed, so targeted/full EditMode suites were not run.
- Exact player defines were captured for 46 assemblies; FFXU.Runtime had 120, without UNITY_EDITOR. AssemblyRef scans found zero UnityEditor references in `Temp/player-bin/FFXU.Runtime.dll`, all 11 rebuilt DLLs, and all 150 player Managed DLLs (`verify-assemblyrefs-final.log`).
- `tools/xleft.sh --host x-boss run --headless --timeout 150 -- --selftest-devsave --devsave=7 --assume-focus`: exit 0, `ffx selftest: PASS` (`.scratch/xleft/20261206-175824-2097496.log`).
- `git log HEAD..ffxu-dev` is empty; no fetch/push occurred. Both boxes' lane run folders were cleaned (`verify-clean-xleft.log`, `verify-clean-xboss.log`). Evidence logs are retained under `.scratch/build-speed/`; `.scratch/build-speed/unity-baseline.sh` remains uncommitted.

## Remaining work
- Isolate release native steps from lanes' shared Cargo target (or hold its lock): release 064 try 1 passed 292 unit tests, then its doctest lost a B95-rebuilt `ffx_import` rlib.
- Check `tools/unity.sh` arguments before taking a build slot, so no-argument invocation prints usage immediately.
- Let a full player build regenerate/verify csproj coverage in the same editor session. Persistent warm editors were not adopted: no memory-safe measured win was established.
