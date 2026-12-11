# B232 import-tests: lane checks run ffx-import's game-gated tests (B226 follow-up i)

B226 `movie-watch` (landed 19407679e) found that `tools/native.sh test` runs only `-p ffx-unity-core`
(`tools/native.sh` about line 85), so `ffx-import`'s tests never run in lane checks or releases, and its tests that
need the game files (`FFX_GAME_DIR`, e.g. `native/ffx-import/src/lib.rs` about lines 2138-2145 and 2358-2363)
print "FFX_GAME_DIR is not set; skipping" and pass. A regression in the importer's movie or room reads can land
unseen (BACKLOG, the B226 **Landed** note, follow-up (i)).

## Start from

`tools/wt.sh new import-tests`. Read `tools/native.sh`, `tools/release.sh` (which native steps it runs),
`native/Cargo.toml` (workspace members), `docs/dev-tools.md` (native section) and `docs/lanes/RULES.md` (where it
lists each lane's native checks). Find how lanes and tools already locate the game folder (grep `FFX_GAME_DIR`,
`game_dir`, the welcome/`ffx.sh` config) and use the same source, read-only.

## Do

1. `tools/native.sh test` also runs `ffx-import`'s tests (and `ffx-state-cs`'s, if it has any and they are fast),
   with `FFX_GAME_DIR` set from the same place the other tools find the game, when the game is present.
2. A game-gated test that cannot find the game must be visible: print one summary line at the end
   (`native test: N game-gated tests skipped: no game folder`) instead of passing silently, and when the game
   folder is configured but missing, fail.
3. Keep the run time reasonable: measure before and after (`time tools/native.sh test`). If the ffx-import tests
   take over ~60 s, say which ones and keep the slow ones behind an opt-in flag (`--slow`), listed in the docs.
4. Fix any ffx-import test that fails once it runs (that is the point), or, if the fix is large, mark it
   `#[ignore = "reason, BACKLOG entry"]` and list it in the report.
5. Update `docs/dev-tools.md` and the native check list in `docs/lanes/RULES.md` (one line each).

## Checks

- `tools/native.sh clippy`, `tools/native.sh build`, `tools/native.sh test` (with and without the game folder
  set: show both outputs' summary lines), `tools/native.sh install-unity`.
- `tools/unity.sh check` only if you touch anything Unity reads (you should not need to).

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Game data:** the game folder is read-only; never copy game files into the repository or `.scratch/` beyond
  what a test already writes to a temp folder it deletes. Nothing derived from the game goes into git. Never read
  the 20.7 GB VBF whole. `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **The machine:** check `free -g` first and wait while under 10 GB. Cargo builds share the target folder with
  other lanes: if a build fails on a locked or missing artifact, wait a minute and retry once.
- **Commits:** git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution. Commit each working
  step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/import-tests/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then what changed
   (file:line), the test counts and times before and after, any test fixed or ignored, and the checks.
2. Commit it last with `git add -f`.
3. Stop.
