# B433 frame-telemetry: a per-frame timing breakdown of the whole loop, with a detailed in-game UI

Owner request 2026-12-16 (in chat), runner agy Gemini 4 Neon (high):

> possible bug or issue: at 1x the game feels like it's slightly in slow motion, but I can't really confirm that.
> let's build some detailed telemetry with a comprehensive UI to show execution timings per frame for all the major
> parts of the game loop (including plugins). We don't want to just measure the time between frames, but how long
> each frame takes to render, how long it takes to update plugins, how long it takes to get the next game tick, etc.

The goal is twofold: (a) answer "is ×1 really 30 ticks/s, and if not, where does the time go?"; (b) a lasting tool
the owner and lanes use to see where every frame's time goes, live.

## What is known

- **The ticks/s card exists (B408, landed 65356e976):** `Runtime/Debug/FpsHud.cs` (`-` key) has FPS and TK/S tabs;
  `Runtime/Debug/TickMeter.cs` gives ticks/s per 0.25 s window against the expected rate (30 at ×1). Reuse it; don't
  duplicate it.
- **F9** (`Runtime/FpsOverlay.cs`, `FrameHistory`) shows the last 240 frame gaps (FPS, mean, p50, p99, worst).
- **Unity-side work:** `Runtime/Debug/FrameTimeRing.cs` (B231) already reads main-thread work minus waits
  (ProfilerRecorder "Main Thread" less `Gfx.WaitForPresentOnGfxThread` and `WaitForTargetFPS`), the render thread and
  the GPU (FrameTimingManager; Linux OpenGLCore has no GPU timer: say "unavailable", never 0).
  `Runtime/Debug/BenchSamples.cs` `BenchProbe` names probes (`frame/late`, `render/frame`, and the effect/pose/cloth
  probes); the camera-cutscene self-test prints them. Mods: `Runtime/Modding/ModRuntime.cs` `LastFrameTicks` (the Lua
  mods' time a frame), `ModBudget`.
- **The game thread (native):** `native/ffx-unity-core/src/host_cost.rs` (lane N3) times `PApplication::frame`,
  `animate`, `updateFFX` (the game's update), `render` (the game's own draw recording on the null back end), the flip,
  the limiter's sleep outside the frame, and the `Sg_FrameSync` ticks per update and `Sg_CanSpeedUp` answers. It is
  hooked only with `FFXU_HOST_COST=1` (`--host-cost`) and reports totals, not per-frame rings. docs/performance.md
  "What a frame cost" has its table: the game's render pass was over half of a field frame at ×1 and Baaj ran 11.7
  updates/s (2.59 ticks each). That is the likely kind of cause for "slightly slow at ×1": the game thread missing its
  33.3 ms tick deadline while the display runs fast.
- The game runs on its own thread; Unity draws from snapshots (`SnapshotTicks`, `SnapshotUpdates`). "How long it
  takes to get the next game tick" = the game thread's update time, its render-recording time, its waits, and the
  wall time between snapshots as Unity sees them.

## Do

1. **Always-available, cheap per-frame timings** (no `--host-cost` needed): make the native host-cost timers cheap
   enough to run on demand while the telemetry view is open (a hook that is installed at start-up but records only when
   enabled, an atomic flag; off = no cost you can measure), feeding a lock-free per-game-update ring (update ms, game
   render ms, flip/wait ms, sleep ms, ticks this update, speed-up answer). Export it with a `ffxu_` call that copies the
   newest N rows into a caller buffer (0 B/frame on the C# side). If hooking at run time is unsafe, a setting/flag
   that installs them at start-up is fine: say which and why.
2. **Unity side per display frame:** main-thread work split into named parts: game-snapshot read/apply (GameHost),
   StateView3D/world update, effects, cloth/pose, cameras, UI (UI Toolkit update + layout), **mods (Lua, per mod
   too)**, render pipeline main-thread recording, waits (present, target FPS, vsync), plus render thread and GPU. Use
   `ProfilerRecorder`/`ProfilerMarker` and the existing `BenchProbe` names where they exist; add markers only where a
   major part has none. A ring of 600 frames.
3. **The view: a "Frame telemetry" panel** (F9's panel grows into it, or a new launcher entry plus a key; F9 stays as
   it is if a new key is cleaner; say which): a stacked bar per frame (each part a colour, legend), a 30 Hz-tick lane
   under it (each game update as a bar: its update, game render and wait; red when it missed its 33.3 ms at ×1, scaled
   by the speed), number columns per part (last, mean, p95, p99, max over the window), and on top **the verdict line**
   for the owner's question: `game ticks/s 29.8 (expected 30 at ×1) · game-thread busy 78% · missed deadlines 3/s ·
   display 144 fps · main work 4.1 ms`. Click or hover a frame bar to freeze it and read every part. Pause/resume, window
   0.5 s / 2 s / 10 s. Draggable, position kept, both looks, mouse/keys/pad, scale with `DevPanelScale`.
4. **Export:** a button (and `--telemetry-csv=PATH` for runs) writes the rings as CSV for analysis; the bug report
   gets a short summary block of the game-thread numbers next to its existing `## Frame times`.
5. **Answer the owner's question in REPORT.md:** with the new tool, measure ×1 on x-left (`--exclusive`) in at
   least: devsave 7 Besaid field, devsave 1 Baaj, devsave 15 Kilika woods, a devsave 7 battle, a cutscene. Report
   ticks/s against 30, where the missing time goes, and whether "slow motion at ×1" is real. If it is, name the cause
   and the follow-up lane; don't fix the game's speed in this lane.
6. Tests that fail first: ring wrap, percentiles, export rows, missed-deadline rule at ×1/×2/×4, telemetry off = no
   hooks recording and 0 B/frame, panel open costs ≤0.1 ms main thread (measure it and state it).

## Checks

- `tools/native.sh clippy` and `tools/native.sh test linux` (native changes), `tools/native.sh build linux` and
  `install-unity linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Telemetry|FrameTime|FpsHud|TickMeter|BenchSamples|HostCost|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/frame-telemetry`, developer saves only: pictures of the
  panel in both looks (field, battle), the ×1 measurements above, cost with the panel closed vs open (main/render/GPU
  mean + p95).

## Not this lane

- Fixing a too-slow ×1 (a follow-up lane with the measurements). Changing the FPS card's TK/S tab (B408 is done).
