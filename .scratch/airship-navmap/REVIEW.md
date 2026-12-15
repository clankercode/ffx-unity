land with follow-ups
reviewed head 16f015e04

# B380 airship-navmap: Opus-high review

Reviewed `git diff ffxu-dev...HEAD`. ffxu-dev was merged in at edf204f7d. The review fixed one bug, in 16f015e04.

## Findings

1. **Orbit hook wrote guest memory at ×1 and cut the last frame (fixed, 16f015e04).**
   - What the game does (`MsCameraMoveCalc` 0x7bda80): each update it draws frame/total, writes `frame+1`, and zeroes the total once `next > total`. So `Cam_6011(360)` runs 361 updates, and the last one draws the full turn.
   - What the lane did: its `advance_after_process` asked for `total = 0` once its own progress reached the base. At ×1 that write landed on update 360. The game's 361st update (the full-turn frame) was cut, CamWait ended one update early, and the "zero writes at ×1" rule was broken. Above ×1 it cut the last scaled frame in the same way.
   - Fix: the hook never asks for that write. The game ends every lane itself at ×1 and above.
   - New test `orbit_never_writes_at_x1_and_finishes_on_the_games_own_last_frame`:
     - It runs the game's step rule (pre-process write, then frame/total step, then advance).
     - ×1: 361 updates, 0 writes, last drawn fraction 1.0.
     - ×1.5, ×2, ×3: last drawn fraction 1.0, and the update count is `scaled_total + 1`.
     - On the lane head it failed at update 359 (log `review/orbit-fail-first.log`, exit 101). After the fix: 4/4.
2. **Overlay pass order matches the game.**
   - The game's `late()` order is UI prerender, then UI 2D VFX, then screen fade, then after-post.
   - The lane's `UiOverlayPass` runs at AfterRenderingTransparents+3, after the 3D effects and before ScreenPass (BeforeRenderingPostProcessing+2). So the fade/flash still covers the overlay, and nothing the game draws over UI prerender is moved under it.
   - This holds for route maps and full-screen single layers too: the pass only changes order against the 3D/VFX passes, which the game draws first.
3. **Docking heuristic is safe across rooms and languages.**
   - Census: `review/census-layers.tsv`, from `review/layer_bounds.py` over 36 map2d glbs, including all `hiku21..hiku30` copies.
   - Only hiku21..30 have a layer matching `IsLeftSidebarLayer`. Their docked layers have pxMin ≤ 124.2 and their undocked layers pxMin ≥ 160.3, so the 150 cut has a gap of more than 35 px on both sides.
   - Exactly 6 rooms are full-screen singles, as the lane listed.
   - hiku22's layer0 covers the full 512×448 canvas, but its alpha is only the HELP bar, so docking it is right.
   - The help text's leftDocked shift affects only hiku2100 w1 (anchor 0, borderless). w0 and w2 are framed and centred, and stay put.
4. **Voice hold rules are right.**
   - Only 3 style-1 windows with anchor ≠ 4 are open at a voice start: hiku2100 w1 and znkd1000 w1/w3. All three are corner HUD labels, not spoken lines (disassembly in `review/dis/`).
   - In my script census (`review/voice-gap.tsv`), the longest gap before a voice for a window not yet voiced is 10 explicit game ticks. `MAX_PRE_VOICE_TICKS = 30` counts game ticks, not real frames, so it holds the same at ×2 and ×3. The long-gap rows are windows that were already voiced.
   - Side effect (info): `is_dialogue_window` gained `!borderless_label`, and it is shared with `is_eligible` (the unvoiced per-page crawl lock). The same corner labels therefore also lose that lock. They are one-line HUD labels, so I expect no visible change; it is listed as a follow-up.
5. **Pictures.**
   - The lane's 8 pictures match its report.
   - My own at 32:9 (2560×720, both looks, before = build 192 / ffxu-dev, after = 16f015e04), in `review/pics/`:
     - Before: clouds draw over the HELP bar, buttons and bottom bar, and the sidebar floats inside the 16:9 box.
     - After: the UI is above the clouds, the sidebar is flush left, and the bottom bar and map stay centred.
   - A grey wedge at the far right edge (the 3D ocean plane running out) shows **in both builds**, so it is not caused by the lane → follow-up.
   - luca06 and mcfr00 (both looks, before/after, `pics/sheet-m107.png`, `sheet-m110.png`) are the same before and after. A room warp lands on their field scene, not the travel-map overlay.
6. **Orbit hook state.** I checked the following and found no path that leaves a lane scaled:
   - Room change and load: `TkInitScene` and `TkMenuJumpToLoadedScene` clear the orbits, and `MsCameraInit` clears all 3 cameras.
   - Camera resets: `MsCameraReset`/`ResetMove` untrack the lane.
   - Lane replaced: the retain step drops lanes whose curve or total changed.
   - Speed falling to ×1: one restore write of (base, round(progress)) only.

   Battle mid-orbit was not run live; it goes through the same scene-init clear.

## Fixes

- 16f015e04 `lane(airship-navmap): orbit hook never writes at x1 and lets the game end the lane` (+ test; fails first on the lane head).

## Checks (on 16f015e04 unless noted)

- Tests fail first on ffxu-dev code. A scratch commit (44ed137e7, reset afterwards) reverted the runtime behaviour and kept the APIs. All 8 new tests failed:
  - EditMode 112/108/4: the 4 MapLayers tests.
  - Native 747/4: 2 msg_skip and 2 orbit_camera tests.
- `tools/native.sh clippy`: clean.
- `tools/native.sh test`: core 751/0/2, plus the other crates' runs, all ok.
- `tools/native.sh build linux` + `install-unity linux`: ok.
- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test EditMode "MapLayers|RoomAspect|MessageView|MessagePages|LocalizedAssets|ClassicPost|Airship"`: 112/112.
- Player built (linux64, 0 errors).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-navmap-review tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, worst 9.225/255.
- Live on x-boss (headless, devsave 108):
  - airship-lang 32:9 PASS in both looks (`uiOverlay=True leftDocked=True`).
  - NavMap probe at ×3: orbit 14.97 °/s at ×1 and 14.98 °/s at ×3 (ratio 1.00); Cid → new map 0.945 s with no dead wait.
  - Room warps to 107/110: 2/2 in both looks, before and after.

## Follow-ups

- Grey wedge at the right edge of the NavMap at 32:9. The hiku21 3D ocean or backdrop does not reach the edge. It shows in ffxu-dev too.
- `borderless_label` also drops the unvoiced crawl lock for corner HUD labels (hiku2100 w1, znkd1000 w1/w3), through the shared `is_dialogue_window`. Split the predicate if a label ever needs the lock.
- Battle starting mid-orbit and save/load mid-orbit were not run live. Both go through the scene-init clear (code-checked only).
- The route-map travel overlay (luca06/mcfr00 world-map exit) was not captured live, because a room warp reaches only the field scene. The pass order there is the same code path as the NavMap.
