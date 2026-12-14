# B305 hanging-braids: Rikku's braids, Yuna's hair tail and Kimahri's mane hang with gravity

Owner bug reports (in-game report tool, Remastered). Read-only copies are in
`/data/projects/ffx-unity/.scratch/owner-2026-12-14/reports/<name>/`.

- `2026-12-13_1728_maca04`: Rikku's braids and tassels move without hair physics.
- `2026-12-13_1925_azit04`: Rikku lies down with Tidus over her, and her braids stick straight up, stiff and
  against gravity.

B298 `model-looks` found the cause (its report: `.scratch/landed/model-looks/REPORT.md` once landed; until then
`/data/projects/ffx-unity-wt/model-looks/.scratch/model-looks/REPORT.md`, "Item 1"):
- B245 `HairSurface` takes Rikku's braid and feather cards out of the game's cloth
  (`ClothView.SetBase(item, int.MinValue, 0)`).
- It moves them only with a head-space spring (`PartyHairProfile.Rikku`, 4 chains, `_FfxuHairDisp0..3` in
  `ClassicSurface.hlsl`). That is an offset around the head's rest pose, not a hanging chain in world space, so
  when she lies down the braids keep their head-space shape and point up.
- The same path serves Yuna's hair tail/tie and Kimahri's mane (Remastered).
- `ClothChainDriver` (`Animation/ClothChains.cs`) exists only for replacement models today.

## Do

1. **Hanging chains for the HairSurface set** (Rikku c007/c107 braids + feathers, Yuna c002/c102 tail/tie,
   Kimahri c004/c104 mane), Remastered: world-space chains with gravity, damping and a length limit, rooted at the
   HairSurface knots, colliding with head and body capsules (no hair through the shoulders or face). Reuse
   `ClothChains.cs` / `ClothChainDriver` where it fits; B302 `x2-models` is adding a gravity drape and body capsules
   there too, so merge `ffxu-dev` often and keep one shared implementation, not two.
2. **Rest shape.** Standing still, the hair must look as it does today (the authored shape), within a small
   tolerance; gravity shows when the head tilts or the body lies down. Lying down (azit04) the braids fall to the
   ground side.
3. **Smooth at every speed** (RULES "all 3D animation smooth"): simulate per drawn frame with interpolation, stable
   at ×1-×8 and at 30-240 fps; no explosion after a room change, a cut, a teleport or a load (reset to rest).
4. **Classic is unchanged** (PS2 cloth). No other character's cloth or hair changes (Lulu's braids, Auron's coat,
   Wakka's tail, sword tassels, B208 drape, B194 sleeves).
5. **Cost.** Measure main thread and GPU (mean + p95) with three characters in view, A/B on/off. Budgets are guides
   (aim ≤ +0.2 ms main); no per-frame allocation.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Hair|Cloth|ModelDetail|PartyHair"` plus tests for the
  chain (gravity direction when lying down, rest shape when standing, reset after a teleport), each failing without
  its change.
- Live, both looks, pictures you look at yourself (in `.scratch/hanging-braids/`): Rikku, Yuna and Kimahri idle and
  running; a lying-down or strongly tilted pose (azit04's scene on a developer save or warp, else a pose from the
  pose tool); a before/after sheet.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hanging-braids tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/hanging-braids/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- the chain design, the capsules, the rest-shape error, the reset rule;
- the pictures, the tests (each failing without its change), the cost A/B, the sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "all 3D animation
  smooth") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in `/data/projects/ffx-unity-wt/hanging-braids`. Never edit the main tree, never
  push, never run `tools/wt.sh land`.
- **The owner's reports** are read-only: read `report.md`, `screenshot.png`, `snapshot.txt`, `player-log-tail.txt`.
  Never load or copy their `last-save/`; reproduce on developer saves or warps.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hanging-braids`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`); after any native change run
    `tools/native.sh install-unity` first.
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures and clips stay in `.scratch/hanging-braids/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
