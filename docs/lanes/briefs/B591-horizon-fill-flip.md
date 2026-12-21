# B591 horizon-fill-flip: the picture turns upside down when an own camera leaves a room's seal

**WITHDRAWN 2026-12-22: no bug.** B588 retracted the finding. On Vulkan, FrameClip writes raw frames bottom-up
(`frames.csv`: "rows from the top: False") and `encode.sh` flips them when it encodes a take. Every "flipped" sample
was a raw frame from a run that failed the audio gate and was never encoded; every "upright" one was an encoded take.
A raw shot-22 frame flipped by the encoder's `vflip` is upright. Lane stopped before any code; read raw frames through
`encode.sh`'s orientation rule.

Found by B588 showcase-clips (no owner report yet). Its scouts are under the B588 lane's scratch
(`/data/projects/ffx-unity-wt/showcase-clips/.scratch/showcase-clips/takes/`, runs s33g, s33h, s33i and r21/r22; read
only, copy what you need into your own `.scratch/horizon-fill-flip/`).

## What is known

- Gagazet room 244 (`mtgz01`), developer save as in B588's s33 scripts, showcase orbit radius 200, 80 up: every
  captured frame is upside down from frame 0. Flipped top to bottom, a sky-on frame matches the `--no-sky` frame
  (mean difference 7-12/255, against 32-53 unflipped).
- The camera pose is upright on every logged frame (up y +0.95, projection not flipped). The room's game camera
  has up (0.184, 0.905, 0.385). This is not a camera or roll problem.
- `--water=off`: still flipped. `--no-sky`: upright. `--no-clear-gaps` with the sky on: upright. So the cause is
  B120's `HorizonFillPass` (`Runtime/HorizonFillPass.cs`), possibly with the skirts. It runs only with an own camera
  and the sky on, and it is skipped while the eye is inside the room's `OpaqueSeal` (`ContainsCamera`). The push
  takes that kept the eye inside the gorge were upright because the pass never ran.
- The pass sets `requiresIntermediateTexture = true`. B588's unproven guess is that this changes URP's final
  blit / Y-flip on Vulkan (`frames.csv`: "rows from the top: False; Vulkan"). Other passes set it too
  (`CutsceneCap`, `ClassicPost`, `RoomSideFill`, `AntiAliasingPass`, `FallingWaterRuntime`, `Ui2dOverlayPass`), so
  find whether the fault is in this pass's own blit or render target handling (most likely), or in how the
  intermediate texture is set up for every pass.
- Player impact: the Free camera (B458/B497/B520), the Third-person view (B41) and the Battle free camera (B528) can
  leave a room's seal with the sky on, so a player may see the whole picture upside down. Check whether the window
  itself is flipped, or only captured frames (B588 shoots through its own capture path), and say which.

## Do

1. Reproduce in the player on x-left, windowed: a Free-camera picture from outside the seal in room 244, and in two
   other rooms with a seal (e.g. Kilika `ptkl13`, where B120 began, and one Calm Lands room). Take the picture
   both from the window and from the capture path.
2. Find the cause in the pass (or the shared intermediate-texture path) and fix it for every room and every own
   camera. Keep B120's gap fill working: the Kilika blue band must stay gone.
3. A test that fails on today's code: e.g. a census or EditMode test of the pass's blit orientation for both
   `SystemInfo.graphicsUVStartsAtTop` cases, or a live self-test that reads back a frame outside the seal and
   checks sky above ground.
4. Check OpenGLCore as well as Vulkan (the owner sometimes runs OpenGLCore).

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, then
  `tools/unity.sh test EditMode "<filter>"` (HorizonFill|ClearGaps|RoomSideFill|your new tests).
- Live: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/horizon-fill-flip` on x-left, developer saves only, pictures before
  and after (window and capture), both looks, Vulkan and OpenGLCore. Sweep `7 15 27`. Cost of the pass before and
  after (GPU).

## Not this lane

- B588's showcase tooling (another lane is editing `ShowcaseClip`). Don't touch it.

Runner: Opus high (renderer, pictures).
