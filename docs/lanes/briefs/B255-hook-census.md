# B255 hook-census: table hooks the script VM skips

B254 (sphere-load, `c0c4400dd`) found that a hook FFXU put in the game's native-function table at `0x0085c430`
(script native 0x016f) never fired in the game: ffx-script runs 0x016f and 0x0170 as Rust
(`native_016f`/`native_0170`, reached through `call_int` → `native::find`), so that call path never goes through the
table entry FFXU chained. The lane's live test passed only because it called the address itself. The review moved
the hook to `TkBackupEventJump` (`0x0088e800`), which those Rust natives do call through the table. Read
`.scratch/landed/sphere-load/REVIEW.md` (the main tree) for the details.

The same mistake may sit anywhere FFXU chains an address that the port no longer reaches through the table. Find
every one and fix the class.

1. **Census.** List every `table.chain(...)` site under `native/ffx-unity-core/src/` (and any other way FFXU hooks a
   game address). For each hooked address, find out from the ffx-rust/ffx-script source whether the running port
   still calls that address through the hook table, or reaches the same work another way (a Rust native, an inlined
   call, a direct function call that skips the table). Write the census as a table in the report: address, name,
   FFXU module, reached through the table (yes / no / partly), evidence (file:line in the port, or a live log).
2. **Fix each "no" or "partly"** the way B254's review did: hook the place the port really goes through, or call
   FFXU's logic from the path that runs. Each fix needs a test that fails with the old hook (a native unit test,
   or a live check that counts the hook firing in the real game, not a call FFXU makes itself).
3. **Guard the class:** add a debug count per hooked address (how many times each fired in a run) that a self-test
   or `--selftest` log line can print, so a hook that never fires shows as 0. Run it on developer saves 7 and 53
   and one battle, and list any hook that stayed at 0 with the reason (not reached in that scene, or skipped).
4. Upstream note: if the cause is in ffx-rust/ffx-script (a native the port runs in Rust while the table entry stays),
   write a short `docs/upstream/` note for the owner to decide on; don't edit ffx-rust.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test`; `tools/unity.sh check` and `tools/unity.sh test EditMode
  "<the filters you touched>"` if you touch C#.
- Live: the hook counts on devsaves 7 and 53 and one battle (`--battle=…`, `docs/dev-tools.md`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hook-census tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hook-census`. Developer
  saves only. Never use `~/.config/unity3d/`. `--exclusive` runs last at most 300 s and are windowed only. Never
  touch windows on this machine's desktop.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; logs stay in `.scratch/hook-census/`. The game folder,
  `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/hook-census/REPORT.md` (at most about 600 words, plus the census table):
   line 1 `ready <sha>` (or `blocked <sha>`);
   the census; each fix (file:line), its test and how it fails with the old hook; the live hook counts; the checks
   with numbers; an owner-check line if a fix changes something the owner can see.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop.
