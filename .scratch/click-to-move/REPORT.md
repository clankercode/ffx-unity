# Lane B70 (`click-to-move`) — Report

## How a click becomes a walk
Left click, held drag re-aim, or single-finger short tap casts a ray from the active camera against `WalkMeshNav` (cached Unity-space walk-mesh triangles, built lazily off-thread or reused from `MapView`). Nearest open-triangle hit wins; blocked/off-mesh clicks snap to the nearest open triangle within 24 u, else do nothing. Zero-allocation A* + Simple Stupid Funnel string-pulling produces waypoints. Each walking frame projects the waypoint direction (with gentle sidestepping around standing NPCs) into the active view's frame and sets `GameInput.SyntheticStick`, which `GameInput.PadPoll` merges with slot-0 pad input before `GameInput.Turn` and `Bridge::put_pad` (sending `WM_DEVICECHANGE`/`DBT_DEVICEARRIVAL` on first attach so virtual pad 0 works without a physical pad). Walks stop on arrival, stuck (1.1 s), or cancel (key, stick, pad button, new click, menu, control lost, room change, Free camera). Native `ffxu_talk_targets` reads `CTRL0` active talkable workers (types 1–3) matching Atel checks; hover draws `TalkHoverOutline` + pointer cursor, click walks into reach, faces via `SetPlayerHeading`, and taps Confirm once (logging if the game would pick another worker rather than forcing). Settings: `Settings › Controls › Click to move` (default on; `--click-to-move=on|off`), fixed Controls row `Click to move / talk` (`Left click · Tap`), Classic & Remastered `WalkMarker`.

## Field clicks & suppression
Per `upstream/ffx-rust/docs/formats/platform.md`, `FFX.exe` uses mouse/touch only for PC screens/Iggy and its free camera; field gameplay reads no mouse buttons. `ClickToMoveController` hooks `GameInput.BeforeMousePoll` and calls `GameInput.WithholdLeftMouse()` so button 0 never reaches `ffxu_mouse_input` (`clicksLeaked=0`).

## Camera modes
**Game:** full hover/click/drag/tap. **Third & First person (decision):** mouse clicks are refused while locked for looking (`CursorLockMode.Locked`); unlocked pointer, touch taps, and active walks steer via `GameInput.Turn`. **Free:** refused.

## Self-tests & evidence (`.scratch/click-to-move/evidence/`)
- **Save 7 (`bsil00`, Remastered, x-left GPU 1861×1024 Vulkan):** PASS — far walk (76 u, `rem=2.4u`), 4-corner detour (`rem=3.2u`), key cancel, Third/First person locked-click refusal + walks, Datto hover outline + talk (`confirms=1`, `diffWinner=False`). Pictures: `evidence/save7-remastered/`; clip: `evidence/besaid-walk-60fps.mp4` (1860×1024, 60 fps, 69 frames).
- **Save 7 (`--look=classic`, x-boss):** PASS — Classic ring & golden outline (`evidence/save7-classic/`).
- **Save 18 (`klyt05`, Kilika, x-boss):** PASS — 3-waypoint far walk, second walk, key cancel, Third/First person, Kimahri hover + talk (`evidence/save18-kilika/`).
- **Save 12 (`slik04`, 2D room, `scene3d=False`, x-boss):** PASS — 6-corner walk, 7-corner detour, key cancel, save-sphere hover + Confirm opened Save menu (`evidence/save12-2d/`).

## Cost (`--exclusive` on x-left, save 7, 1861×1024 Vulkan)
`GPU during the run: others 2.9% on average, 3.8% at most (08:34:26 CrGpuMain:1.7,Xwayland:1.1,gnome-shell:1.0), over 8 samples; GPU busy 27% on average; shader clock 800-800 MHz, memory clock 500-875 MHz; box CPU busy 29% on average, 49% at most`
- **Idle** (433 f): `ctrlBytes=0`, `ctrlRays=0`, `ctrlMean=0.0012 ms`; `mainWork` 1.81/6.32 ms, `render` 0.92/1.24 ms, `gpu` 3.77/3.79 ms, `gap` 6.95/9.58 ms (mean/p95).
- **Walking** (193 f): `ctrlBytesPerFrame=0.0`, `ctrlMean=0.1086 ms`; `mainWork` 2.26/9.47 ms, `render` 0.91/1.38 ms, `gpu` 3.74/3.80 ms, `gap` 8.19/10.55 ms (mean/p95).

## Checks (post-merge `ffxu-dev`)
`native.sh clippy` 0 warnings; `native.sh test` 284 passed / 0 failed + 3/3 integration; `unity.sh check` ok; `unity.sh test` 1260 passed / 0 failed / 7 skipped (13 `ClickToMoveTests`); `--selftest-controls` PASS; `check-privacy.py` clean; `xleft.sh sweep 7 15 27` 3/3 PASS exact match (mean RGB diff 9.205 / 6.910 / 6.669). Both boxes' run folders cleaned; only cited evidence left under `.scratch/click-to-move/evidence/`.

## What is left
Multi-finger tap gestures beyond one finger; pad-cursor walking.
