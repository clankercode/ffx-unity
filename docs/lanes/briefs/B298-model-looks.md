# B298 model-looks: Rikku's braids swing, Jecht drawn whole, Bahamut's wheel on his back, azit04 walls

Owner bug reports (in-game report tool, builds 151-156, Remastered). Read-only copies are in
`/data/projects/ffx-unity/.scratch/owner-2026-12-14/reports/<name>/`.

1. `2026-12-13_1728_maca04` (Lake Macalania bottom, map 54, field): "rikku's braids/tassles don't have hair physics
   but should." `2026-12-13_1925_azit04` (Home, map 219): a picture of how funny her hair can get.
2. `2026-12-13_1735_znkd03` (Zanarkand harbour, map 249, cutscene): "jecht is not fully visible here, unsure why".
3. `2026-12-13_2309_nagi00` (Calm Lands, map 223, game menu): "Bahamut's idle pose here has the wheel at his feet
   instead of on his back."
4. `2026-12-13_1924_azit04` (Home Environment Controls, map 219): "some of the walls in this room don't appear to be
   drawn correctly".

## Do

1. **Rikku's braids (1).** B251 gave the braids/tassels pins, not physics. Put them on `ClothChainDriver` (the shared
   chain driver: sword tassels B46, cloth B208) with body capsules so they hang at rest and swing in motion, never
   through her body or head. Look at the azit04 picture first: say what made it "funny" (stretched, inverted, stuck)
   and make sure the fix covers it. Class: every character's hair/tassel chains that are pinned but should move (list
   them: Rikku, Yuna's hair tie, Kimahri, Wakka's tassel...), and say which now swing. Before/after pictures, idle and
   running, both looks if the chains serve both.
2. **Jecht (2).** Find why parts of his model are missing in that cutscene: a culled sub-mesh, a hidden part flag
   (B22/B40 hidden parts), a bounds/culling issue (B35 camera-cull), an HD/standard swap, or a draw-order/alpha
   problem. Fix the class (every model that hits the same cause), not Jecht alone.
3. **Bahamut's wheel (3).** In his idle pose (aeon in the field/menu, nagi00), the wheel sits at his feet. Find whether
   the wheel's bone/attachment is missing a parent in that clip (B172/B176 clip overrides, B203 retarget snap), or the
   menu model uses another pose. Fix where every aeon with a separate attached part gets it right; check all aeons'
   idle poses (picture sheet).
4. **azit04 walls (4).** Look at the picture, find which room geometry is wrong (missing faces, back-faces B174, far
   plane B220, layer order, a Remastered-only pass) and fix the class; census the rooms with the same cause.
5. Earlier lanes to read: B46 sword-tassels, B208 cloth-drape, B218 cloth-cull-root, B251 (braids pins), B22/B40
   hidden parts, B35 camera-cull, B172/B176 clip overrides, B203 retarget-snap, B174 backfaces.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Cloth|Hair|Model|Aeon|Anim|Room"` (the classes you touch).
  Tests for each fix, each failing without its change. Native: after any native change `tools/native.sh clippy`,
  `test`, `install-unity`.
- Live, pictures you look at yourself: Rikku idle + running (maca04 or any field), the znkd03 cutscene, Bahamut in the
  Calm Lands (or a warp + aeon summon), azit04; both looks where they differ.
- Cost: cloth chains main thread + GPU, mean + p95, with and without Rikku in the party.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/model-looks tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/model-looks/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- per report: the cause, the change, the class it covers, before/after pictures;
- the chain list and the aeon idle sheet;
- the tests (each failing without its change), the cost, the sweep;
- an owner-check text per item.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop. If one item needs much longer than the others,
report the done items as ready and the long one as a follow-up with its cause.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "all 3D animation
  smooth") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **The owner's reports** are read-only: read `report.md`, `screenshot.png`, `map.png`, `snapshot.txt` and
  `player-log-tail.txt`. Never load or copy their `last-save/`; reproduce on developer saves or warps. If no
  developer save reaches the place, say so in the report and use a warp.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/model-looks`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`), and after any native change run
    `tools/native.sh install-unity` first (a stale plug-in silently lacks new entry points).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures and clips stay in `.scratch/model-looks/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- Don't start your own independent review: when REPORT line 1 reads `ready <sha>`, the lead starts it.
