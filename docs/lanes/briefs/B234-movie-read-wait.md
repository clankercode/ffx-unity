# B234 movie-read-wait: bound the native movie-read waits (B229 review follow-up, B226 follow-up j)

B229 `movie-quit` (landed 894672da9) registers every stock movie read by its file in
`native/ffx-unity-core/src/classic.rs` (`Classic::movies`, `movie_ended`, about lines 225-340 and 690-720). Its
review (`.scratch/landed/movie-quit/REVIEW.md` in the main tree) left:
- an **unwatched** read (`ffxu_import_movie`) asking for a file another read holds waits on `movie_ended` with
  no timeout and no way to cancel it, so a stuck read holds the other forever, including at quit;
- B226's follow-up (j): a native read stuck inside one 64 KiB block holds the watch (the watched read only sees
  progress between blocks).

## Start from

`tools/wt.sh new movie-read-wait`. Read `classic.rs` (the registry, `MovieReading`'s drop, the 4 B229 tests about
line 1462 on), `native/ffx-unity-core/src/abi/media.rs`, `native/include/ffx_unity_media.h`,
`Interop/FfxGame.Content.cs` (the C# callers) and `Runtime/Media/MovieView.cs` (who asks, and what it does on an
error), plus `native/ffx-import` (`MovieRead`, how a read moves through its blocks).

## Do

1. **Unwatched wait:** bound it (`Condvar::wait_timeout` in a loop with a deadline; pick the bound from the
   slowest measured whole-file read in B226/B229's reports, with margin, and name it as a constant) and give up
   with a clear error the C# side already handles. It also ends at once when the player is quitting, if there is
   a quit signal the native side can see (check what B229 added); if there is none, say so and don't invent one.
2. **(j) stuck block:** find whether a read can really stall inside one block (what it waits on: file I/O, a lock,
   a decompressor). If yes, make the watched side able to tell "no progress for N s" from inside the block
   (e.g. progress per smaller chunk), or say with evidence why it can't happen and close (j).
3. Tests (native, real threads with a barrier, no sleeps-as-sync): the unwatched wait gives up at the bound;
   it goes on as soon as the holder ends; poisoning still frees the file; (j)'s case if you change it.
4. No ABI change unless needed; if the C header changes, the Rust `#[repr(C)]` types and the C# P/Invoke must match
   and the export count is noted.

## Checks

- `tools/native.sh clippy`, `build`, `install-unity`, `test` (with the game), and `FFX_GAME_DIR="" tools/native.sh test`.
- If you touch C#: `tools/unity.sh check` and `tools/unity.sh test EditMode "Movie|NoPicture|Quit"`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Game data:** the game folder is read-only; nothing derived from the game goes into git. Never read the
  20.7 GB VBF whole. `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **Players:** none needed; if you run one, only through `tools/xleft.sh` with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-read-wait`, developer saves only, and clean the folder after.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **The machine:** check `free -g` first and wait while under 10 GB. One Unity job at a time. Cargo shares its
  target folder with other lanes: if a build fails on a locked or missing artifact, wait a minute and retry once.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/` first; then git add, `python3 -I tools/check-privacy.py`, and commit, with no
  attribution. Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/movie-read-wait/REPORT.md`: line 1 `ready <sha>` (or `blocked <sha>`); then each item's outcome
   with evidence, each change (file:line), the bound chosen and why, the tests, and the checks with numbers.
2. Commit it last with `git add -f`.
3. Stop (the lead watches for REPORT.md).
