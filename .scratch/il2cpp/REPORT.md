# B78 il2cpp: an IL2CPP Linux player, Mono vs IL2CPP

Lane `lane/il2cpp`. The players are built from a95378a2 (both backends, same commit, before B76 fx-capture-cost
landed). The lane head merges ffxu-dev at d2d7e471 and later.

## Summary

- **It builds without a sign-in.** It uses Unity's own pinned LLVM 15 and glibc 2.35 sysroot, downloaded from Unity's
  public artifact server.
- **It runs everything we check.**
- **It is clearly faster on the CPU:**
  - update frames: −27% to −44%;
  - main-thread work p99: −23% to −43%;
  - fps: +17% to +24%.
- **GPU and render-thread time are the same.**
- **Costs:**
  - player: +80 MB (251 vs 171 MB);
  - peak memory: +30 MB;
  - first build: a 13-minute C++ compile, and about 33 s after that.
- **Recommendation:** worth switching release.sh's Linux player once the points below are dealt with. Not yet for
  Windows.

## What it took

1. **Module.**
   - `unity --non-interactive install-modules --editor-version 6000.3.29f1 -m linux-il2cpp`.
   - It needed no login.
   - Log: `.scratch/il2cpp/module-install.log`.
2. **Build switch** (03eed6c3).
   - `FFXU_BACKEND=il2cpp tools/unity.sh build linux64` builds one player with IL2CPP (Release C++, Minimal stripping).
   - `BuildChecks.BackendForThisBuild` sets the backend for that build and puts Mono back afterwards (the
     ProjectSettings are saved unchanged), so other builds and `tools/release.sh` stay Mono.
   - `unity.sh` refuses `il2cpp` for win64 and refuses unknown values.
   - The 1.8 GB symbols folder Unity writes beside the player is moved to `$FFXU_PLAYER_DIR/linux64-il2cpp-symbols`, so
     a sync doesn't copy it.
