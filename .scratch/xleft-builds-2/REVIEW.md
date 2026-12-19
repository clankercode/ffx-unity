land with follow-ups
reviewed head 69cbf045f

# Review of lane B566 xleft-builds-2 (review-and-fix, glm-5.4, effort high)

The lane's work is right in its main parts: the remote editor host, the private display, the time limit and the
verdicts do what the brief asks, and the C# display guard is small and exact. The review found nine problems in
the shared tooling, all fixed here in six commits. After the last one the eight shell tests pass, `tools/unity.sh
check` compiles, the filtered EditMode run passes here and on x-left, and a linux64 build on x-left exits 0. Left
open: two lists of the same class in other lanes' files and a few cases this review did not close (follow-ups).

Branch `lane/xleft-builds-2`: reviewed head 69cbf045f, last fix dc3a4634c (+6 commits, then this file). ffxu-dev
(a10342fc9) did not move during the review and was not merged; a dry-run merge of ffxu-dev into the branch is clean
(git merge-tree).

## Findings and fixes

Each is one commit on the lane's branch; its subject is quoted where it differs from the title here.

1. **Local slots were held through the wait after the project sync** (b76e9a95f, "slots go back for the wait
   after the sync"). A remote run takes this machine's build and Unity slots once it sees the host's editor lock
   free, then syncs its project. Another job could take the host lock in that time: the run gave the host lock
   back and waited, holding both local slots all through the wait, so local builds queued behind a run that only
   waited for x-left. `remote_wait_lock` now gives the slots back the moment its wait sees a holder; they are
   taken again after the wait. Test: a second job takes the lock during the sync; two takes and two give-backs of
   each kind, and the wait comes after the sync.
2. **A slot a caller handed down was dropped and taken again** (b76e9a95f). `tools/release.sh` runs `unity.sh`
   inside the build slot it holds (`FFXU_BUILD_LOCKED`). The give-back called `drop_build_lock` on that slot: a
   `released` line for a lock still held and the flag cleared, so the next take queued for the caller's own slot,
   with one build slot on the machine for ever. A slot found already held is now the caller's: never dropped by
   this script, never taken a second time. Test: a script inside its caller's only build slot through two lost
   races; the caller keeps its slot, the script takes none of its own.
3. **The slot history of the host lock was wrong** (b76e9a95f): one `acquired unity-host.lock` line per take
   and one `released` per give-back and at the end. In the same commit: the wait is measured with `$SECONDS`, and
   a lost ssh session (255) is no longer reported as a host without bash and flock.
4. **A queue of lanes was told to go away** (efda97bcb, "a race lost to a seen holder keeps its turn"). Five
   tries bound a run's attempts on the host lock, to stop on a host that keeps answering "taken" with nobody
   ahead. A lane that lost the race to real holders again and again spent them and got `Kept losing the race for
   the editor lock`. A loss after a wait that saw a holder no longer counts. Test: seven losses to a real rival
   (it holds the lock for three seconds), then the run.
5. **The host script cleaned up only from its second step** (53675a08f, "host script cleans up from its first
   step"). Its traps were armed after the private display had started and the holder line had been written: a
   failure in between left the Xvfb running with the lock held. The traps are armed before anything of the run
   starts; `finish` tolerates an editor that never started and ignores TERM, INT and HUP while it cleans up.
6. **A note nobody could read killed the host script** (53675a08f). A caller that is gone leaves a pipe nobody
   reads; the note written to it ended the script through SIGPIPE before any clean-up. `note` ignores PIPE for
   that one write (the editor keeps the disposition it had), and at the time limit the state is set before the
   note. Test: the holder line cannot be written (the run ends, the display stops, the lock is free, one FAIL
   line), and a session whose notes nobody reads (the run passes).
7. **An editor that failed without a crash said nothing** (4b6869c47, "a failed editor without a crash says
   FAIL"). A test run whose editor ended non-zero, did not crash and wrote no results (a compile error's end)
   came home as its status alone. Now one `FAIL:` line names the missing XML and the status is kept, locally and
   remotely; a crash keeps its own line; 124, 129, 130 and 143 said FAIL already.
8. **The and-tail scan missed four shapes** (20f51dac1, "and-tail scan sees one-line and case lists"): a function
   on one line, such a function holding a case, a body in a subshell, and a case arm whose `;;` starts the next
   line. The exit-status test has 15 bad shapes, plants four such lists into copies of the real scripts, checks
   that the scan names all four and not the harmless one in the middle of a function, and proves on the real
   commands that the planted list turns a passing remote test into exit 1.
9. **The docs did not match** (dc3a4634c, "docs: the remote section matches the code"): the remote section of
   `docs/dev-tools.md` now says what the code does after this review (point 8 below).

The review's own tests needed two repairs on the way, both inside the commits above: the rival of the queue test
kept the session's output pipe open, so the lane never saw it holding (it now has none of the session's pipes);
the handed-down slot test counted the queue test's eight editor tries as its own (the count starts again).

## The eight points of the prompt

1. **Local slots against the host lock.** The order is always local slots, then the host lock, never the reverse:
   a run takes this machine's slots only when a probe saw the host lock free, and it takes the host lock (in the
   editor's own ssh session, `flock --exclusive --nonblock`) only after it holds them; a lost race gives them
   back at once and the run waits with nothing held. Nobody holds the host lock while waiting for a local slot,
   so two runs, a local build and a local `release.sh` (which holds the build slot and runs the script inside it)
   cannot form a cycle. Every exit path frees what the run took: success and failure through `unity_exit`, Ctrl-C
   and TERM through its EXIT trap, the time limit on the host (the editor by PID, the display, the lock) and at
   home (FAIL line, slots); SIGKILL takes the slot with the process. A local run is unchanged: with
   `FFXU_UNITY_HOST` unset nothing of the remote path runs (`test_unity_remote`: local path and refusals;
   `test_unity_exit_status`: nine local success paths).
2. **The `cond && cmd` class.** `and_tail_scan.py` is clean on `tools/unity.sh` and `tools/release.sh`, on every
   commit of this review, and it names each planted list (finding 8). The lane's one changed line of
   `tools/release.sh` is right: `menu_open_verdict ... && rc=0` became `if menu_open_verdict ...; then rc=0; fi`:
   `rc` is set exactly when the verdict function returns 0, as before, and the list can no longer end the branch
   with a failing value. The release tests pass (5 and 7 cases).
3. **The private Xvfb.** One per run on a number Xvfb picks itself (`-displayfd`), so no other display is
   touched; its PID is kept from the start (`$!`) and it is stopped by that PID in `finish` on every path (the
   crash, the time limit, a signal, the script's own error: findings 5 and 6); its presence is checked first and
   its absence said (`no Xvfb on this host: the editor runs without a display`); no `pgrep -f`, `pkill` or
   `killall` in the lines the lane added under tools/ and docs/.
4. **The time limit.** `FFXU_UNITY_REMOTE_TIMEOUT` defaults to 3600 s; the lane's cold x-left build took 27:46,
   so the default is more than twice a cold compile. `0` means none. At the limit the host script ends only that
   run's editor by the PID it recorded (`TERM`, `KILL` after `FFXU_UNITY_REMOTE_KILL_GRACE`, 20 s), stops the
   Xvfb it started, frees the host lock and exits 124, which comes home as `FAIL: the editor on x-left did not
   end within Ns (FFXU_UNITY_REMOTE_TIMEOUT)`. Six test cases, among them an editor that ignores TERM, a dead
   caller, and an unrelated process with the same name left alone.
5. **Crash and bad results XML.** A 0-byte, missing or unfinished XML is one `FAIL:` line (exit 1) whatever the
   editor's status (finding 7); a crash is one `FAIL: the Unity editor crashed` line that quotes the crash line
   and our frames (exit 139); a real failing test keeps exit 3 and its own lines; an editor that hung after it
   wrote complete passing results is a pass.
6. **The extra fixes.** The local hung-editor finder reads `/proc/<pid>/cmdline` of every process and takes the
   one whose arguments name this checkout's project, whatever its process name: no self-match, no other user's
   editor, and it ends that PID only. `remote_sync` writes only under the run folder (`project`, `player`,
   `scratch` and the `native`, `docs` and `tools` trees beside the project), with every path quoted for the
   host's shell, and a path that is not allowed is refused before anything is sent. WithADisplayTheGuardAsksUnity
   reads Unity's real answers and compares the guard's with them; where there is no display it asserts nothing,
   because asking is the crash itself.
7. **C#.** `DisplayServer` is a static class with one decision made once per process (`IsNone`: Linux, no
   `DISPLAY`, no `WAYLAND_DISPLAY`), a test seam, and five members that return exactly the `Screen.*` answer with
   a display and `default`, an empty array or `Windowed` without one. `OptionsPanel` asks through them where it
   asked `Screen` before: no per-frame work is added, no allocation without a display (`Array.Empty`), nothing
   through reflection, so IL2CPP-safe. `DisplayServerTests` test the logic: the rule itself, the seam's
   precedence, the answers without a display and the menus' fallbacks, the answers with one, the pause menu built
   without a display (the crash), and a source scan that nothing else under Runtime/UI asks Unity about the
   display.
8. **Docs.** The remote section of `docs/dev-tools.md` matches the code after dc3a4634c: the env vars and their
   defaults, what each FAIL line means, the slot rules, the queue, and what the three unit tests cover.

## Checks (all on the last commit's tree)

- Shell tests, 8 scripts, all PASS: `test_unity_exit_status` (9 local + 7 remote success paths, each as a
  script's last command and as `main ... || rc=$?`; scan clean; 15 shapes; 4 plants; 7 ok-lines),
  `test_unity_remote` (16 ok-lines), `test_unity_remote_guards` (15 ok-lines), `test_unity_quickcheck`,
  `test_unity_scripts_only`, `test_release_checks_table` (5 cases), `test_release_menu_open` (7 cases),
  `test_build_locks`. The first full run failed in the guards test on its own new handed-down-slot count (see
  above); after the repair the guards test was run alone: PASS, exit 0.
- Each commit's own tree: the guards test and the exit-status test PASS at 4b6869c47 (11 ok-lines), b76e9a95f
  (12), efda97bcb (14) and 53675a08f (15).
- `tools/tests/and_tail_scan.py` on the other scripts under tools/: two lists, `tools/shared.sh:108` and
  `tools/wt.sh:95` (other lanes' files: follow-ups 1 and 2).
- `tools/unity.sh check`: `FFXU compile ok`, exit 0.
- `python3 -I tools/check-test-filter.py --base ffxu-dev "DisplayServer|OptionsPanel|SettingsChoiceGroups"`:
  `check-test-filter: ok`, exit 0.
- Local `tools/unity.sh test EditMode "DisplayServer|OptionsPanel|SettingsChoiceGroups"`: the result XML says
  `result="Passed" total="115" passed="115" failed="0" skipped="0"`, exit 0.
- Live on x-left, with the final `tools/unity.sh`: `FFXU_UNITY_HOST=x-left tools/unity.sh test EditMode
  "SettingsChoiceGroups|DisplayServer"`: `result="Passed" total="104" passed="104" failed="0" skipped="0"`,
  exit 0; `FFXU_UNITY_HOST=x-left tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`,
  the player fetched, exit 0.
- The simulated host ran with /usr/bin/bash as the login shell: this machine has no zsh (follow-up 7).
- Logs are under `.scratch/xleft-builds-2/review/` (ignored, this worktree).

## Follow-ups (not fixed here)

1. `tools/shared.sh:108` (`_lock_drop_owner`, B105's file) ends in a `[[ ... ]] && rm` list: it returns 1 when
   the owner file names another process. Latent while the owner is always the process itself; the scan flags it.
2. `tools/wt.sh:95` (`other_run_folders`): its `for` loop ends in a `[[ ... ]] && printf` list and the loop ends
   the function, so `wt list` can come home as 1 when the last folder looked at is another lane's (read, not run).
3. `drop_build_lock` (shared.sh) writes a `released` line for a slot a script inherited from its caller, who
   still holds it: `unity_exit` calls `build_lock_exit` for a remote run too. The lock is not touched; the
   history is wrong for that one line.
4. A remote editor that wrote its results and hung holds the host lock for the whole `FFXU_UNITY_REMOTE_TIMEOUT`
   (60 minutes by default): the local `FFXU_UNITY_EXIT_GRACE` rule has no remote form.
5. A test filter that selects no test (`total="0"`) exits 0 (seen in the code, not reproduced).
6. Only the filtered 104-test run was made on x-left; a full remote EditMode run without a display was not.
7. zsh, x-left's login shell, is not covered by the simulated host here: it ran with bash.
8. The sync sends untracked files under `native/`, `docs/` and `tools/` beside the project, as the mirror does.
9. An editor that itself exits 75 would be read as a lost race (75 is the host script's "taken"; from B556).
10. `bash -n` cannot check the host script inside its quoted heredoc; it was checked by extracting it.
11. Many added lines in `test_unity_remote_guards.sh` and `test_unity_exit_status.sh` are over 120 characters
    (the lane's and the review's).
