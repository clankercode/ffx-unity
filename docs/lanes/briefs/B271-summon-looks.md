# B271 summon-looks: Shiva's and Anima's summons in Remastered

Owner bug reports from build 150 (`9554d6b2`, Remastered, 3440×1440, 2026-12-13, mcyt06 Seymour). Read-only copies
(report.md, screenshot.png, snapshot.txt, player-log-tail.txt, last-save/) are in
`/data/projects/ffx-unity/.scratch/owner-2026-12-13e/reports/<name>/`.

- `2026-12-13_1604_mcyt06`: "some gfx glitching in the ice shards when shiva is summoned"
- `2026-12-13_1605_mcyt06`: "shiva's face upside down in her summon intro when reflected in ice shards"
- `2026-12-13_1606_mcyt06_2`: "some flickering of icey-cold-air effect around shiva's feet"
- `2026-12-13_1606_mcyt06`: "some gfx glitching during anima summon, the textures on the floor at least."

Anima's overdrive crash is lane B265, not this lane.

## Do

1. **Reproduce each one** in Remastered and in Classic. Look at the pictures yourself. Say for each whether Classic
   shows it too: if Classic does, compare with the game's own drawing (the reference oracle, `docs/reference-oracle.md`,
   where it reaches) before calling it a bug.
2. **Find the cause of each** and fix the class, not the instance:
   - **Ice shards (1604, 1605):** the shards reflect the scene. An upside-down face suggests a mirrored or flipped
     render target, a wrong reflection matrix, or a texture read with the wrong v (the planar mirror code, B204
     `mirror-params`, and the effect reflections, B186 `fx-reflections`). Check every effect that reflects, not only
     Shiva's.
   - **Cold air (1606_2):** a flicker suggests effect draws that come and go between updates, or a sort or depth
     fight (B261 `effect-hold`, the always-1x and game-frames blending).
   - **Anima's floor (1606):** the summon swaps or draws over the floor. Check the screen passes, the map layers and the
     effect textures while it runs.
3. **Tests:** EditMode tests that fail without each fix, where the cause allows one (a matrix, a flip, a sort key);
   live before-and-after pictures for each.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<the touched classes>"`; native checks if native changes.
- Live: Shiva's summon and Anima's summon, both looks, before and after, cropped and zoomed (still frames, plus a short
  60 fps clip for the flicker). Reach them with a developer save and `--battle=` where one gives Yuna with Shiva or
  Anima (`docs/dev-tools.md`). Where none does, the owner's read-only saves from the reports' `last-save/` folders:
  copy one only to the test box run folder, never into git, and delete the copies from both boxes when done.
- Cost of each fix: main-thread work, render thread and GPU, mean and p95, during the summon.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/summon-looks tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/summon-looks/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then, per report: the cause, the fix, Classic vs Remastered, the before-and-after pictures;
- the tests, each failing without its fix;
- the cost and the sweep;
- an owner-check text per item (what, where, which save).

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "frame time is
  work") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/summon-looks`.
  - Developer saves, plus the owner saves in the reports named above (read-only source; copies only on the test boxes,
    deleted after). Never open `~/.config/unity3d/` or any other `.scratch/owner-*` save.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data and saves:** nothing derived from the game and no save goes into git; keep them in
  `.scratch/summon-looks/`. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- You may use one subagent (Sonnet or Opus) if useful.
