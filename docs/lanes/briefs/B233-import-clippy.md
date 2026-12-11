# B233 import-clippy: lint ffx-import (and ffx-state-cs) in lane checks (B232 review follow-ups)

B232 `import-tests` (landed into `ffxu-dev`) made `tools/native.sh test` run `ffx-import`'s and `ffx-state-cs`'s
tests. Its review (`.scratch/landed/import-tests/REVIEW.md` in the main tree) left two follow-ups:
- `tools/native.sh clippy` lints `-p ffx-unity-core` only; `ffx-import` has about 10 clippy warnings nobody sees.
- `native/README.md` about line 24 still shows `env -u FFX_GAME_DIR` for a run without the game, but an unset
  `FFX_GAME_DIR` is now found automatically (`tools/find-game.sh`); the way to skip the game is `FFX_GAME_DIR=""`.

## Start from

`tools/wt.sh new import-clippy`. Read `tools/native.sh` (the `clippy` case and how `test` picks its crates),
`native/Cargo.toml`, `native/README.md`, `docs/dev-tools.md` (native section) and `docs/lanes/RULES.md` (the native
checks list).

## Do

1. `tools/native.sh clippy` lints the same crates `tools/native.sh test` runs (`ffx-unity-core`, `ffx-import`,
   `ffx-state-cs`), `--all-targets -- -D warnings`, in one cargo call, under the same build lock.
2. Fix every warning that shows up in `ffx-import` and `ffx-state-cs`. Real fixes only: no crate-wide `allow`. A
   single local `#[allow(clippy::...)]` is fine where the lint is wrong for that code; give the reason in a comment.
   Behaviour must not change: the tests prove it.
3. Fix `native/README.md` (and any other doc that says `env -u FFX_GAME_DIR`) to the current way.
4. Docs: one line in `docs/dev-tools.md` and `docs/lanes/RULES.md` if what clippy covers is listed there.

## Checks

- `tools/native.sh clippy` (clean), `tools/native.sh build`, `tools/native.sh install-unity`,
  `tools/native.sh test` with the game and `FFX_GAME_DIR="" tools/native.sh test` (counts, times, the skip line).
- `tools/tests/test_native_test_routing.sh` if it exists.
- No Unity check unless you touch anything Unity reads (you should not need to).

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Game data:** the game folder is read-only; nothing derived from the game goes into git. Never read the
  20.7 GB VBF whole. `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **The machine:** check `free -g` first and wait while under 10 GB. Cargo shares its target folder with other
  lanes: if a build fails on a locked or missing artifact, wait a minute and retry once.
- **Commits:** git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution. Commit each working
  step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/import-clippy/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then what changed
   (file:line), each warning fixed (lint name, file), any local allow with its reason, and the checks with numbers.
2. Commit it last with `git add -f`.
3. Stop (the lead watches for REPORT.md).
