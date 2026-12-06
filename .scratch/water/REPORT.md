ready ab9b0725

# R11 water: report

Lane `water`, Remastered only. The owner's request of 2026-12-06: "we should be able to see through the water more in
general. also in remastered gfx the water should show some actual reflections like it would irl". `ab9b0725` is the lane
with `ffxu-dev` at `92601fa9` merged; `ffxu-dev` has nothing newer.

## What the player gets

- **Settings › Graphics › Water:** Classic, Clear, or Clear with reflections (the default in Remastered).
- **Reflection quality:** High (the mirror at half the view's size) or Low (a quarter). Both rows are read every frame,
  so a change shows on the next frame. Under the Classic look (F7) the game's water draws as before, whatever the rows
  say.
- **Clear:** the floor shows through the water by depth, and fades into the game's own water colour. The game's waves,
  colours, foam and refraction stay.
- **Clear with reflections:** the water shows a real mirror image of the room, rippled by the game's own normal maps and
  strongest at grazing angles.

## How, and why this method

- **Seeing in.** The camera's depth behind the water gives the length of water the view ray crosses. The floor shows by
  Beer-Lambert over 3 m of water (6 m on the clearer step); deeper water takes the hue of the game's water colour, so
  deep water stays deep. Where no floor is modelled (past 900 units, or the sky behind it), the game's look stays.
- **Reflections: a planar mirror (chosen).** A second camera, mirrored about the room's main water plane, draws the room
  before the world camera: an oblique near plane on the water, no SSAO, shadows or post, no 2D layers and no water.
  It shows what the eye cannot see: the boardwalk's underside, characters facing away, the sky behind the camera.
  It is drawn only while the eye is above the plane and the water is in view.
- **Why not screen-space.** It was built too (`--water-reflect=ssr`, in the gallery) and can only reflect what is
  already on screen: a dock's posts lose their tops at the screen's edge, and a character seen from behind reflects
  their back. Its mean cost is lower, but its p95 is not: at Luca its GPU p95 is 0.71 ms above Classic, where the
  mirror's is 0.13 above.
- **The game's own mirror.** In the Kilika woods river the game draws the land a second time, upside down. Those parts
  are hidden while the mirror draws, so nothing is doubled; they come back with Clear, Classic or F7.
- The rules are in `WaterRules` with 13 EditMode tests; `Water.hlsl` does the same arithmetic per pixel. More in
  `Assets/FFXU/Runtime/Look/Water/README.md`.

## A bug the lane found and fixed

The mirror's inverted culling stayed on for the main camera: every one-sided face vanished, in Classic too, while every
state check passed. Fixed in `27335bba`. The self-test now takes a Classic picture before any mirror was ever drawn
in the run and compares it with Classic after the mirror drew, at one held moment: 0.00 % of the picture differs in
every room it ran in. (The lead's question about the dock's missing floor: the 068 player shows the floor and the sea
on save 71; the cause was this lane's culling leak and shots taken before the room was shown, not `ffxu-dev`.)

## Checks

| Check | Where | Result |
| --- | --- | --- |
| `--selftest-water`, the Kilika dock, save 71 | x-boss, player built at `34fbe39a` | PASS; mirror 241/241, 240/240, 241/241 frames at ×1, ×2, ×4 |
| `--selftest-water`, Luca's Number 5 Dock from the harbour | x-boss, same player | PASS; 240/240, 240/240, 241/241 frames |
| `--selftest-water`, Besaid lagoon, Luca, Kilika woods river, Besaid port, Macalania road | x-boss and x-left | PASS in each; Classic 0.00 % changed after the mirror |
| Rooms without a level plane: `klyt01` (a water material, no plane), `maca04` (the lake bottom) | x-boss | PASS: Clear works, no mirror is drawn |
| Rooms with no water material: `luca01`, `maca00`, `maca02`, `maca03` | x-boss | refused at once, as the check says |
| EditMode, filter `WaterRules` | this machine | 18 passed of 18 (13 `WaterRulesTests`, 5 `FallingWaterRulesTests`) |
| EditMode, the full suite, at `ab9b0725` | this machine | 1643 total, 1636 passed, 0 failed, 7 skipped |
| `tools/xleft.sh sweep 7 15 27` | x-left, players at `630842dc` and `34fbe39a` | 3/3 exact both times |
| 60 fps clips, 3 s per option, all three views | x-left window | 180 or 181 frames each; frame gap median 16.7 ms, p95 at most 17.4 ms |

The full suite hit only the known flake (`ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos`) in one of three
runs and was clean in the other two. Between `34fbe39a`, the player the checks ran on, and `ab9b0725` lie one other
lane's test file and a brief: no runtime code, so the player is the same.

## Cost

x-left with the GPU to itself, uncapped, Vulkan, 2560×1440 was not possible: the window is clamped to 1861×1024, so all
figures are at that size. Main-thread work is the work minus its waits; the frame gap is left out here.

| Room | Option | Frames | Main work, mean | p95 | p99 | Render, mean | p99 | GPU, mean | p95 | p99 | Main / render / GPU vs Classic |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Kilika dock (save 71, the game's camera) | Classic | 1046 | 2.16 | 3.66 | 4.05 | 0.79 | 1.13 | 2.65 | 3.79 | 3.81 | +0.00 / +0.00 / +0.00 |
| Kilika dock (save 71, the game's camera) | Clear | 1037 | 2.19 | 3.74 | 4.13 | 0.81 | 1.15 | 2.67 | 3.83 | 3.85 | +0.02 / +0.02 / +0.02 |
| Kilika dock (save 71, the game's camera) | Clearer | 1053 | 2.18 | 3.68 | 4.16 | 0.77 | 1.11 | 2.63 | 3.81 | 3.82 | +0.02 / -0.02 / -0.02 |
| Kilika dock (save 71, the game's camera) | Screen-space | 1058 | 2.17 | 3.69 | 4.17 | 0.77 | 1.17 | 2.66 | 4.18 | 4.21 | +0.01 / -0.02 / +0.01 |
| Kilika dock (save 71, the game's camera) | Planar, Low | 863 | 2.92 | 4.52 | 4.99 | 1.07 | 1.53 | 3.18 | 4.06 | 4.07 | +0.75 / +0.28 / +0.53 |
| Kilika dock (save 71, the game's camera) | Planar, High | 863 | 3.04 | 4.59 | 5.18 | 1.07 | 1.52 | 3.18 | 4.26 | 4.28 | +0.88 / +0.28 / +0.53 |
| Kilika dock (save 71, the game's camera) | Planar, High, F0 0.15 | 867 | 2.93 | 4.46 | 4.84 | 1.06 | 1.49 | 3.16 | 4.25 | 4.27 | +0.77 / +0.27 / +0.51 |
| Luca, Number 5 Dock (the gallery's camera) | Classic | 1571 | 1.30 | 3.53 | 4.12 | 0.64 | 0.96 | 1.69 | 1.92 | 1.93 | +0.00 / +0.00 / +0.00 |
| Luca, Number 5 Dock (the gallery's camera) | Clear | 1556 | 1.38 | 3.65 | 4.12 | 0.62 | 0.95 | 1.71 | 1.96 | 1.97 | +0.08 / -0.02 / +0.02 |
| Luca, Number 5 Dock (the gallery's camera) | Clearer | 1532 | 1.31 | 3.57 | 4.06 | 0.66 | 0.95 | 1.72 | 1.96 | 1.97 | +0.00 / +0.02 / +0.03 |
| Luca, Number 5 Dock (the gallery's camera) | Screen-space | 1562 | 1.33 | 3.58 | 4.19 | 0.64 | 0.95 | 1.76 | 2.63 | 2.64 | +0.03 / +0.01 / +0.07 |
| Luca, Number 5 Dock (the gallery's camera) | Planar, Low | 1298 | 1.79 | 4.14 | 4.65 | 0.79 | 1.20 | 1.95 | 2.02 | 2.03 | +0.49 / +0.16 / +0.26 |
| Luca, Number 5 Dock (the gallery's camera) | Planar, High | 1316 | 1.78 | 4.02 | 4.47 | 0.80 | 1.13 | 1.98 | 2.06 | 2.06 | +0.48 / +0.16 / +0.29 |
| Luca, Number 5 Dock (the gallery's camera) | Planar, High, F0 0.15 | 1280 | 1.84 | 4.18 | 4.68 | 0.81 | 1.24 | 1.98 | 2.06 | 2.06 | +0.53 / +0.18 / +0.29 |
| Luca, Number 5 Dock (the game's camera: no water in view) | Classic | 1584 | 1.28 | 3.54 | 4.11 | 0.63 | 0.94 | 1.66 | 1.93 | 1.94 | +0.00 / +0.00 / +0.00 |
| Luca, Number 5 Dock (the game's camera: no water in view) | Clear | 1565 | 1.31 | 3.58 | 3.99 | 0.64 | 0.93 | 1.69 | 1.94 | 1.95 | +0.03 / +0.01 / +0.04 |
| Luca, Number 5 Dock (the game's camera: no water in view) | Clearer | 1553 | 1.31 | 3.56 | 4.02 | 0.65 | 0.92 | 1.72 | 1.94 | 1.96 | +0.02 / +0.02 / +0.06 |
| Luca, Number 5 Dock (the game's camera: no water in view) | Screen-space | 1550 | 1.31 | 3.56 | 4.02 | 0.64 | 0.94 | 1.70 | 1.96 | 1.97 | +0.03 / +0.01 / +0.04 |
| Luca, Number 5 Dock (the game's camera: no water in view) | Planar, Low | 1327 | 1.79 | 4.05 | 4.51 | 0.77 | 1.16 | 1.95 | 2.01 | 2.02 | +0.51 / +0.14 / +0.29 |
| Luca, Number 5 Dock (the game's camera: no water in view) | Planar, High | 1316 | 1.79 | 4.10 | 4.67 | 0.78 | 1.14 | 1.96 | 2.09 | 2.09 | +0.51 / +0.15 / +0.31 |
| Luca, Number 5 Dock (the game's camera: no water in view) | Planar, High, F0 0.15 | 1310 | 1.77 | 4.12 | 4.51 | 0.80 | 1.18 | 1.99 | 2.09 | 2.10 | +0.49 / +0.18 / +0.33 |
| Macalania road, mcyt00 (the game's camera) | Classic | 1052 | 2.10 | 5.62 | 5.96 | 0.70 | 1.01 | 2.51 | 2.76 | 2.77 | +0.00 / +0.00 / +0.00 |
| Macalania road, mcyt00 (the game's camera) | Clear | 1068 | 2.12 | 5.69 | 6.10 | 0.67 | 1.02 | 2.49 | 2.79 | 2.79 | +0.02 / -0.03 / -0.02 |
| Macalania road, mcyt00 (the game's camera) | Clearer | 1063 | 2.08 | 5.64 | 6.09 | 0.69 | 1.03 | 2.48 | 2.80 | 2.81 | -0.02 / -0.01 / -0.03 |
| Macalania road, mcyt00 (the game's camera) | Screen-space | 1064 | 2.08 | 5.61 | 6.07 | 0.70 | 1.04 | 2.51 | 3.21 | 3.23 | -0.02 / +0.01 / -0.00 |
| Macalania road, mcyt00 (the game's camera) | Planar, Low | 856 | 2.90 | 6.40 | 6.78 | 0.90 | 1.26 | 2.81 | 2.83 | 2.84 | +0.80 / +0.20 / +0.30 |
| Macalania road, mcyt00 (the game's camera) | Planar, High | 886 | 2.83 | 6.30 | 6.71 | 0.89 | 1.24 | 2.85 | 2.89 | 2.90 | +0.73 / +0.19 / +0.34 |
| Macalania road, mcyt00 (the game's camera) | Planar, High, F0 0.15 | 863 | 2.85 | 6.33 | 6.71 | 0.91 | 1.24 | 2.86 | 2.90 | 2.90 | +0.75 / +0.21 / +0.35 |

- **Clear** costs nothing measurable: within 0.08 ms of Classic on every thread, and the GPU within 0.06 ms.
- **The planar mirror** costs +0.29 to +0.53 ms GPU, +0.15 to +0.28 ms render thread and +0.48 to +0.88 ms main work.
  The dock is the dearest of the three rooms (the draws per room were not counted).
- **Low costs almost the same as High** (GPU 0.00 to 0.04 ms less): the mirror's cost is in drawing the room a second
  time, not in its pixels. The Low step is in the gallery for the owner to see; it buys little.
- **Screen-space** costs 0.00 to +0.07 ms GPU on average and more at p95 (+0.39 ms at the dock, +0.45 on the
  Macalania road, +0.71 at Luca).
- The aim was about 0.5 ms GPU at 2560×1440; the dock is at 0.53 ms at 1861×1024.

## Gallery and survey

- Choice gallery: http://x-boss:10435/ffxu/water/index.html. Three views: the Kilika dock as save 71 shows it, the Besaid
  lagoon and Luca's Number 5 Dock. Each option has a still per view and a 3 s clip; the dock and Luca have a cost table.
  Two questions: how clear (Classic, Clear 3 m, Clearer 6 m) and which reflections (planar High, planar Low,
  screen-space, planar with F0 0.15). The answer server still runs (port 43117, log `~/served-html/ffxu/.water-server.log`).
- Survey of six water kinds, each in the Classic look and in Remastered at the same camera:
  http://x-boss:10435/ffxu/water/survey.html. The table of every water material is in the water README.

## Lua

Nothing is exposed to Lua. The setting is a normal Settings row (`UserSettings`: Water, Reflection quality) that
`WaterRuntime` reads every frame. No game setting reaches Lua on `ffxu-dev` today (`ffxu.settings` is a mod's own
table; `ffxu` has `state`, `ui` and `request.speed|pause|quick_save`). A mod that wants the look needs a setter there,
such as `ffxu.request.water("clear")`; that belongs to the Lua API lane, which owns `ModHost`.

## Not as the brief expected

- **Macalania has no gallery view.** Lake Macalania's rooms (`maca00`, `maca02`, `maca03`) hold no water material: the
  lake is ice there. The road over the lake (`mcyt00`) has a huge sheet far below the path, and it lies in the game's
  fog: every option draws it the same. It is in the survey with that note, and its cost is in the table.
- **Cost at 2560×1440** could not be measured with the GPU to itself (above).
- `lchb02` reached by a warp draws dark and unlit (a blue cave, not the harbour a player sees), so Luca's gallery view
  is `lchb05`.
- `klyt01` (Kilika, the Pilgrimage Road) has a water material but no level plane, so it gets Clear and keeps the cube.

## Follow-ups, not done here

- The Low reflection step saves almost nothing. Either drop the row or make Low mean something (fewer layers in the
  mirror), once the owner has seen both.
- The mirror's main-thread work (+0.5 to +0.9 ms) is the second camera's culling and draw submission. If it matters
  after the owner's pick, the mirror could skip small draws.
- A Lua setter for the water look (Lua API lane).
- Cost at 2560×1440 needs a box whose desktop is that size.

## Where

- Code: `Assets/FFXU/Runtime/Look/Water/` (`WaterRuntime.cs`, `WaterRules.cs`, `Water.hlsl`, `WaterSelfTest.cs`,
  `README.md`), `Shaders/ClassicSurface.hlsl`, `Shaders/Resources/ClassicWater.shader`, `UserSettings.cs`,
  `OptionsPanel.cs`, `StateView3D.cs` (`LoadHolding`), tests in `Assets/FFXU/Tests/EditMode/WaterRulesTests.cs`.
- Flags: `--selftest-water`, `--water=classic|clear|reflections`, `--water-quality=low|high`, `--water-reflect=planar|ssr`,
  `--water-clarity=default|clearer`, `--water-shots=DIR`, `--water-clip=S`, `--water-cost=S`, `--water-cam=...`,
  `--water-warp=MAP`, `--water-debug=floor|reflection`, `--water-f0=F`.
- Evidence in this folder: `cost-*.txt`, `cost-table.md`, `runs/*.log`, `tests/*.log` and `*.out`, `views.json`, the
  scripts that built the gallery and the survey (`fill.py`, `survey.py`, `final.sh`).
