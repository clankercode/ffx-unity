review falling-water: land with follow-ups
02e24f602ea7fe73a8c8cce8f4f676db00c16597

Independent review of `lane/falling-water` (brief `docs/lanes/briefs/R10-falling-water.md`, report at `e83fbe48`, last implementer code commit `438d5c1d`). Merged latest `ffxu-dev` (`1319615a`) at `02e24f60`, resolving a 3-line `BenchProbe` conflict in `EffectDrawView.Rendering.cs` while keeping both sides. Look A ("the game's water, smoothed") is ready to land as a fix; a proper water remaster and rooms beyond Besaid remain follow-ups.

## Findings and fixes (one commit per fix)

- `dad116cc` (**High** — `EffectDrawView.AtOne.cs`, `EffectDrawView.Rendering.cs`, `FfxuFallingWater.shader`): At >1× with Always 1× on, `EffectDrawView.Tick` ran `AtOneFrame`/`AtOneTake` before `_fallsHidden` updated in `Build()`, so switching Remastered→Classic vanished falls (indefinitely while paused) and Classic→Remastered double-drew `AtOne`'s stale falls on top of `FallingWaterRuntime`. Also `NoteFall` skipped draws that `FallingWaterRuntime` cannot redraw (`LineList`, non-`PassMain`, untextured, `ReverseSubtract`, `Mask == 0`) and collapsed `One/OneMinusSrcAlpha` and `One/Zero` into `SrcAlpha`. Fixed by refreshing `_fallsHidden` and resetting/retaking `AtOne` before `Build` on toggle, guarding `NoteFall`/`FallTaken` via `FallingWaterBlend`/`CanTakeFall` so unsupported draws stay with Classic, and decoding all five standard premultiplied blends in Pass 0.
- `c7caa2dc` (**Medium** — `FallingWaterRuntime.cs`, `FallingWaterShapes.cs`): Returning to the title screen (`!MapPrefetch.IsMapLevel`) or switching to Classic via F7 before leaving Besaid left `Shapes`, `_sheets`, `_particles`, and `_blocks` holding stale geometry and `Texture` references; `BuildSheets` also skipped clearing `_blocks` when `_t.Count == 0` or submesh count shrank; `FallingWaterShapes.End` used C# `??` on `UnityEngine.Texture`. The clock did not freeze during room loads (`MapChange || SceneLoading || MapLoading || world.MapLevel != s.World.Level`) or immediately on `host.PauseHolds.Held`. Flipbooks rebuilt twice on the same 0-triangle update double-added an empty loop frame, and settled flipbooks/strips kept copying vertices and UV history every 30 Hz update. Fixed all of the above (cutting field main-thread cost from +0.12/+0.64 ms to +0.05/+0.28 ms).
- `865ac43e` & `ab46e982` (**Medium** — `FfxuFallingWater.shader`, `FallingWaterRuntime.cs`): Pass 1's single-octave noise with a `0.55` floor rendered mist puffs as pale circular discs that plunged below the sea plane and clipped along a razor-sharp line; Pass 0's unconditional foot foam lit up alpha-0 tapered bottom triangles; and `Form == 1` saturated before multiplying by `c.a` and applied clamped shimmer twice. Replaced Pass 1 with rotated, domain-warped 3-octave wispy noise lifted above the landing plane (`0.55`/`0.48 * scale`), gated Pass 0 foot foam by `saturate(c.a * 4)`, and matched `ClassicEffect`'s `Form == 1` order before `saturate`.
  - **Why the tall sheet looked fainter in `field-remastered.jpg`:** Per-draw tracing on `bsil05` confirmed all 11 sheet draws (`fp0#0..2`, `fp4#0..7`) use `SrcAlpha/One/Add`, `Form=0`, `addr=1,1`, `Pass=0`, with all textures loaded and zero dropped sound triangles. Measuring all 360 frames of `clips/field-{classic,remastered}-x1.mp4` showed the game's sheet pulses on an ~8–10 s cycle; `field-remastered.jpg` was captured 1.5 s after switch before `Envelope` saw the peak, while over the settled clip Remastered matches/exceeds Classic (`top peak 188.0 vs 171.8`, `mid peak 193.1 vs 159.8`). No blend or slot bug on the sheet.
