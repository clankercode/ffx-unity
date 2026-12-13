# B303 build-waits state

- Code committed through `6b51f7a2a`; final REPORT.md is written with `ready 6b51f7a2a`.
- Final full `tools/native.sh test` passed: 26 result lines, 676 passed, 0 failed, 4 ignored, game folder present, matching release 162's baseline. Log: `logs/final-full-test.log`.
- Final clippy passed in 8.49 s while the full test was still running; the full test ended 263 s later. Timing: `logs/final-clippy-timing.txt`.
- Required `ffx-unity-core sensor` filter passed. Routing/lock tests and syntax checks pass; shellcheck is unavailable.
- Worktree and `.git`-directory-clone proofs both show no core recompile on an unchanged second build. The git fixture showed an upstream commit recompiles and updates the embedded commit in both layouts.
- Boxes cleaned (x-left and x-boss exit 0). Temporary build/clone dirs and `.scratch/native` test data removed; only STATE.md, REPORT.md and cited logs remain in `.scratch/build-waits`.
- Next: commit STATE.md and REPORT.md with `git add -f`, then stop.
