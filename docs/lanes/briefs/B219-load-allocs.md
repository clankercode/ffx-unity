# B219 load-allocs: no per-call allocations in the cloth bind and the VBF inflate

B209 `load-prefetch` follow-up 1 (`docs/lanes/BACKLOG.md`, "B206 follow-ups 2-5: load prefetch"). Two hot paths
that run thousands of times per heavy room load still allocate on every call:

1. `native/ffx-unity-core/src/cloth_bind.rs:162-170` (`MEMSET_THUNK`): `vec![arg(1) as u8; n as usize]` builds a
   fill buffer of up to `MAX_FILL` (0x4000) bytes on every memset the cloth bind makes.
2. `native/ffx-unity-core/src/load_stalls.rs:1042` (`inflate_fast`): `zlib_rs::decompress_slice` creates a fresh
   inflate state (a boxed `InflateState`, window included) for every 64 KB VBF block.

## Start from

`tools/wt.sh new load-allocs`. Code-only native work in those two files (and their tests). No Unity code.

## Do

1. **Memset:** fill without a heap buffer: write from a static zero block for `fill == 0` (the common case; check
   it with a counter in a test) and from a small reused buffer (a thread-local, or a fixed array written in chunks)
   otherwise. Same bytes written, same refusals (`n > MAX_FILL`, unmapped range).
2. **Inflate:** keep one `zlib-rs` inflate state per thread in `ZlibScratch` and reset it per block (look at what
   `zlib_rs` exposes: `inflate::InflateStream`/`init`/`reset`, or the C-style `inflateInit_`/`inflateReset`
   functions). The result must equal `decompress_slice` byte for byte, with the same fallback to `flate2` for
   anything but a clean end. If `zlib-rs`'s public API can't reuse a state safely, say so with the API evidence and
   do item 1 only.
3. **Prove it:** a native test per item that counts allocations (a counting `#[global_allocator]` in a test binary,
   or `dhat`-style counting if already a dependency; don't add a heavy dependency) shows 0 per call after warm-up,
   and a test that the bytes are identical to the old path over many blocks (random and real-looking data, empty,
   truncated, corrupt).
4. **Measure:** `--fast-load-verify` still reports 0 mismatches (run once on x-left: `--devsave=90` or a cloth room
   such as kino07), and the cold load time of bvyt09 and kino07 before and after (x-left, 3 runs each, median).
   Faster is good; equal is fine; slower is a fail.

## Checks

- `tools/native.sh clippy`, `tools/native.sh build`, `tools/native.sh install-unity`, `tools/native.sh test`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "FastLoad|LoadHold|Cloth"`.
- `tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** don't open image files yourself. Judge results from logs, numbers and tests.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-allocs`).
    Headless runs are already muted. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`. Never touch
    windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. `tools/unity.sh`
  takes one machine-wide lock: never launch or close the Unity editor directly. A progress build may hold it for
  ~10 minutes; wait on it.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working. Don't end
  your turn to wait.

## When done

1. Write `.scratch/load-allocs/REPORT.md`:
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - then each change (file:line), the allocation counts before and after, the byte-equality tests, the
     `--fast-load-verify` result, the load times before and after, the checks with numbers, and the owner-check
     text (or "nothing to try").
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
4. Stop.
