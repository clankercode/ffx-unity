# B205 fast-paths-verify: prove the cutscene fast paths' untested branches

Found by B195 cutscene-smooth's review (2026-12-10). B195 moved two host hot spots to byte-exact Rust
(`updateBoundsFromSkeleton` 0x004f96a0 and `Ch_CalcElement` 0x00832760, in `native/ffx-unity-core/src/`
`calc_element.rs` and its neighbour), with `--fast-paths-verify` to compare each live call byte for byte against
the game's own function. 121,154 live calls matched, but five `calc_element` branches were never reached:
`given_world`, `given`, `quat`, `restore_66` and `id_206a`. B195's notes:
`/data/projects/ffx-unity/.scratch/landed/cutscene-smooth/`.

## Do

1. **Reach every branch:** find (from the host code and the game's scripts) which characters, motions or scenes use
   each of the five branches, then run `--fast-paths-verify` on developer saves, `--battle=` and `--warp` that
   reach them. Count calls per branch and mismatches. If a branch can't be reached by any tool we have, add a
   native unit test that feeds it recorded inputs and compares with a straight port of the host code, and say so.
2. **Any mismatch is a bug:** fix it so the branch matches byte for byte, with a test.
3. `calc_element.rs:873` and `:920` report "handled" after a failed call (seen only at shutdown): decide handled
   vs fallback so a failed fast call always falls back to the game's function; add a test.
4. The cutscene-smooth self-test's 60 s boot stage can run out on a cold data folder: give it 120 s like the
   others (B128).
5. **A census:** a verify sweep across one save per area we have developer saves for (at least 15 areas), as a
   script under `tools/` the release can run on demand. Report calls and mismatches per area.

## Checks

- `cargo clippy` and native tests (`tools/` build/install/test as RULES says); `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Cutscene|FastPath|Skeleton|Anim"`.
- The per-branch table (calls, mismatches) and the area census table in REPORT.md.
- kino02 ×2 still ≥ 55 updates/s; `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/fast-paths-verify`).
    Headless runs are already muted: don't pass `--mute`. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`; `--battle=...` and `--warp`/room tools reach most places). Never use an
    owner save and never open `~/.config/unity3d/`. Never touch windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`. The game folder,
  `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe. `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background and keep working.

## When done

Write `.scratch/fast-paths-verify/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
