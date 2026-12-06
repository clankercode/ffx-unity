review il2cpp: land with follow-ups
fef09b7f

# Review of B78 il2cpp (Opus high)

Reviewed `git diff ffxu-dev...fef09b7f` (lane head; report 9afd60cc). Fixes are on top: a429b318 and 11882391.

## Findings

1. **Serious, fixed in a429b318: the IL2CPP build only worked by accident.**
   - Repro: on a clean manifest the build fails with 30 errors (`.scratch/il2cpp-toolchain/bin/clang++: not found`;
     `review/build-il2cpp.log`).
   - Cause: the lane's passing builds had `com.unity.toolchain.linux-x86_64-linux` and `com.unity.sdk.linux-x86_64`
     1.1.1 resolved in the worktree's `Library/PackageCache`. They leaked from the editor's auto-install. Those
     packages unpacked the LLVM 15.0.6 and glibc 2.35 payloads into `~/.local/share/unity3d/cache/sysroots` (11:48).
   - The REPORT's "Unity's public artifact server" route doesn't exist. Bee doesn't download them; only the two
     packages (Hub sign-in) do.
   - Fix:
     - `Il2CppHostToolchain.cs` now has a target sysroot class and a host toolchain class that point at the cached
       payloads, with the toolchain package's linker flags (`-fuse-ld=<its ld.lld> -static-libstdc++`).
     - `unity.sh il2cpp_host_toolchain` checks that `clang++`, `ld.lld` and the sysroot are in the cache
       (`UNITY_SYSROOT_CACHE` / `XDG_DATA_HOME` respected) and stops with a message when they're missing.
     - Both are still inert unless `FFXU_IL2CPP_TOOLCHAIN` is set (il2cpp builds only).
   - After the fix, from a clean manifest:
     - the build passes (851 s cold compile, 1445 Tundra items);
     - `GameAssembly.so` needs GLIBC_2.34 and has no libstdc++ dependency;
     - the player is 254 MB, and the 1.8 GB of symbols moved out of it.
   - The docs "Needs" bullet now says where the payloads come from and how a new machine gets them.
2. **Medium, fixed in 11882391: `ProjectSettings.asset` left changed after an IL2CPP build.**
   - Repro: after a successful build, `git status` showed explicit `il2cppCompilerConfiguration: Standalone: 1` and
     `managedStrippingLevel: Standalone: 0` lines, plus `preloadedAssets` gaining InputSystem_Actions.
   - An editor killed mid-build would leave the project on IL2CPP, and the next Mono build or release would inherit it.
   - Fix: `unity.sh` copies the file before an il2cpp build and puts it back in an EXIT trap. Mono builds don't touch
     it. Docs gained a "Settings" bullet.
3. **Checked, no change needed:**
   - Mono path:
     - with `FFXU_BACKEND` unset, `unity.sh` build, check and test run the same commands, environment, lock and build
       slots as ffxu-dev;
     - `UNITY_DISABLE_LINUX_AUTO_TOOLCHAIN_INSTALLATION=1` is exported for every run;
     - `BackendForThisBuild` is a no-op for Mono;
     - Packages/ stayed clean after every review run.
   - `FfxGame.WithProgress`:
     - Native `import_all` reports from 4 `std::thread::scope` threads under a mutex, all joined before it returns.
     - The lock serialises a second caller; re-entry on the same thread is safe (Monitor is re-entrant and the
       previous delegate is restored).
     - The static field keeps the thunk alive.
   - No other instance delegates go to native code. Nothing in `Runtime/` uses `Reflection.Emit`, `dynamic` or
     `Expression.Compile`. PcMenuJit's reflection fails soft under AOT (its exceptions are caught).
   - `link.xml` keeps what is needed:
     - MoonSharp interop by reflection and Newtonsoft.Json are kept;
     - the FFXU assemblies are kept, which covers [RuntimeInitializeOnLoadMethod] entry points like FFXU.Shadow;
     - `FFXU.Game.*` uses no reflection.
     - It keeps whole assemblies, so it is not minimal, but the cost is small (+80 MB player, most of it libil2cpp
       and metadata).

## Re-run numbers (head 11882391, Classic Besaid, the report's command)

x-left `--exclusive`, 1861×1024, GPU others 0.5% mean / ≤1.0%. Work is main-thread work minus present waits, in ms.

| Run | fps | Work mean / p95 / p99 | Update frames mean / p99 | Between frames mean / p99 | Render mean / p99 | GPU mean / p99 |
|---|---|---|---|---|---|---|
| Mono r1 | 333 | 2.74 / 4.08 / 4.39 | 4.09 / 5.22 | 2.61 / 3.49 | 0.71 / 1.07 | 1.85 / 1.89 |
| Mono r2 | 331 | 2.76 / 4.10 / 4.44 | 4.12 / 4.85 | 2.63 / 3.41 | 0.71 / 1.03 | 1.85 / 1.88 |
| IL2CPP r1 | 356 | 2.56 / 3.50 / 3.87 | 3.56 / 4.76 | 2.47 / 3.24 | 0.68 / 1.01 | 1.82 / 1.89 |
| IL2CPP r2 | 358 | 2.55 / 3.49 / 3.87 | 3.55 / 4.73 | 2.46 / 3.27 | 0.67 / 1.05 | 1.82 / 1.90 |

- **IL2CPP vs Mono:**
  - fps +8% (357 vs 332);
  - work mean −7% (2.55 vs 2.75), p95 −15% (3.50 vs 4.09), p99 −12% (3.87 vs 4.42);
  - update frames −13%;
  - render thread and GPU flat.
- **The direction agrees with the report; the size doesn't.** The report's Classic Besaid row (+21% fps, −39% p99
  work) was measured at a95378a2, before B76 fx-capture-cost and B77 pose-cost, when Mono ran 268 fps.
