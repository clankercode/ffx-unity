ready 83e05e7b4

Lane B395, player built and synced from 83e05e7b4. ffxu-dev has since landed seagrass-pattern (11 commits, not this lane's files). Pictures were not viewed; values below are from logs.

## 1. Opening logo white flash — not fixed

Cause not confirmed. The one-frame white band was not reproduced, so no draw was changed.

`--intro-logo-probe` on x-boss (developer run, `--skip-intro=off`, 2400 frames): `ffx selftest intro-fire: PASS (logo probe frames 2400 white-band 0 draw-lines 67 opaque-efs 0)`. Zero `ffx logo probe white:` lines and zero draws with b0 0. Logged blends were b0 1 b1 2. The per-vertex colour read is not usable (alpha values far outside 0..1), so the white-band framebuffer sample is the signal. It samples every 5th frame, so a one-frame flash can be missed. Probe commit `66892f0ff`. Do not treat this as a fix.

## 2. Interface scale slider — fixed

Cause: `PcMenuScaleRow` applied a held stop after `RestSeconds` (0.2 s). That calls `SetScale`, which relayouts the panel under the pointer.

Fix: apply only in `Release()`. A held drag, including a rest, does not write. Commits `968b88875`, `ac80c0677`.

Fail first: `AHeldDragAppliesItsStopOnTheReleaseOnlyNeverOnARest` — "a held drag applies nothing on a rest (tick 10) Expected: 1.0 But was: 0.600000024" (`.scratch/small-ui-fixes/fail-first.xml`). Passed after the fix.

Census: Interface scale rescales the panel it sits in, so it applies on release only. Subtitle size (`PcMenuSubtitleScaleRow.Dragged`) resizes subtitle windows, not the slider's layout, so it stays live. Audio (`PcMenuAudioRow.Set`) does not relayout. Named in `docs/lanes/RULES.md`.

Live: `--selftest-pc-menu-bench --devsave=7` on x-left. `drag_rest` ran 360 samples, heap growth 0, work mean 3.435 ms, max 4.182 ms (a mid-drag `SetScale` was ~34-50 ms). The bench still FAILed the unrelated open gates (`open_cold menu_ms=5.29>1.0; open_warm 1.33; open_scaled 1.53`) on a second run with the sweep already finished. That gate is not the slider.

## 3. Airship helper collapse — mechanism in, live 9/9 not reached

A window the mod marks `collapsible` folds when the mod asks, and a title click holds until the mod passes a different value. The bundled helper asks collapsed when all destinations are found, except on the password screen. Title becomes `> Airship Destinations (n/n)`. `mod.toml` stays `api = 17` (no API bump). Commits `305800b64`.

EditMode `ACollapsibleWindowFoldsWhenAskedAndAClickHoldsUntilTheAskChanges` passed.

Live `--selftest-airship-helper --devsave=108 --mods` did not reach map 382. Three runs stalled on map 374 before the fold check: x-boss "stalled for 5 s ... waiting for map=374 level=/map/hiku/hiku19/ ctrl=True"; x-boss "timed out on map 374 (/map/hiku/hiku19/)"; x-left the same 5 s stall. The helper window is only shown on the NavMap (map 382) or the password screen, and the log has no Lua error, so this stall is the existing walker, not the fold. A warp to 382 (`--selftest-room-warp --room-warp-list=382`) reached `/map/hiku/hiku21/` and then stalled with control=False (event or dialog). No 9/9 title was logged. Do not claim the live fold.

## 4. FSR on the airship screens — not the owner's cause

Owner report 1750, map 382, Scene3d True, render scale 1.00, upscaler 2. At scale 1.00 `ShouldUpscale` is false, so FSR did not run. Cursor artifacts at that scale are not FSR. Candidates left for an owner check: SMAA (AA 1) and ×2 texture-animation blending.

Named rule (commit `3978e8a8b`): a room with no 3D map (`StateView3D.Has3dMap`) uses render scale 1 and the game upscale pass returns. Map 382 is a 3D map room, so the rule does not skip it when render scale is below 1 and scope includes the game. EditMode `ARoomWithNo3dMapIsNotUpscaled` passed.

Live `--upscale-probe` did not emit. The warp reached 382 but the upscale pass did not record during the 5 s control stall, so there is no `ffx upscale probe` line. Measured from the owner report text, not from a picture.

## Cost

No lane cost bench. The scale-slider rest no longer pays a panel relayout while held (live `drag_rest` max work 4.182 ms, heap 0). The render-scale room tracker writes only when the room's 3D/2D class changes.

## Checks

- `tools/unity.sh check`: FFXU compile ok (before the desert-sand merge). Player build after that merge: `FFXU build linux64: Succeeded (0 errors)`.
- EditMode `IntroFire|PcSettings|InterfaceScale|Modding|Airship|Upscal`: 310/310 (`.scratch/unity-EditMode.k1SiYJiK.xml`), including the four tests named above. That XML is from before the desert-sand merge; that merge did not touch these files.
- Opening probe: white-band 0, opaque-efs 0, frames 2400. Not a fix.
- Slider drag: `drag_rest` as above. Open-gate FAIL is not the slider.
- Airship 9/9: not reached (walker stall on map 374, three runs).
- NavMap measure: owner text render scale 1.00 / upscaler 2 / Scene3d True. Live probe did not log.
- Sweep 7 15 27 on x-left: 3/3 exact (means 9.261, 6.895, 6.681; median / worst 6.895 / 9.261).
- Boxes cleaned (x-left 492M, x-boss 613M).