- `c7bd46d8` (**Low** — `FallingWaterRulesTests.cs`, `FallingWaterShapesTests.cs`, `FallingWaterSelfTest.cs`): Added EditMode tests for empty rooms, room changes, missing/late textures, zero-triangle sheets, scroll measurement, flipbook same-update rebuilds, expiry after `DropAfter`, ×4 with Always 1× off, load/hold freeze without jump on resume, blend encoding, and rule boundaries (`magic-0004`, empty string, `IsFallSurface` boundaries, empty/NaN meshes). Added a live ×4 Always-1× switch check to `--selftest-falling-water`.
- `74b2c845` (**Low** — `FallingWaterSelfTest.cs`): Added `--falling-water-cam=fx,fy,fz,ax,ay,az` for fixed rock-backed comparison framing and fixed `Rate` under `--always-1x=off` to compare against the game's actual update rate when CPU-capped.
- `152bcc48` (**Low** — `README.md`): Corrected survey details (`bsil05` has 27 listed strips; `kino01` mist is `fp20`-`fp26`; `mcfr04-fp15` is a vertical light/mist shaft rather than falling water; B43 also missed `bsil05-fp0`), aligned clock description with Always 1× and room-load freeze, documented `--falling-water-cam`, and updated the measured cost.

## Audit summary

- **Classic & rules:** `--look=classic` (`LiveLook.ClassicOnly`) never creates `FallingWaterRuntime`; `FallingWaterRules.Effect` matches exact `level-fpN` ids (never battle `magic-*` or other maps); `IsFallSurface` is probe-only; `NoteFall`/`FallTaken` guarantee no hidden draw vanishes. `sweep 7 15 27` stays exact.
- **Lifetimes & leaks:** One shared `Material` and two reused dynamic `Mesh`es, destroyed in `OnDestroy`; `ClearRoom()` clears shapes, meshes, and all `MaterialPropertyBlock` texture refs on room exit, battle end, title return, and Classic-then-leave. Verified a 3× Besaid roundtrip (`bsil01→bsil02→bsil05→bsil02→bsil05→bsil02→bsil05`) cleanly settles back to 49 shapes / 22 mist puffs. Zero per-frame allocations in `LateUpdate`/`DrawFalls` and settled `FallingWaterShapes`.
- **Setting:** Settings › Graphics › Falling water defaults to `Remastered`, persists through `UserSettings` JSON (legacy `{}` defaults to `Remastered`), is greyed under Classic, honors `--falling-water=classic|remastered`, and flips on the next frame via setting or F7.
- **Graphics APIs:** Verified `FfxuFallingWater.shader` compiles and draws cleanly on both Vulkan and OpenGL Core 4.6 (`--api glcore`, zero shader errors; proof still `.scratch/falling-water/review/battle-remastered-glcore.jpg`).

## Cost (x-left `--exclusive`, 1920×1080, Vulkan, uncapped, ×1, Besaid field `bsil05`, `c7bd46d8`, 2 × 8 s)

`GPU during the run: others 0.0% on average, 0.5% at most (14:06:12 gnome-shell:0.5), over 33 samples; GPU busy 57% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 27% at most`

| Window | Main-thread work (minus waits) mean / p95 / p99 | Render thread mean / p95 / p99 | GPU mean / p95 / p99 | Gap mean / p99 (beside) |
| --- | --- | --- | --- | --- |
| off-1 (Classic, 2159f) | 2.074 / 5.197 / 5.626 | 0.766 / 1.080 / 1.148 | 2.567 / 3.815 / 3.841 | 3.706 / 6.519 |
| on-1 (Remastered, 2094f) | 2.091 / 5.394 / 6.019 | 0.777 / 1.048 / 1.117 | 2.767 / 4.492 / 5.027 | 3.822 / 6.925 |
| off-2 (Classic, 2157f) | 2.038 / 5.112 / 5.620 | 0.778 / 1.090 / 1.154 | 2.570 / 3.822 / 3.856 | 3.709 / 6.611 |
| on-2 (Remastered, 2086f) | 2.128 / 5.484 / 5.957 | 0.765 / 1.056 / 1.137 | 2.769 / 4.451 / 5.025 | 3.836 / 6.978 |
| **on − off** (mean of pairs) | **+0.05 / +0.28 / +0.36** | **0.00 / −0.03 / −0.02** | **+0.20 / +0.65 / +1.18** | +0.12 / +0.39 |

All values in ms; look drew in 0/2159 and 0/2157 off frames and 2094/2094 and 2086/2086 on frames. Main-thread work is now well inside the <0.10 ms mean guide, and GPU matches the report's +0.20 ms mean with the upgraded 3-octave wispy mist (`ab46e982` changed only two vertex lift constants).

## Checks (baseline `e83fbe48` → final `02e24f60`)