- Those two lanes removed most of the managed per-frame work that IL2CPP sped up. The gain at head is about a third
  of the report's.
- The lane's raw JSON matches its own table.

## Checks

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test` (Mono EditMode):
  - Run 1: 1393 total, 1384 passed, 2 failed, 7 skipped. The failures are outside the lane:
    - `ShadowRuleTests` line 177 (`ChangesPipeline`, `LiveLook.Classic` static);
    - `IntroFireTests` line 429 (HiddenCards 0 vs 3);
    - both look like static state left by test order.
  - Rerun (after the IL2CPP rebuild, same head): 1393 total, 1386 passed, **0 failed**, 7 skipped.
- Mono build: Succeeded.
- Sweep `tools/xleft.sh sweep 7 15 27` on the Mono player: PASS, exact.
  - 3/3 self-checks PASS, 3 exact map/update matches, 3/3 within 12/255.
  - Median / worst mean RGB difference 6.908 / 9.355.
- IL2CPP build (clean manifest, after a429b318): Succeeded, 851 s cold. Rebuild with the 11882391 trap: Succeeded; Unity ran about 30 s (warm Library/Bee, after a 75-min wait for a slot), and `git status` afterwards showed no `ProjectSettings.asset` change (only the usual resaved `Settings/*.asset`, restored).
- IL2CPP smoke on x-boss, `--selftest-devsave --devsave=7`: PASS (map 70, /map/bsil/bsil00/).
- IL2CPP Lua mods self-test (`--selftest-mods=<box>/samples-mods --devsave=7`, x-left hidden): PASS.
  - panel updates 73-75;
  - edit shown in 0.92 s;
  - toasts "Battle 1 starts" / "over in 15.3 s".
- Settings assets that Unity resaved were restored before each commit, and Packages/ stayed clean.
- Run folders `il2cpp-review-mono` and `il2cpp-review-il2cpp` on x-left and x-boss were cleaned, and the local
  players removed.

## Release readiness (the report's six steps)

1. **Build:** right. The cold compile is about 14 min per new tree or mirror (851 s here).
2. **Publish:** incomplete.
   - release.sh's rsync excludes only `*_BurstDebugInformation_DoNotShip`.
   - unity.sh already moves `*_BackUpThisFolder_ButDontShipItWithYourGame` out of `linux64/`, but the publish
     should still exclude it in case a failed move leaves it behind.
   - `set -e` exits before the move when the build fails, which leaves the folder in `linux64/`.
   - "Keep the symbols beside the build" doesn't happen today: `tools/clean.sh` deletes `.build/release-NNN`,
     symbols included.
3. **Checks:** right. The smoke checks need no change, and the mods self-test should be added (below).
4. **Code rule:** right.
5. **Machine state:** wrong as written ("fetched on the first build"). It is corrected in the docs: the payloads come
   only from the two packages (Hub sign-in), and unity.sh now refuses the build without them.
6. **Debugging:** right.

## Follow-up: the exact release.sh switch (not applied; the owner decides)

```diff
@@ publish (line 93)
-    rsync -a --exclude '*_BurstDebugInformation_DoNotShip' --exclude '.scratch' "$player/linux64/" "$dest/linux64/"
+    rsync -a --exclude '*_BurstDebugInformation_DoNotShip' --exclude '*_BackUpThisFolder_ButDontShipItWithYourGame' \
+        --exclude '.scratch' "$player/linux64/" "$dest/linux64/"
+    # IL2CPP symbols for crash stacks, kept with the published build (outside linux64/, so ffx.sh and zips skip them)
+    [[ -d $player/linux64-il2cpp-symbols ]] && cp -a -- "$player/linux64-il2cpp-symbols" "$dest/il2cpp-symbols"
@@ build (lines 244 and 247)
-if ! tools/unity.sh build linux64 >> "$log" 2>&1; then
+if ! FFXU_BACKEND=il2cpp tools/unity.sh build linux64 >> "$log" 2>&1; then
 ...
-    tools/unity.sh build linux64 >> "$log" 2>&1 || fail unity linux64
+    FFXU_BACKEND=il2cpp tools/unity.sh build linux64 >> "$log" 2>&1 || fail unity linux64
@@ checks array (lines 132-135): add the Lua mods self-test (MoonSharp is the part most at risk under AOT)
+    "mods|x-boss|--selftest-mods=$box/samples-mods --devsave=7 --language=en --assume-focus"
@@ after the box sync: copy the samples the mods check loads
+    rsync -a --delete samples/mods/ "$(tools/xleft.sh --host x-boss dir)/samples-mods/"
```

- The post-publish check at line 114 already catches `*DoNotShip*`. Widen it to `*DontShip*` so the IL2CPP folder is
  caught too.
- If the symbols are kept elsewhere instead (for example `$progress/.symbols/NNN`, 1.8 GB per build), prune them as
  clean.sh does the builds.
- Preconditions on the release machine:
  - the IL2CPP module and the cached payloads (unity.sh refuses without them);
  - the release tree's `Library/Bee` kept, so a release build is an incremental minute rather than 14 min.
- `tools/xleft.sh` dates the player by `FFXUnity_Data/Managed/FFXU.Runtime.dll`, which an IL2CPP player doesn't have:
  - the sync stamp becomes 0;
  - "newer player than the box" never warns.
  - Fix: fall back to `GameAssembly.so`.
  - B105 build-speed owns xleft.sh and release.sh now, so both changes belong there.
- A failed IL2CPP build leaves the symbols folder inside `linux64/`. The rsync exclude above covers publishing; a
  sync of that player would copy 1.8 GB.
