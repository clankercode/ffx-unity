# B302 x2-models: Yuna's and Rikku's FFX-2 models in FFX (feasibility first)

Owner request (2026-12-14): "since we read the game files, ffx-2 game files are next to them. make an option to swap
yuna and/or rikku's model in ffx and use their ffx-2 model instead. we should first figure out if this is feasible,
like hopefully there aren't too many differences between each game's models."

The owner's Steam install holds both games: `data/FFX_Data.vbf` (what FFXU reads today, `native/ffx-import`,
`ffx_vbf::Archive`) and `data/FFX2_Data.vbf` beside it. Both are read-only.

## Part 1: feasibility (do this first, report, then go on only if it is feasible)

1. **Find the models.** Open `FFX2_Data.vbf` with the same archive reader (read-only, nothing extracted into git).
   List the FFX-2 character model files for Yuna and Rikku (field and battle; there may be several dresspheres:
   start with the default Gunner / Thief looks). Note paths, sizes and formats.
2. **Compare with FFX's.** For each of Yuna's and Rikku's FFX models (`native/ffx-import/src/chars.rs`, `rig.rs`,
   `morph.rs`; the HD models FFXU already loads) compare with the FFX-2 ones:
   - file format and version (same container and mesh/skin layout, or a different one);
   - the skeleton: bone count, names/ids, hierarchy, rest pose and scale. FFX's animations drive the model by bone,
     so this is the key question: can FFX's field/battle animations drive the FFX-2 mesh, directly or by a bone map;
   - materials, textures and their formats; face/blink/mouth parts (FFXU's jaw and blink layer, B132/B176);
   - attachment points (weapon in hand, Rikku's goggles, hair/cloth that FFXU simulates: B208 cloth, B245 hair).
3. **Try one.** If the formats match closely enough, load Rikku's FFX-2 field model in place of FFX's in one room on a
   developer save (a dev-only flag), standing idle and walking, both looks. Pictures you look at yourself: does it
   stand, animate, hold together, and face the right way.
4. **Write the verdict** in `.scratch/x2-models/FEASIBILITY.md` and commit it (`git add -f`): what matches, what
   differs, what a full swap would need (bone map, retarget, missing parts, battle models, cutscenes, weapons,
   overdrives), a rough size of the work, and a recommendation: build it, build a smaller version (field only, one
   character), or stop. Send the lead the verdict before building anything larger than the dev-only test.

## Part 2: the option (only if Part 1 says feasible and the lead says go)

- Settings › Graphics › Character models: "Yuna: FFX / FFX-2" and "Rikku: FFX / FFX-2", default FFX, saved in
  `UserSettings`; plus `--x2-yuna` / `--x2-rikku` for one run. Remastered only, or both looks if the FFX-2 model has
  both (say which).
- Loaded from the owner's own `FFX2_Data.vbf` at run time like every other game asset; if the file is missing, the rows
  are greyed with "FFX-2 data not found". Nothing of either game goes into git.
- Every place the character is drawn uses the swap or falls back cleanly: field, battle, cutscenes, menus' 3D
  previews and portraits. List any place that can't, and fall back to the FFX model there rather than break.
- Cost: loading and per-frame cost within budget (main thread, render, GPU, mean + p95); no leaks across swaps, F7,
  rooms and battles.

## Checks

- `tools/native.sh clippy` and `test` if you touch native; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "<your classes>"`. Tests for the loader and the bone map, each failing without its
  change.
- Pictures and a short clip (field idle and walk; a battle turn) of each swapped character, both looks; look at them
  yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-models tools/xleft.sh sweep 7 15 27` stays exact (the option is off by
  default).

## Report

`.scratch/x2-models/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>` (after Part 1 alone, `blocked` with the verdict is a fine stop);
- the feasibility findings, what was built, the tests (each failing without its change), pictures, cost, sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "all 3D animation
  smooth") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Game files:** the game folder is read-only. Read `FFX2_Data.vbf` in place; any extracted files stay in
  `.scratch/x2-models/` (never git) and are deleted when you finish. Nothing derived from either game goes into git.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-models`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
