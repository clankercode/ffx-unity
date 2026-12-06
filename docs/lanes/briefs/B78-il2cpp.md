# Lane B78 `il2cpp`: an IL2CPP trial for the Linux player

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An Opus lane, high.

## Why

FFXU must hold its frame rate (REQUIREMENTS: above 100 fps everywhere; 160 fps Classic on the owner's machine) and
the 1% low is the miss. B71 `frame-audit` (`docs/performance.md`, "Unity's frame at HEAD (lane B71)") showed every
scene is bound by the main thread; the frames that take a game update carry 7.5-9 ms of work, and most of that is
plain C# loops over bones, vertices and cloth points running on **Mono**. Only the Mono Linux module is installed
(the editor's `Editor/Data/PlaybackEngines/LinuxStandaloneSupport/Variations` has `linux64_player_*_mono` only;
`unity editors path` finds the editor). IL2CPP compiles the same C# ahead of time to native code, which is usually several
times faster for such loops. `docs/lanes/BACKLOG.md`, "IL2CPP for the Linux and Windows players".

## What to do

1. **Install the Linux IL2CPP module** for editor 6000.3.29f1 through the Unity CLI (`unity install 6000.3.29f1 -m
   <linux il2cpp module id>`; `unity install --help`, and the editor's module list, name the id). Use the CLI only,
   never the Editor binary directly (the memory note on licensing: `Licensing::Module Error`). If it asks for a login,
   a licence, a browser or any prompt, stop and tell the lead; don't sign in. It may also need the Linux toolchain
   package (`com.unity.toolchain.linux-x86_64` or the sysroot Unity names): add it to `Packages/manifest.json` only if
   the build asks for it. The owner's Unity editor may be open on `unity/FFXUnity`: never close it.
2. **An opt-in build switch, not a project change.** `FFXU_BACKEND=il2cpp tools/unity.sh build linux64` sets the
   backend for that build only (`PlayerSettings.SetScriptingBackend` in `BuildChecks.Build`, restored after, or
   `BuildPlayerOptions` if it allows), so `ProjectSettings.asset`, every other lane and `tools/release.sh` stay on
   Mono. Pick a code-stripping level that works (start Minimal) and the compiler configuration (Release).
3. **Make it run.** Fix what IL2CPP breaks, in the smallest way:
   - native plug-in calls: P/Invoke signatures, callbacks from native code into C# (`[MonoPInvokeCallback]`, static
     methods), marshalled structs;
   - stripping: MoonSharp (Lua mods, `docs/modding.md`) and the reflection users (`PcMenuJit.cs`, `StateOverlay.cs`,
     `TextureFetcher.cs`, the settings code) need a `link.xml` or `[Preserve]`;
   - glTFast, UI Toolkit, the Input System and Burst.
   Run `--selftest-devsave --devsave=7`, the cameras, Swordplay and walk checks `tools/release.sh` runs, the Lua mods
   self-test, `--selftest-live-look`, `--selftest-effects`, and the sweep `tools/xleft.sh sweep 7 15 27` against the
   IL2CPP player (the sweep must be exact: same picture as Mono).
4. **Measure** on x-left `--exclusive` (at most 300 s each, two runs each), Mono player vs IL2CPP player, same commit:
   Classic Besaid (save 7), Classic kami01 (save 52), Remastered Besaid, a battle (save 7 `--battle=8,0,4`). fps,
   main-thread work mean/p95/p99, update frames mean/p99, render thread and GPU (B71's bench). Also: build time,
   player size, start-up to the first picture, memory.
5. **Recommend.** If IL2CPP is clearly faster and everything passes, say what switching `tools/release.sh` and the
   Windows player would take (the Windows IL2CPP module, the build time per release, `_BackUpThisFolder_` folders to
   exclude) but don't switch them; the lead decides after the review.

## Checks

- `tools/unity.sh check`, `tools/unity.sh test` (0 failed; the default Mono build unchanged), `python3 -I
  tools/check-privacy.py`. Restore Unity-resaved `ProjectSettings/*.asset` and `Assets/FFXU/Settings/*.asset` before
  each commit: the project's backend stays Mono.
- The IL2CPP player passes every self-test in step 3 and the sweep exact; the Mono build (`tools/unity.sh build
  linux64`, no switch) still builds and passes the smoke.
- The before/after table in step 4.

## Files you own

`unity/FFXUnity/Assets/FFXU/Editor/BuildChecks.cs` (the build step), `tools/unity.sh` (the switch), a new
`unity/FFXUnity/Assets/link.xml`, `[Preserve]` attributes and `[MonoPInvokeCallback]` fixes where IL2CPP needs them,
`Packages/manifest.json` only for a toolchain package, `docs/dev-tools.md` (how to build with IL2CPP). Not
`tools/release.sh` (name what it would need). The heavy IL2CPP builds hold the shared Unity lock: keep them few, and
don't hold the lock while you measure.

Other lanes now: B76 fx-capture-cost (`Runtime/Effects/`), B77 pose-cost (`StateView3D.cs` BoneDriver), B11 viewport in
review (`Ui.cs`, `Viewport.cs`, `WindowX11.cs`), B75 look-switch in review, C1 shadow-harness, R10 falling-water.
Merge `ffxu-dev` before you start and before you say ready.

## When done

Write `.scratch/il2cpp/REPORT.md` in the worktree: what it took to build and run, what broke and how you fixed it, the
before/after table, the recommendation, the checks with their numbers. Commit on `lane/il2cpp` (REPORT.md with
`git add -f`; `.scratch` is ignored).
