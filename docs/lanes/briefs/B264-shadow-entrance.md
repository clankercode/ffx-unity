# B264 shadow-entrance: atel_shadow's missed decodes, entrance-0 quick saves checked live

Two native follow-ups from B255 and B254.

1. **atel_shadow misses direct decodes (B255 follow-up a).** `AtelInitBasicWork` (0x0086cb00, upstream
   helpers.rs:7521) and `AtelExecReturn`/`AtelExecReturn2` (0x00869350, signal.rs:613, reached from ffx-battle via
   helpers.rs:2787) call `atel_decode_signal` directly, so the opt-in `--shadow` recorder
   (`native/ffx-unity-core/src/atel_shadow.rs`) never sees those decodes. The C# VM then reads their bytes as engine
   changes. See `/data/projects/ffx-unity/.scratch/landed/hook-census/REVIEW.md` (read-only), "Follow-ups" 1, and
   its `census-table.md`.
   - Chain 0x0086cb00 and 0x00869350 in the shadow recorder (the same way B255 chained atel_shadow's three direct
     callers), so their decodes are recorded. Zero cost when `--shadow` is off.
   - A native test per new chain that fails without it; then a live `--shadow` run (a battle start and a script
     return) that shows the new records and no new lockstep mismatches.
   - Update the census row and `docs/upstream/ffx-rust-hook-table-bypass.md` with the result. Upstream stays
     read-only.
2. **Entrance-0 quick saves (B254 follow-up b).** Non-sphere 0x016f calls with entrance 0 (luca0100,
   lchb0201/0601/1300, bvyt1200, bsil0000 w0) make a quick save taken after them, on the same map and before the
   next map entry, load at entrance 0. See `/data/projects/ffx-unity/.scratch/landed/sphere-load/REVIEW.md`, item 4.
   - Check one live on a developer save (bsil0000 or a Luca room that a devsave reaches): run the script that makes
     the call, quick save, quick load. Say where the party lands, with a picture.
   - Entrance 0 is a real entrance in most rooms. If the load lands somewhere wrong (off the walk mesh, inside a
     wall, an unreachable spot), fix it for every such call, not one room: keep the entrance the party came in by
     when the call's entrance is 0 and not a sphere's, with a test. If it lands fine, say so and change nothing.

## Checks

- `tools/native.sh test` (and clippy); `tools/unity.sh check`; `tools/unity.sh test EditMode "Save|AtelShadow"`
  (adjust to the real class names).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/shadow-entrance tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/shadow-entrance/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; then each item's finding, fix,
tests (each failing without its fix), the live runs with pictures and the sweep.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "test only what you touched") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
  `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL code.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/shadow-entrance`.
  Developer saves only (never `~/.config/unity3d/` or `.scratch/owner-*`). `--exclusive` ≤300 s, windowed. Never
  touch windows on this machine's desktop. Make sure the player is built from your head (`xleft.sh sync`).
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/shadow-entrance/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
