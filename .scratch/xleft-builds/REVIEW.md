land with follow-ups e7c60fc38

Lane B556 was not safe to land as reported (5176207a0); remote path rewritten, `ffxu-dev` merged. Lines: `tools/unity.sh` at that commit.

**High, fixed**
- :221 `printf %q` (zsh misreads it), :166 unquoted `$dir`: remote words are now single-quoted through one ssh door.
- :172-207 per-run-folder lock (two editors possible on x-left), released by killing a file's PID unchecked. Now one host-wide flock, held by the editor's own ssh session until it ends.
- My first wait loop spun without `flock` (e7c60fc38).

**Medium, fixed**
- IL2CPP, win64, `open`, `configure-splash`, odd folders: exit 2 before any lock or sync (:973).
- The test failed at lane head (grep only); now it drives the real script on a fake host.
- In-place `--delete` player fetch (:241) could mark a half player good; now swapped whole (:307).

**Low, fixed**: HEAD export leaks (also `sync_mirror`); rsync without BatchMode; stray local watchdog; docs promised a slot bypass.

**Checks**
- Before `STEP FAIL test_unity_remote rc=1`; after: `unity remote test: PASS`, `unity quickcheck test: PASS`, `unity scripts-only test: PASS`.
- Teeth: lane's script, `printf %q`, old wait loop each fail it.
- Live x-left: `test EditMode "QuitCodes|UiOrderTests"` gave `passed="20" failed="0"`, rc=0, 2 min 23 s cold; my folders removed.
- `release.sh --dry-run`: rc=0 either way. Unset variable: no ssh, no rsync, same 16 slot takes. shellcheck absent; local `check` skipped, 9 GB free.

**For the lead**
1. A remote run still takes this machine's build and Unity slots; keep?
2. A hung remote editor has no time limit: end it on the host by the PID in `.unity-host.lock.holder`.
3. zsh absent here (fake host ran bash); B557's wall-clock limits need re-reading before remote EditMode gates a release.
4. Seven old `sleep` PIDs on x-left are not mine: 1723976, 1728444, 1728523, 3470816, 3517603, 3538889, 3539936.