3. **No sysroot packages** (a95378a2).
   - Unity's Linux IL2CPP build first checks for `com.unity.toolchain.linux-x86_64-linux` and
     `com.unity.sdk.linux-x86_64`. Package Manager refused to download them ("You are not signed in").
   - That check only looks for `UnityEditor.Sysroot` subclasses. `Assets/FFXU/Editor/Il2CppHostToolchain.cs` adds two
     classes, inert unless `FFXU_IL2CPP_TOOLCHAIN` is set, and `unity.sh` sets it only for il2cpp builds.
   - The compile then uses what IL2CPP's build (Bee) downloads itself from Unity's public artifact server into
     `~/.local/share/unity3d/cache/sysroots` (1.5 GB): LLVM 15.0.6 and a glibc 2.35 sysroot.
   - That LLVM's `ld.lld` needs `libxml2.so.2`, but Ubuntu 26.04 has only `libxml2.so.16`.
     `unity.sh il2cpp_host_toolchain` puts a symlink in `.scratch/il2cpp-toolchain/lib` and puts that folder on
     `LD_LIBRARY_PATH`. lld only links to the library; it reads no XML.
   - The system clang 21 (option 2's idea) wasn't needed: Bee ignores toolchain paths and uses its pinned one.
4. **Packages leak** (316a06e3, landed early as daa1e752).
   - Installing the module also turned on the editor's "automatic toolchain installation". It added both packages to
     every project's manifest on editor start once the Hub was signed in.
   - `unity.sh` now exports `UNITY_DISABLE_LINUX_AUTO_TOOLCHAIN_INSTALLATION=1` (Unity's own switch).
   - The owner's interactive editor needs the Project Settings › Toolchain Management (Standalone Linux) tick turned
     off instead.
5. **Docs:** a `docs/dev-tools.md` section, "An IL2CPP player" (b47fa072).

## What broke and the fixes

- **Native callback with an instance delegate.**
  - `FfxGame.ImportClassicForSetup` and `CheckInstallation` passed `progress.Report` (an instance method) to native
    code. IL2CPP can only marshal static methods marked `[AOT.MonoPInvokeCallback]`.
  - Fix: a static thunk, `ForwardProgress`, forwards to the caller's delegate, which is kept in a static under a lock
    (`FfxGame.WithProgress`).
  - Every other delegate handed to native code was already static.
- **Reflection under stripping.**
  - `Assets/link.xml` keeps FFXU.Api, FFXU.Gd, FFXU.Interop, FFXU.Runtime, FFXU.Modding, MoonSharp.Interpreter and
    Newtonsoft.Json whole. They reach their own types by reflection: Lua interop, JSON rows, StateOverlay's dump,
    PcMenuJit lookups.
  - With Minimal stripping, nothing failed even before this. It is there so a stricter level can't break mods.
- **MoonSharp:** it works under IL2CPP. The mods self-test passes, Lua edits apply and the battle toasts fire.
- **Nothing else** showed up in the logs. There are no managed exceptions in the smoke log.

## Mono vs IL2CPP (x-left, `--exclusive`, B71 `--bench`)

Setup:

- Players: x-left, Radeon 8060S, Vulkan, borderless window, 1861×1024 for all 16 runs.
- Runs: two rounds, interleaved Mono then IL2CPP per scene, each under 170 s.
- Box during the runs: other GPU use 0.5% on average and 1.0% at most; 1-minute load 2.6-5.6.
- Figures are in ms and are the means of the two rounds.

"Work" is main-thread player-loop work minus the present wait (`main_work_minus_present_wait`). "Update frames" is
that work on frames where the game updated.

| Scene | Backend | fps | Work mean / p95 / p99 | Update frames mean / p99 | Between frames mean / p99 | Render mean / p99 | GPU mean / p99 |
|---|---|---|---|---|---|---|---|
| Classic Besaid (save 7) | Mono | 268 | 3.48 / 7.57 / 8.25 | 7.43 / 8.73 | 2.98 / 4.10 | 0.71 / 1.11 | 1.85 / 1.89 |
| Classic Besaid (save 7) | IL2CPP | 326 | 2.86 / 4.25 / 5.03 | 4.27 / 5.93 | 2.72 / 4.19 | 0.66 / 1.14 | 1.84 / 1.87 |
| Classic kami01 (save 52) | Mono | 246 | 3.86 / 7.43 / 7.94 | 7.33 / 8.65 | 3.38 / 4.44 | 0.61 / 0.98 | 1.27 / 1.31 |
| Classic kami01 (save 52) | IL2CPP | 304 | 3.09 / 4.17 / 4.78 | 4.22 / 5.63 | 2.97 / 3.95 | 0.60 / 0.97 | 1.27 / 1.31 |
| Remastered Besaid | Mono | 235 | 3.95 / 8.53 / 9.60 | 8.35 / 10.60 | 3.31 / 4.78 | 0.84 / 1.37 | 2.83 / 3.80 |
| Remastered Besaid | IL2CPP | 277 | 3.33 / 4.73 / 5.48 | 4.67 / 6.26 | 3.16 / 4.57 | 0.81 / 1.31 | 2.47* / 3.92 |
| Battle (Classic) | Mono | 326 | 2.82 / 3.94 / 4.33 | 3.95 / 5.21 | 2.70 / 3.59 | 0.76 / 1.18 | 1.77 / 1.79 |
| Battle (Classic) | IL2CPP | 382 | 2.39 / 2.96 / 3.34 | 2.90 / 3.98 | 2.35 / 3.14 | 0.72 / 1.08 | 1.71 / 1.80 |

\* Round 1 only: round 2's GPU mean holds one broken timer sample (1886604.88 ms). Its p95/p99 are 3.90/3.93.

Change, IL2CPP against Mono:

| Scene | Work mean | Work p99 | Update frames mean | Update frames p99 | fps |
|---|---|---|---|---|---|
| Classic Besaid | 3.48 → 2.86 (−18%) | 8.25 → 5.03 (−39%) | 7.43 → 4.27 (−43%) | 8.73 → 5.93 (−32%) | 268 → 326 (+21%) |
| Classic kami01 | 3.86 → 3.09 (−20%) | 7.94 → 4.78 (−40%) | 7.33 → 4.22 (−42%) | 8.65 → 5.63 (−35%) | 246 → 304 (+24%) |
| Remastered Besaid | 3.95 → 3.33 (−16%) | 9.60 → 5.48 (−43%) | 8.35 → 4.67 (−44%) | 10.60 → 6.26 (−41%) | 235 → 277 (+18%) |
| Battle | 2.82 → 2.39 (−15%) | 4.33 → 3.34 (−23%) | 3.95 → 2.90 (−27%) | 5.21 → 3.98 (−24%) | 326 → 382 (+17%) |

The gain is in the managed work on update frames: posing, effect capture, map objects, everything C# does when the
game steps. The work between frames, the render thread and the GPU barely move. That fits: those parts are native
code (Unity, the game's host) under both backends.

Raw data:

- `.scratch/il2cpp/bench/*.json` (B71's report per run);
- `*.log` (the player logs);
- `summary.txt`;
- `bench.sh` (the runner).

## Build time, size, start-up, memory

- **Build time** (this machine, 2 Unity job workers, `nice 15`):
  - IL2CPP first build: 786 s of Bee (the C++ compile; the largest single file took 413 s).
  - IL2CPP rebuild after a small change: 33 s.
  - Mono: 52 s.
- **Player size:**
  - IL2CPP: 251 MB. `GameAssembly.so` is 111 MB and `il2cpp_data` 14 MB; there is no `Managed/` folder.
  - Mono: 171 MB, of which `Managed/` is 37 MB.
  - The IL2CPP symbols, 1.8 GB, are never shipped.
- **glibc:** `GameAssembly.so` needs GLIBC ≤ 2.34 (sysroot 2.35), so it runs on older distributions as well as Mono
  does.
- **Start-up and memory:**
  - Method: hidden x-boss runs of the save 7 smoke. Process start comes from `/proc/PID/stat`, picture times are when
    the line appeared in the player log (polled every 0.2 s), and memory is `VmHWM`.
  - Two good runs per backend; one more Mono run missed the sampler.

  | | First picture (title) | Save 7 self-test PASS | Peak resident |
  |---|---|---|---|
  | Mono | 4.1 / 4.4 s | 5.6 / 5.9 s | 900 / 902 MB |
  | IL2CPP | 3.9 / 3.8 s | 5.6 / 5.5 s | 933 / 932 MB |

  - IL2CPP shows its first picture about 0.4 s sooner, because there is no JIT on the start path.
  - IL2CPP uses about 31 MB more at peak. Its code is all mapped up front, where Mono JIT-compiles only what runs.

## Checks on the IL2CPP player (all PASS)

| Check | Box | Result |
|---|---|---|
| `--selftest-devsave --devsave=7` | x-boss (hidden) | PASS: developer save 7, map=70 level=/map/bsil/bsil00/; no managed exceptions |
| Cameras (`--selftest-ops-cameras=quick`, as release.sh) | x-left | PASS: operations menu, Free, Third and First person, each once |
| Walk after a load (`--selftest-resume-control`, as release.sh) | x-boss | PASS: the leader walked 46.3 units with Up held for 1 s |
| Lua mods self-test | x-boss | PASS: edit shown in 0.70 s; battle toasts "Battle 1 starts" / "over in 14.7 s" |
| `--selftest-effects` | x-boss | PASS: 30 effect draws (28 textured, 6 textures), 15 by id |
| `--selftest-live-look` (unpinned) | x-boss | PASS: switched on the press frame and back |
| `--selftest-live-look --look=classic` / `remastered` | x-boss | PASS: pinned, F7 changed nothing |
| Live-look pictures vs the starts of the pinned runs | local compare | Unpinned press vs Classic start 0.163/255; back vs Remastered start 0.212/255 |
| Sweep `tools/xleft.sh sweep 7 15 27` | x-left | PASS, exact: 3/3 checkpoints matched, 3 exact map/update matches, mean RGB difference 6.9 median / 9.3 worst (within 12/255) |
| 16 bench runs | x-left exclusive | 16/16 PASS |

Repository checks on the lane, after merging ffxu-dev:

- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test`, EditMode: 1388 total, 1381 passed, 0 failed, 7 skipped.
- Packages/ stayed clean after both.

## Recommendation

**Linux progress builds: switch, after these steps.** The CPU gain is large where it matters (update-frame spikes,
−32 to −41% at p99 in the field), and nothing failed. What switching `tools/release.sh` would take:

1. **Build.** Build with `FFXU_BACKEND=il2cpp`.
   - Budget a 13-minute first compile per build tree.
   - Later builds reuse `Library/Bee` (mirrors and the release tree keep it), so a normal release build is about a
     minute.
   - A cold mirror or a `tools/clean.sh` that clears `Library/` pays the 13 minutes again.
2. **Publish.** Ship `GameAssembly.so`. Exclude `*_BackUpThisFolder_ButDontShipItWithYourGame` and the moved symbols
   folder, as is already done for `*_BurstDebugInformation_DoNotShip`. Keep the symbols beside the build for crash
   stacks.
3. **Checks.** release.sh's smoke checks (cameras, devsave 7, Swordplay, walk) all ran on this player, so they need no
   change. Adding the Lua mods self-test to the release checks would be worth it, because MoonSharp is the part most at
   risk under AOT.
4. **Code rule for lanes.** A delegate given to native code must be a static `[AOT.MonoPInvokeCallback]` method, and
   no `System.Reflection.Emit` or other runtime code generation. A Mono-only lane won't notice a break here, so release
   builds should keep the IL2CPP smoke.
5. **Machine state.** Every build machine needs the Linux IL2CPP module, Unity's sysroot cache (fetched on the first
   build, 1.5 GB), and, on a distribution without libxml2.so.2, `unity.sh`'s link (automatic).
6. **Debugging.** A managed exception's stack trace has no line numbers in a Release IL2CPP player. Developer runs can
   stay Mono, because the switch is per build.

**Windows: not now.**

- An IL2CPP Windows player has to be built on Windows: Unity can't cross-compile IL2CPP to Windows from Linux.
- That means a Windows build machine with Visual Studio's C++ tools.
- The same callback and link.xml work applies; it is done.

**Licences (THIRD-PARTY-NOTICES).**

- The sysroot Unity downloads holds glibc's (LGPL) headers and libraries. They are used only to compile and link;
  `GameAssembly.so` links dynamically to the user's own glibc, as every Linux program does.
- Nothing from the sysroot or LLVM is in the repository or in the player.
- The IL2CPP runtime (libil2cpp) is Unity's, under the Unity licence like UnityPlayer.so.
- No THIRD-PARTY-NOTICES entry is needed.

## Leftovers and notes

- **Unity cache:** `~/.local/share/unity3d/cache/sysroots` (1.5 GB, Unity's cache) now holds the pinned LLVM and
  sysroot. It is kept for the next IL2CPP build.
- **Local builds:** `.build/player-il2cpp` (251 MB plus the 1.8 GB symbols) and `.build/player-mono` were removed at
  the end of the lane.
- **Run folders:** the boxes' folders `il2cpp` and `il2cpp-mono` (x-left and x-boss) were cleaned.
- **Window size:** `--size 1920x1080 --fullscreen=borderless` came out 1861×1024 on x-left. All 16 runs used the same
  size, so the comparison holds; the absolute fps aren't comparable with B71's 1920×1080 table.
- **Hub sign-in:** the Hub sign-in was never used by this lane's build. The packages route was not tried, because the
  public-toolchain route worked.
