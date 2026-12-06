review build-speed: land with follow-ups
e064eda5

# Review of B105 build-speed, steps 2-8 (Opus high), up to e47c5d77

I reviewed `git diff ffxu-dev...e47c5d77` against the brief, RULES and REVIEW.md. That covers:
- step 2, the quick check (33c7a353)
- step 4, scripts-only players (e39a8253)
- step 5, the warm Library seed (24a31927)
- step 6, small-job queueing (291590f6)
- steps 7-8, player defines and csproj coverage (d0cb207c, 4340d7a4, 2084db82, cfd0ff76, 3d6921b1)
- the hardening commits (5cb85f33, 8bc9c2e3, 59889f5b, 2a5a4973, 6f0391c4, 95a2d4bb, e3dec13e, 753d12e7, 9e1483c4,
  04827c94)

The fixes are on `lane/review-build-speed`, one commit each. My first round (deb32d3b..1e9320b9, at base 65926c49) was
overwritten when I merged e47c5d77 (d971501d) and took the lane's side. I re-applied each fix to the step-8 code as
ae5bfb04, f85291dd, b2c6afe5, 46a173c4, e58267cd and a8b14b9c, then merged ffxu-dev 7c41464e (e064eda5, 3 build slots).

## Verdict

Land with the review fixes:
- Step 2's quick check, step 5's seed, step 6's queue and the "up to date" player reuse are safe with fixes 2-6.
- Step 4/8's DLL patching is unsafe, even with step 8's player defines. Fix 1 switches it off by default and keeps it
  only behind `FFXU_UNITY_PATCH_DLLS=1`, which prints a warning. A C#-only change now makes a full player build, as before
  B105.
- The follow-ups, including REPORT.md's three "Remaining work" items, are improvements, not blockers.

## Findings

1. **Critical: a scripts-only player looks right but does not run new startup code**
   (`tools/unity.sh:689` `try_scripts_only_build`, steps 4 and 8). Fixed in a8b14b9c (deb32d3b for step 4).
   - Step 4 (65926c49) copied editor-built DLLs into the player. Kiro's own x-boss smoke at 16:57 failed: "Could not
     load file or assembly 'UnityEditor.CoreModule'".
   - Step 8 builds with the recorded player defines, but a `dotnet` compile is still not Unity's player compile:
     - Unity's IL post-processing rewrites FFXU.Runtime.dll (Bee 3186688 → shipped 3176960 bytes). It adds
       `__JobReflectionRegistrationOutput__*` for the Burst `ComputeLocalsJob` (PoseJobs.cs), which
       RuntimeInitializeOnLoads.json names.
     - The full build writes RuntimeInitializeOnLoads.json and ScriptingAssemblies.json from the compiled code. A
       DLL copy leaves both as they were. 101 Runtime files use `[RuntimeInitializeOnLoadMethod]`.
   - Repro on e47c5d77 (worktree rv-seed):
     - I added `[RuntimeInitializeOnLoadMethod] ReviewProbe()` to HostMemoryWatch.cs and ran `build linux64
       --scripts-only`. It reported "Succeeded (scripts-only: 11 managed DLLs updated)" in 33 s.
     - The patched FFXU.Runtime.dll contains ReviewProbe and has lost the job registration class (0 copies, against
       1 in the full build).
     - RuntimeInitializeOnLoads.json is byte-identical to the full build's (138 entries, no ReviewProbe).
     - On x-boss the devsave-7 selftest still says **PASS**, but `REVIEW-PROBE` is never logged. The smoke test cannot
       catch this; Kiro's step-8 PASS added no startup method.
   - Fix: patching is off unless `FFXU_UNITY_PATCH_DLLS=1`, which prints a warning. The tests cover default-off (no
     compile, player untouched) and the opt-in path. `docs/dev-tools.md` is updated.
2. **Medium: C# edited during a build is recorded as built** (`tools/unity.sh:863`, from e3dec13e). Fixed in a8b14b9c.
   - On a live project the player state's C# hash was read after the editor ran. A lane that edits C# while its build
     runs (RULES: never sit waiting) would get "up to date" on the next build and keep the old player.
   - Found by reading the code; I did not reproduce it live.
   - Fix: the C# hash is taken before the editor starts (Unity never re-saves .cs files). The settings hash stays
     post-build.
3. **High: the quick check passes a broken file that keeps an old time** (`tools/unity.sh:380`). Fixed in ae5bfb04
   (first 708dcc5b).
   - MSBuild skips sources by mtime, and the HEAD copy, `rsync -a` and `cp -a` all keep old times.
   - Repro with the real `quick_check` on a toy project: a broken A.cs with an older mtime gave exit 0 ("compile ok")
     before the fix and exit 1 (CS1525) after.
   - Fix: input hashes are recorded after a good build, and any changed file is touched before the next one. Test 6
     in test_unity_quickcheck.sh.
4. **Medium: a project without its Library gets false compile errors and no fallback** (`tools/unity.sh:360`). Fixed in
   f85291dd (first 95eef227).
   - `wt.sh` seeds the project files even when the Library seed was skipped.
   - Repro: a missing HintPath gave exit 1 (CS0246) before the fix; after it, exit 75 and the check falls back to the
     editor.
   - Fix: `project_files_current` requires every HintPath to exist (40 ms). Test 7.
