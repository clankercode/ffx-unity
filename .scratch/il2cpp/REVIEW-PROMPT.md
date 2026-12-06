# Review lane B78 il2cpp (Opus high). Write REVIEW.md last.

You are the independent reviewer of lane B78 `il2cpp`, in this worktree (`/data/projects/ffx-unity-wt/il2cpp`, branch
`lane/il2cpp`). Read `docs/lanes/RULES.md` and `docs/lanes/REVIEW.md`, then the brief `docs/lanes/briefs/B78-il2cpp.md`
and the implementer's report `.scratch/il2cpp/REPORT.md` (commit 9afd60cc). Review `git diff ffxu-dev...HEAD` and fix
real bugs here, one commit per fix.

The lane adds an IL2CPP Linux player beside the Mono one (`FFXU_BACKEND=il2cpp tools/unity.sh build linux64`). It must
not change anything for the default Mono path, which every lane and the hourly release use.

## What to check

1. **Mono unchanged.** `tools/unity.sh` (41 lines changed) and `Editor/BuildChecks.cs`: with `FFXU_BACKEND` unset, the
   build, check and test commands do exactly what they did (same flags, same environment, the Unity lock and build
   slots taken the same way, the Packages folder left clean). `UNITY_DISABLE_LINUX_AUTO_TOOLCHAIN_INSTALLATION=1` is
   set for every run. `Il2CppHostToolchain.cs` is inert unless `FFXU_IL2CPP_TOOLCHAIN` is set.
2. **Code changes for AOT.** `FfxGame.Setup.cs` (the static `ForwardProgress` thunk kept under a lock): thread safety,
   re-entry, a second concurrent call, the delegate's lifetime. `link.xml`: does it keep what MoonSharp, the JSON
   readers and reflection users need, and no more than needed? Look for other instance delegates passed to native code,
   `Reflection.Emit`, `dynamic`, or `Expression.Compile` anywhere in `Runtime/` that would break under IL2CPP and that
   the lane's checks wouldn't reach.
3. **The numbers.** The report's Mono vs IL2CPP table (16 x-left `--exclusive` runs): re-run one pair yourself
   (Classic Besaid, the report's command) on the current head with both backends, and say whether it agrees
   (main-thread work mean/p95/p99, render thread, GPU, fps). Note the first IL2CPP compile is ~13 minutes; the machine is
   short on memory, so run builds one at a time (the build slots enforce two at most).
4. **Release readiness.** The report's six steps to switch `tools/release.sh`: are they right and complete (shipping
   `GameAssembly.so`, excluding `*_BackUpThisFolder_ButDontShipItWithYourGame`, symbols kept, the Lua self-test)? Do
   NOT switch release.sh in this lane: the owner decides. Write the exact change as a follow-up.
5. **Docs.** The `docs/dev-tools.md` section "An IL2CPP player" is accurate.

## Rules

- Work only in this worktree. Never edit or commit in the main tree (`/data/projects/ffx-unity`). Never run
  `tools/wt.sh land`. Never push. Commit: `git add`, then `python3 -I tools/check-privacy.py`, then `git commit`, with no
  attribution lines.
- Players only through `tools/xleft.sh` with `FFX_NO_STEAM=1`, `--mute` and developer saves; never run
  `FFXUnity.x86_64` directly; never touch windows on this machine's desktop. `--exclusive` at most 300 s.
- Never `pgrep -f`/`pkill -f`; stop only your own processes by exact PID. Never close the owner's Unity editor.
- Restore Unity-resaved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`
  before each commit.
- No GPL/LGPL. Nothing of the game in the repository. Frame time is work, not the gap.
- `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos` is a known flake under load: rerun once if only it fails.
- Checks to run: `tools/unity.sh check`, `tools/unity.sh test` (Mono; 0 failed), one IL2CPP build plus its smoke
  (`--selftest-...` as in the report), and the sweep `tools/xleft.sh sweep 7 15 27` on the Mono player (must stay
  exact). Clean your run folders on both boxes when done.

## When done

Write `.scratch/il2cpp/REVIEW.md` last: line 1 `review il2cpp: land`, `review il2cpp: land with follow-ups` or
`review il2cpp: fixes needed`; line 2 the sha you reviewed. Include fixes (with commits), your re-run numbers, the
checks with their numbers, and the exact release.sh switch as a follow-up. Commit it with `git add -f` as the LAST
commit, then stop. Your final message: the verdict line, the re-run numbers, and the release.sh switch in one paragraph.