- `tools/unity.sh check`: `FFXU compile ok` (baseline and `02e24f60`).
- `tools/unity.sh test`: baseline `1342` total, `1335` passed, `0` failed, `7` skipped (22 falling-water tests); final `02e24f60` `1420` total, `1413` passed, `0` failed, `7` skipped (27 falling-water tests; EditMode passed and stamped at HEAD).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)` (`02e24f60`).
- `tools/xleft.sh sweep 7 15 27` (x-left): baseline 3/3 PASS (`9.384 / 6.904 / 6.667`); final `02e24f60` 3/3 PASS, 3 exact map/update matches, mean RGB `9.206 / 6.904 / 6.667`.
- Field self-test (`--devsave=11 --falling-water-walk=20,21/22,22 --selftest-falling-water`, x-boss, `02e24f60`): PASS — 49 shapes, 10529 sheet tris, 22 mist puffs; setting/F7 switch, held, ×1 (`1.001x`), ×2 (`1.000x`), ×4 (`1.000x`, largest step 12.1 ms), and ×4 Always-1× switch all PASS.
- Battle self-test (`--devsave=7 --battle=8,0,4 --selftest-falling-water`, x-boss, `02e24f60`): PASS — 10 shapes, 1040 sheet tris, 33 mist puffs; setting/F7 switch, held, ×1 (`1.001x`), ×2 (`1.000x`), ×4 (`1.000x`, largest step 14.5 ms), and ×4 Always-1× switch all PASS.
- Always 1× off (`--always-1x=off --selftest-falling-water`, x-boss, `74b2c845`): field PASS (`1.000x / 1.998x / 2.017x` matching `2.00x` game rate); battle PASS (`1.001x / 1.998x / 3.132x` matching `3.13x` game rate).
- OpenGL Core (`--api glcore`, x-left, `ab46e982`, battle): PASS, OpenGL 4.6, 10 shapes / 1040 tris / 33 mist puffs, ×1/×2/×4 (`1.000x`), ×4 Always-1× switch PASS.
- 3× room roundtrip (`--falling-water-walk=20,21/22,22,20,21/22,22,20,21/22,22`, x-boss, `ab46e982`): PASS (clean teardown and rebuild to 49 shapes / 22 mist puffs).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Test boxes cleaned (`tools/xleft.sh clean` and `tools/xleft.sh --host x-boss clean`: 1.7 GB and 1.1 GB freed).

## Before/after and rock-backed Besaid pictures & clips

- Mist & foot-foam before/after stills (1920×1080, Vulkan, x-left): `.scratch/falling-water/review/field-mist-classic-before-after.jpg` (Classic | before `e83fbe48` | after `c7bd46d8`), `field-classic-after.jpg`, `field-remastered-after.jpg`; OpenGL Core still: `.scratch/falling-water/review/battle-remastered-glcore.jpg`.
- New rock-backed comparison shots & 60 fps clips (owner request, 1920×1080 Vulkan on x-left, `ab46e982`, falls framed against dark mossy cliff rock and ocean with zero sky behind any waterfall; no sky-off flag needed; existing `.scratch/falling-water/clips/` kept):
  - Field (`bsil05`, `--falling-water-cam=850,400,-625,240,125,-75`): `.scratch/falling-water/review-rock/field-{classic,remastered}.jpg` and `field-{classic,remastered}-x{1,2,4}.mp4` (stepping frames >2× median: Classic `0% / 40% / 21%`, Remastered `0% / 0% / 0%`).
  - Battle (`bsil05_a`, `--falling-water-cam=655,330,-395,110,-5,75`): `.scratch/falling-water/review-rock/battle-{classic,remastered}.jpg` and `battle-{classic,remastered}-x{1,2,4}.mp4` (stepping frames >2× median: Classic `0% / 39% / 11%`, Remastered `0% / 0% / 0%`).

## Follow-ups (for the proper water remaster lane)

- **Proper remaster of look & splashes:** Replace look A's smoothed game cards with true flow-mapped, depth-refracted, sky-reflected water ribbons lit by the room's main light/ambient, ballistic GPU spray/droplets (replacing the soft 8-frame flipbook average on splashes), depth-faded pool foam rings, and footprint-scoped wet-rock decals (as outlined in `REPORT.md`, "A proper water remaster (later)").
- **Clamped cliff strips:** Convert clamped strips (which currently shimmer in place) to flowing ribbons following their cliffs.
- **Survey rooms beyond Besaid:** Add developer saves reaching rooms past the starting rooms in Kilika, Moonflow, Djose, Guadosalam, Macalania's spring, Calm Lands gorge, Mt. Gagazet, and Zanarkand, probe them with `--falling-water-probe`, and add confirmed falls to `FallingWaterRules` (note: `mcfr04-fp15` in Macalania Woods is a light/mist shaft, not falling water).
- **Always 1× Classic list gap (separate from R10):** `AlwaysAtOne.cs` (lane B43, outside R10's file scope) is missing `bsil05-fp0`, `bsil05-fp2`, and `bsil05-fp7` under Classic >1×.
