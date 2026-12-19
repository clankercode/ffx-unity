ready 44a71706b

What was built (5088808ba, e9eda9abf, fixes 783a24ca2, 44a71706b):
- tools/unity.sh: FFXU_UNITY_HOST=<ssh host> (x-left) for check, build linux64,
  test EditMode/PlayMode, csproj, settings. Project rsynced per-checkout on the
  host (/data/shared/ffxu-runs/<checkout>/, or $FFXU_XLEFT_DIR) with the
  mirror's exact file set (one shared mirror_excludes; test asserts parity),
  Library warm there. One editor at a time under the host flock
  (unity-host.lock via background ssh); player, log, results fetched home;
  exit codes and log verdicts preserved. FFXU_UNITY_SOURCE=head as locally
  (HEAD archive + working-tree plug-ins; .so built here, no Rust on host).
- Differences by design: remote check is the editor (x-left has no dotnet SDK);
  remote builds always full (scripts-only is local-only, stated on stderr);
  IL2CPP and win64 on a remote host refused (exit 2); open/configure-splash
  refused. Unset = unchanged local path (tested).
- tools/release.sh: FFXU_UNITY_HOST passes through (EditMode + linux64 on the
  host, native stays here); --dry-run prints the remote line.
- Docs: dev-tools.md "Building on x-left (lane B556)"; RULES build-slot rule
  points to it. No C# touched.

Live checks after the owner's x-left sign-in (no auth/license run by me, no
token read; CLI 1.0.1 untouched):
- FFXU_UNITY_HOST=x-left tools/unity.sh build linux64: "FFXU build linux64:
  Succeeded (0 errors)", cold Library, real 22m7.0s (x-left load ~14 during
  it); player fetch failed first (rsync parent missing) -> fixed 783a24ca2,
  fetched 234M by the same command in 3.9s.
- xleft.sh sync + run --headless --fresh --timeout 120 -- --devsave=7 on
  x-left: "FFXU boot ok (dev)", full 120 s (exit 124 = limit), log-scan ok,
  0 over-threshold exceptions; wall 2m8.8s.
- FFXU_UNITY_HOST=x-left tools/unity.sh test EditMode
  QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests:
  31/31 passed, rc=0, wall 1m11.6s warm (XML duration 9.6s; the rest is
  editor start/exit). First attempt hit a real bug: ssh joins argv with
  spaces and x-left's zsh login shell re-parsed '|' as pipes -> every remote
  argv now %q-quoted (44a71706b); editor argv shows the filter intact.
- bash tools/tests/test_unity_remote.sh (8 sections), test_unity_quickcheck.sh,
  test_unity_scripts_only.sh: PASS. Local tools/unity.sh check: rc=0.
  Release --dry-run 248 with FFXU_UNITY_HOST prints the remote line.

Timings vs local: not run as a head-to-head. This box had 3-6 GB available
and load 30-280 all evening (below the 10 GB local-Unity rule), so no local
editor job was started; remote numbers above are against x-left at load
~14 (build) and ~1 (tests). B557 follow-up (a): its wall-clock limits were
read on xsm's CPU and must be re-read before remote EditMode runs are used
as release gates on x-left; the four LoadFreeTiming asserts are ratios, the
rest are does-not-hang bounds only.

Evidence in .scratch/xleft-builds/: remote-build1.log, smoke1.log,
remote-editmode1.log (the zsh bug), remote-editmode2.log (PASS).
Run folders cleaned on both boxes (x-left: 3.5G removed).
