blocked e9eda9abf (editor launch on x-left unverified: owner sign-in pending)

What was built (commits 5088808ba, e9eda9abf on lane/xleft-builds):
- tools/unity.sh: FFXU_UNITY_HOST=<ssh host> (x-left) for check, build linux64,
  test EditMode/PlayMode, csproj, settings. Project rsynced per-checkout on the
  host (/data/shared/ffxu-runs/<checkout>/, or $FFXU_XLEFT_DIR) with the
  mirror's exact file set (one shared mirror_excludes list; test asserts
  parity), Library warm there. One editor at a time under the host flock
  (unity-host.lock via background ssh); player, log, results fetched home;
  exit codes and log verdicts preserved. FFXU_UNITY_SOURCE=head as locally
  (HEAD archive + working-tree plug-ins; .so built here, no Rust on host).
- Differences, by design: remote check is the editor (x-left has no dotnet SDK,
  cargo-only login shell); remote builds always full (scripts-only/on-host
  patching is local-only, stated on stderr); IL2CPP on a remote host refused
  (exit 2); build win64 on a remote host refused (exit 2, B556 scope);
  open/configure-splash refused (no remote form). Unset = unchanged local path
  (tested).
- tools/release.sh: FFXU_UNITY_HOST passes through to unity.sh (EditMode +
  linux64 on the host, native stays here); --dry-run prints the remote line.
- Docs: dev-tools.md "Building on x-left (lane B556)"; RULES build-slot rule
  points to it. No C# touched, so no EditMode run was needed from this lane.

Verified (exact commands and results):
- bash -n tools/unity.sh tools/release.sh: OK.
- bash tools/tests/test_unity_remote.sh: PASS (8 sections: shared rsync set,
  unset=local, lock spans run + exact ssh argv, remote check=sync+editor,
  remote build=full+player fetch, il2cpp refused, win64 refused, open refused).
  Also test_unity_quickcheck.sh and test_unity_scripts_only.sh: PASS.
- Real x-left, up to editor launch: real rsync of unity/FFXUnity/ to
  x-left:/data/shared/ffxu-runs/xleft-builds/project/ in 3.106s (167M; plug-in
  .so present; ProjectVersion 6000.3.29f1); second warm rsync 0.152s, no
  Library on host.
- Real remote lock: HOLD1-OK, SECOND-BLOCKED-OK, RELEASED1, AFTER1-FREE-OK,
  HOLD2-OK, RELEASED2, AFTER2-FREE-OK. Two live failure modes found and fixed
  on x-left: foreground sleep inheriting fd 9 held the flock past release, and
  a trap behind a foreground sleep never fires; holder now waits on the
  trappable `wait` builtin with 9>&-, release kills it by recorded host PID.
- FFXU_UNITY_HOST=x-left tools/release.sh --dry-run 248 remote-probe: prints
  "editor: remote host x-left ..."; created nothing.
- tools/unity.sh check (local, unset host): FFXU compile ok, rc=0 (editor
  fallback after a 30s slot wait).
- Editor 6000.3.29f1 + Linux IL2CPP + Windows Mono modules: installed on
  x-left during this lane (unity install result success:true). Sign-in NOT
  done by me (owner's step per PROMPT): no auth/license run, ~/.unity.txt
  unread.

Not verified (blocked on the owner's x-left sign-in; run after it):
1. FFXU_UNITY_HOST=x-left tools/unity.sh build linux64 (clean worktree free
   slot) -> player fetched to $FFXU_PLAYER_DIR/linux64.
2. tools/xleft.sh sync + run --headless --fresh --devsave=7 smoke on x-left.
3. FFXU_UNITY_HOST=x-left tools/unity.sh test EditMode <small filter>.
4. Timings remote vs local for one release both ways (brief item 2);
   FFXU_UNITY_HOST=x-left tools/release.sh 249 <slug>.

Left in .scratch/xleft-builds/: PROMPT.md (brief) and this REPORT.md only.
Run folders cleaned on both boxes (x-left folder removed, 167M; x-boss: none).