5. **Medium: an interrupted Library seed leaves a partial Library** that the next run takes as seeded.
   - Where: the `sync_mirror` seed (`tools/unity.sh:70`) and the `wt.sh` seed (`tools/wt.sh:36`).
   - Fixed in b2c6afe5 (the `unity.sh` part) and e1e85796 (the `wt.sh` part).
   - Fix: copy beside the Library, then `mv -T` it into place when the copy is complete.
6. **Medium: the player's "up to date" key missed settings and the backend** (`tools/unity.sh:569`, `:615`). Fixed in
   46a173c4 (first 0dd60e6f).
   - The key read only ProjectSettings.asset, so a Quality, Graphics, EditorBuildSettings, Tag or Input change kept the
     old player.
   - An `FFXU_BACKEND=il2cpp` player was recorded as Mono, because ProjectSettings stays Mono under B78.
   - Fix: hash every file in ProjectSettings/ and record `ffxu-backend`. Test added.
7. **Medium: an interrupted box sync leaves a cut-short file** (`tools/xleft.sh:94`, `--partial`). Fixed in e58267cd
   (first 1e9320b9).
   - Repro: a 300 MB file was left at 39,845,888 bytes, and player.synced still named the old build.
   - Fix: `--partial-dir` with `--delay-updates` and `--delete-after`.
   - Retest: when interrupted the old file stays; a rerun gives an identical copy.

Verified OK:
- **Locks.** The light lock is dropped before the heavy fallback, and editor paths take build → unity → light. The
  quick path takes no slot and runs in the slice (~200 MB). The EXIT trap still chains `build_lock_exit`, and releases
  are logged.
- **Small-job tickets.** They are removed on exit, and stale ones are dropped by PID and start time.
- **Seeding.** A seed takes a shared non-blocking lock on the main mirror's unity.lock: two seeds at once are fine, and
  a seed is skipped while the main editor writes. A Library from another Unity version is re-imported, never broken.
- **csproj.** No absolute mirror paths. Step 8 rejects any player DLL that references UnityEditor, and any FFXU
  assembly the quick build did not produce.
- **release.sh** always makes a full build (`FFXU_UNITY_SOURCE=head`).
- **REPORT item 2 is done at e47c5d77.** `tools/unity.sh` with no arguments prints usage at once and takes no slot.

Follow-ups (not blockers):
- **Item 1 in REPORT:** keep the release's native steps off the lanes' shared Cargo target, or have them hold its
  lock.
- **Item 3 in REPORT:** a full player build does not regenerate or stamp the csproj files.
  - A new worktree has no project stamp, so the quick check and "up to date" both fall back until
    `tools/unity.sh csproj` runs (61 s here).
  - `wt.sh` seeded no project files because the main mirror has no stamp.
- **Editor re-saves break "up to date" on a live project.** Any editor job (here `csproj`) re-saves settings assets,
  so the next `build linux64` made a full build (100 s) instead of "up to date". Ignore Unity's re-save churn in
  the key, or re-stamp after every editor job.
- **`#if !UNITY_EDITOR` code is checked only by a player build.** The quick check and CompileAll both compile with
  editor defines.
- **Patching done properly.** If scripts-only patching is wanted back, it needs Unity's own pipeline: IL post-processing
  plus the RuntimeInitializeOnLoads/ScriptingAssemblies/Burst outputs, for example a warm editor's
  `BuildOptions.BuildScriptsOnly`. A `dotnet` compile cannot do it.
- **Step 6 starvation.** A steady stream of filtered tests could hold ordinary builds back indefinitely. Consider an
  age cap.
- **Holder list.** It shows an inherited-fd `sleep 60` as a "holder from before lock logging" (cosmetic).

## Release builds: a faster path for C#-only changes? (lead's question, owner rule 18:26)

Short answer: **no safe one-line change; follow-up only.** Frequent builds stay Mono, as they already are.

- **B105's scripts-only path must not be used by `tools/release.sh`.** It is exactly finding 1: new
  `[RuntimeInitializeOnLoadMethod]`s and the Burst job registration go missing, and the devsave selftest still says
  PASS. A published progress build could quietly lose startup code. `release.sh` sets `FFXU_UNITY_SOURCE=head`, so it
  always makes a full build; leave it so.
- **The saving would be small anyway.** Step times from `.scratch/release-NNN.log` ("== step times"):

  | release | EditMode | linux64 | x-boss/x-left checks | total |
  |---|---|---|---|---|
  | 065 | 0:44 | 0:49 | 6:33 | 8:12 |
  | 066 | 0:35 | 0:53 | 3:04 | 4:53 |
  | 067 | 0:49 | 5:10 | 2:54 | 9:00 |

  With a warm release mirror Unity's script compile is ~1 s (0.92 s in 067) and the whole linux64 step ~50 s. A perfect
  C#-only shortcut saves at most ~30-40 s of a 5-9 minute release. The checks dominate.
