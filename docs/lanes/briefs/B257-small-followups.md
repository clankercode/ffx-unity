# B257 small-followups: small fixes left by the B246, B252 and B255 reviews

Five small follow-ups. Each needs a cause, a fix for the class (not only the one site), and a test that fails
without the fix where a test can show it.

1. **Boot panic on non-UTF-8 arguments (B255 follow-up c).** `std::env::args()` panics when an argument is not
   valid UTF-8. `native/ffx-unity-core/src/msg_skip.rs:139` and `message_text.rs:194` read the command line with
   it, inside the game. Switch them to `std::env::args_os()`, and census every `env::args()` in `native/` for the
   same class (CLI tools may keep `args()` if they report a clear error instead of a panic; say which).
   - Add a unit test of the argument parsing with a non-UTF-8 `OsString`. Split the parse into a pure function
     that takes an iterator, if that is what it takes to test it.
2. **Stale battle camera bar bound (B252 follow-up b).** `BattleCameraBar.DrawnBound`
   (`Runtime/UI/Battle/BattleCameraBar.cs:60`) is static and is not reset when the battle HUD is disposed.
   `ModWindows.cs:501` keeps mod windows out of it, so a window placed after a battle ends could keep out of a
   stale rect. Reset it when the HUD that drew it is disposed, and check other static "last drawn" state in
   `Runtime/UI/Battle/` for the same class. Add an EditMode test.
3. **Archive read on the main thread (B252 follow-up c).** `FfxGame.ClassicModelBases`
   (`Interop/FfxGame.Content.cs:74`) reads the archive and allocates on the main thread, once per gear stage
   (`PartyPickerStage.cs:1087`). Move it into the gear load task (or cache it per model name), so opening the
   party picker does no archive read on the main thread. Measure the picker's first open before and after
   (main-thread ms, GC bytes).
4. **A failed hair job caches plain for the session (B246 follow-ups d and f).**
   - In `Runtime/ClassicLibrary.Hair.cs`, `FailHairJob` (about line 963) caches the variant as plain on one
     worker exception, and it is never retried. Allow a bounded retry (for example one retry on the next request,
     then plain for the session). Log the exception once. Test it with an injected failure.
   - Remove the dead code and test-only state the B246 review listed, where nothing in runtime or tests uses it:
     `HairSurface.PinContacts`, `CastSplit`, the timing fields on `HairPrepared`, `LastHairPrepared`,
     `HairJobsAsked`/`HairJobsStarted`, `HairJob.Token`. Keep anything a test or a self-test still reads, and say
     which you kept and why. Don't touch the hot-path alloc counter or `--hair-gc-watch` in this lane.
5. **Record the msg-skip self-test's working arguments (B255 follow-up b).** In `docs/dev-tools.md`, next to the
   msg-skip self-test, record the run that works: devsave 27, `--msg-skip-warp=77,0`, worker 12. Details are in
   `/data/projects/ffx-unity/.scratch/landed/hook-census/REVIEW.md` (read-only).

The B246 review is `/data/projects/ffx-unity/.scratch/landed/hair-cold-prep/REVIEW.md`; the B252 review is
`/data/projects/ffx-unity/.scratch/landed/menu-models/REVIEW.md` (both read-only).

## Checks

- `tools/native.sh clippy`, `tools/native.sh build linux`, `tools/native.sh install-unity linux`,
  `tools/native.sh test` with the filters for the modules you touched.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "<the filters you touched>"`, including the hair and party
  picker tests.
- A live party picker open on a developer save (item 3's measure), and a live hair check: devsave 52, hair drawn
  with drape as before.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-followups tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-followups`.
  - Developer saves only. Never use `~/.config/unity3d/`.
  - `--exclusive` runs last at most 300 s and are windowed only.
  - Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/small-followups/`.
  The game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:**
  - Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  - Then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting or end your turn to wait. Run them in the background, wait on their exact PID,
  and keep working.

## When done

1. Write `.scratch/small-followups/REPORT.md` (at most about 500 words):
   - line 1 is `ready <sha>` (or `blocked <sha>`);
   - for each item: the cause, the fix (file:line), the test and how it fails without the fix;
   - the measures and checks, with numbers;
   - an owner-check line, if anything is visible in a build.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop.