- **067's 5:10 was shaders, not C#.** B104 changed `SeeThrough.hlsl`, which many FFXU shaders include; the build
  recompiled 62 shader passes with no cache hits (`FFXU/Flora/MossMap` passes ~64-67 s each, `FFXU/Foliage/Map` ~37 s;
  495 s of pass time in parallel). A C#-only release never pays this, and no scripts-only path would help here.
- **Faster safe options, if wanted** (none is one line):
  1. Unity's own `BuildOptions.BuildScriptsOnly` in the same warm release mirror: Unity runs its IL post-processing and
     rewrites RuntimeInitializeOnLoads.json/ScriptingAssemblies.json. It needs a `BuildChecks.BuildLinux64ScriptsOnly`
     entry, a guard that only C# changed since the last full release build (same rule as the player state key: ProjectSettings,
     Packages, assets, shaders, Unity version, backend), and a verification run first: add a probe startup method, diff
     RuntimeInitializeOnLoads.json against a full build, and see the probe logged on x-boss. Expected gain ~20-40 s.
  2. Cut the checks instead (the 3-6.5 min). They already run at once (3 on x-left, the walk on x-boss), so the
     longest one sets the time: 065's x-boss walk took 6:21. Shorten or split that walk self-test.
  3. EditMode is already skipped when the same tree passed (`editmode_decide`); landing post-checks could stamp it more
     often so releases hit the skip.
  4. Keep the release mirror warm (it is: 066/067 compile in ~1 s) and avoid releasing right after a shared `.hlsl`
     change when time matters, or pre-warm the shader cache in the post-land check.

## Measured

Quick check vs the editor check, review head with fixes, this worktree, `FFXU_BUILD_SLOTS=3`, x-boss busy with other
lanes:

| case | quick (no slot) | editor (`FFXU_UNITY_CHECK_MODE=editor`) |
|---|---|---|
| unchanged | 24.4 s (15 projects, 23 s); again 3.9 s | 72.0 s wall: slot wait 34 s, editor 37 s |
| one-line C# change | 23.6 s | 62.4 s wall: wait 30 s, editor 31 s |
| broken line | 11.3 s, exit 1, CS1525 | 18.4 s, exit 1, same CS1525 |

- **Restored, quick:** 20.3 s.
- **After merging ffxu-dev:** the quick check found the new C# with no stamp and fell back to the editor (58 s,
  compile ok).
- **Slot waits, lock log 15:48-18:25:** 160 build.lock acquisitions; wait median 47 s, p90 456 s, max 1094 s. The
  quick check skips that wait entirely.

New worktree's first editor check, with and without the seed:

| | cold (no seed) | seeded |
|---|---|---|
| imports | 4797 ("Rebuilding Library") | 6 |
| slot wait | 246 s | 154 s |
| editor time | 95 s | 98 s |
| disk | 2.3 GB | +283 MiB |

- `wt.sh new` with the seed took 14.6 s; the 3.1 GB Library is reflinked on XFS.
- Under load the seed saves disk and imports, not editor time: script compilation took 78 s seeded against 24 s cold.

Player, on e47c5d77 (rv-seed):
- **Builds:** full build 135 s wall; a rebuild without a project stamp is a full build, 29 s.
- **Scripts-only:** 33 s, 11 DLLs, and the result is wrong (finding 1).
- **x-boss sync:** full 179 MB in 1.7 s; unchanged 10.7 KB in 0.2 s; scripts-only patch 4.05 MB in 0.3 s.
- **Selftest:** `--selftest-devsave --devsave=7` PASS on the full player (13.8 s) and on the patched player (70.4 s
  wall), but the patched player never ran the new startup method.

## Checks

- **Shell tests at e064eda5, all PASS:** test_build_locks.sh, test_unity_quickcheck.sh (+ tests 6 and 7),
  test_unity_scripts_only.sh (+ IL2CPP state, + patching off by default), test_wt_seed.sh,
  test_xleft_tmc_retry.sh. Also `bash -n` on every tools/*.sh, and `check-privacy.py` clean.
  - They now test mtime, missing-Library, backend and settings cases.
  - They don't test a real player compile or the Unity startup lists; the x-boss demo above covers that.
- **Unity checks:**
  - `tools/unity.sh check`: quick and full, PASS; broken line FAIL on both, with the same error.
  - `tools/unity.sh test EditMode SaveGuardTests`: 21/21 PASS, 37 s.
  - Final check on the merged head: compile ok.
- **Players, through `tools/xleft.sh` with `FFX_NO_STEAM=1`, `--mute` added by the tool, devsave 7:**
  - Full player build + x-boss selftest: PASS.
  - Scripts-only player build + x-boss selftest: PASS, with the missing startup method shown above.
- **Clean-up:**
  - Test worktree `rv-seed` removed (`tools/wt.sh rm`), branch `lane/rv-seed` deleted.
  - x-boss `ffxu-runs/rv-seed` removed (180 MB); x-left not used.
  - Scratch left: `.scratch/build-speed/rv/` (564 KB of logs and scripts).
  - Settings, ProjectSettings and Packages restored before each commit.
