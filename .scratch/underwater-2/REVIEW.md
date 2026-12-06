review underwater-2: land with follow-ups
8f8ff8a7

Merged `ffxu-dev` (`e99eac50`) at `2462c39a`, audited all modified files against `B93-underwater-2.md`, `R8-underwater.md`, `RULES.md`, and `REVIEW-PROMPT.md`, and fixed three groups of bugs (one commit each).

## Findings and fixes

1. **High — `EffectDrawView.Rendering.cs:416`, `UnderwaterProbe.cs:62` (fixed in `f7ab01a8`):** `ViewShare` computed the 2D screen bounding box of all vertices in a draw rather than the summed clipped triangle area documented by `UnderwaterSense.KindArea`, and called `camera.WorldToViewportPoint` per vertex. Scattered particle systems (`stbv00-fp0` 736v, `bjyt02-fp6` 216v, `bjyt02-fp23` 240v) therefore reached 0.25–1.00 and were hidden as overlays; `LineList` draws were not excluded. Replaced `ViewShare` with zero-allocation (`stackalloc`) viewport-clipped summed triangle area using a single `VP` matrix, skipping `LineList` and invalid vertices and clipping near-plane crossings; updated `UnderwaterProbe` to match; added EditMode tests.
2. **High — `UnderwaterRuntime.cs:164`, `UnderwaterSense.cs:109`, `EffectDrawView.Rendering.cs:192`, `DistortionView.cs:20` (fixed in `bd39df8a`):** Four coupled detection/transition bugs:
   - `UnderwaterRuntime.LateUpdate` ran while `StateView3D` held an outgoing room (`MapLevel != s.World.Level`), mixing incoming water bits with the outgoing room's `LayersOnly` and effects; `Strength` also failed to snap on delayed room reveals.
   - `EffectsRuntime` (order 150) evaluated `IsUnderwaterOverlay` against the previous frame's `Sense.WetByFlags` (updated at order 160), risking frame-0 false hides in dry rooms and frame-0 overlay flashes in underwater battles.
   - `UnderwaterDraws` conflated listed and kind-found draws and `WetForKind` passed `drawn: true` without checking `grid` in 3D field rooms, allowing dry 3D rooms with wet flags to self-trigger `field` underwater via `ByKind` and letting kind-found draws feed `"overlay"`.
   - `UnderwaterSense.Hold` (0.35 s) carried across room/battle changes into dry rooms.
   Fixed by guarding `UnderwaterRuntime.LateUpdate` on `MapLevel == s.World.Level`, snapping `Strength` on room reveal, adding `DistortionView.HasGrid` + `UnderwaterRuntime.PrepareWet` before `Build` with `WetLevel` validation, splitting `ListedUnderwaterDraws` from `UnderwaterDraws`, requiring `grid` for non-battle `WetForKind`, and resetting `Hold` on level/battle transitions and 2D-only rooms. Added EditMode tests.
3. **Low — `UserSettings.cs:308`, `UnderwaterRuntime.cs:53` (fixed in `8f8ff8a7`):** Clamped out-of-range `Underwater` enum values to `On` (Clear) in `UserSettings.Clamp`, hoisted `UnderwaterRuntime.Next`'s cycle array to static, and added EditMode coverage for pre-R8 (`{}`) settings load, invalid-value clamping, and `Atmospheric` save/load round-trip.

## Cost (x-left `--exclusive`, 1861×1024 Vulkan, 6 s × 2 rounds, uncapped, mean/p95/p99 ms)

- **Besaid underwater fight** (`--devsave=7`, `GPU during the run: others 0.5% on average, 1.1% at most (18:45:04 gnome-shell:1.1), over 28 samples; GPU busy 56% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 33% at most`):
  - Off: main work `1.952/3.097/3.425`, render `0.875/1.145/1.278`, GPU `2.126/2.336/2.347` (3827 frames); time between frames `3.138/3.915/4.342`
  - Clear: main work `1.975/3.113/3.449`, render `0.887/1.172/1.280`, GPU `2.186/3.090/3.118` (**+0.060 ms** mean, 3783 frames); gap `3.174/3.960/4.311`
  - Atmospheric: main work `1.961/3.092/3.470`, render `0.900/1.170/1.278`, GPU `2.204/3.091/3.115` (**+0.078 ms** mean, 3762 frames); gap `3.192/3.952/4.340`
  - R8: main work `1.963/3.079/3.410`, render `0.884/1.167/1.252`, GPU `2.191/3.315/3.335` (**+0.065 ms** mean, 3807 frames); gap `3.162/3.896/4.296`
- **Sinspawn Echuilles** (`--devsave=12 --battle=9,1,0`, `GPU during the run: others 0.5% on average, 1.1% at most (18:53:31 gnome-shell:1.1), over 28 samples; GPU busy 59% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 25% on average, 29% at most`):
  - Off: main work `2.391/4.314/4.681`, render `1.064/1.365/1.565`, GPU `2.605/3.156/3.178` (3141 frames); time between frames `3.823/5.166/5.615`
  - Clear: main work `2.428/4.305/4.746`, render `1.094/1.404/1.578`, GPU `2.687/3.927/3.949` (**+0.082 ms** mean, 3094 frames); gap `3.880/5.207/5.764`
  - Atmospheric: main work `2.384/4.253/4.628`, render `1.087/1.376/1.479`, GPU `2.664/3.924/3.942` (**+0.059 ms** mean, 3112 frames); gap `3.858/5.151/5.598`
  - R8: main work `2.365/4.172/4.626`, render `1.115/1.396/1.568`, GPU `2.707/4.139/4.161` (**+0.102 ms** mean, 3097 frames); gap `3.876/5.187/5.569`

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (at `2462c39a`); `tools/unity.sh build linux64` at `8f8ff8a7`: `FFXU build linux64: Succeeded (0 errors)`.
- Full EditMode suite (`tools/unity.sh test`): before fixes (`2462c39a`) `total=1538, passed=1531, failed=0, skipped=7`; after fixes (`8f8ff8a7`) `total=1541, passed=1534, failed=0, skipped=7` (`UnderwaterTests` 54/54 passed; `LiveLookTests` verifies Classic greys out and blocks the Underwater row).
- Sweep (`tools/xleft.sh sweep 7 15 27` at `8f8ff8a7`): `3/3 PASS`, exact map/update matches, mean RGB `9.415` (7), `6.906` (15), `6.668` (27); median / worst `6.906 / 9.415`.
- Live dry checks (x-boss, `8f8ff8a7`):
  - Kilika inn 152 (`ptkl14`): PASS (`467 frames, look 0, hidden 0, water bits 14, 2D layers only True`)
  - Kilika tavern 151 (`ptkl08`): PASS (`470 frames, look 0, hidden 0, water bits 14, 2D layers only True`, `ptkl08-fp0` kept)
  - Kilika dock 43 (`ptkl01`): PASS (`480 frames, look 0, hidden 0, water bits 0`)
  - Besaid village 17 (`bsvr00`): PASS (`406 frames, look 0, hidden 0, water bits 0`)
- Live underwater & shared-effect checks (`8f8ff8a7`):
  - Besaid fight: Clear PASS (`470/470 hidden, full strength 470/470, 0 repeats, 0 jumps`), Classic PASS (`471/471 drawn, 0 hidden, no runtime`)
  - Echuilles: Clear PASS on exclusive x-left (`478/478 hidden, full strength 478/478, 0 repeats, 0 jumps, paused drift 0.00 ms; slik11-fp1 1.00`), Off PASS (`469/469 drawn, 0 hidden`), mid-battle F7 (`--selftest-live-look --live-look-awkward`) PASS (4 flips, Classic and Remastered verified)
  - Probed scenes: Via Purifico field `stbv00` (`stbv00-fp37` hidden at `1.00`; `stbv00-fp0` particles kept), Tros `cdsp07` (`cdsp07-fp11` `0.42`), Extractor `genk09` (`genk09-fp3` `1.00`), Sahagin Chiefs `lchb08` (`lchb08-fp1` `1.00`), Gagazet `mtgz07_a` PASS, Valefor summon `kami00_a` PASS (`410.2 fps, 239 draws, 0 overlays hidden`).
- Privacy (`python3 -I tools/check-privacy.py`): `privacy: clean`; `upstream/` untouched; gallery server PID `1391636` left running; run folders cleaned on x-left (`820M`) and x-boss (`1.3G`).

## Pictures (`.scratch/underwater-2/review/`)

- `underwater-kilika-inn-000.png` (dry, crisp)
- `underwater-kilika-tavern-000.png` (dry, `ptkl08-fp0` kept)
- `underwater-besaid-clear-000.png` / `underwater-besaid-classic-000.png`
- `underwater-echuilles-clear-000.png` / `underwater-echuilles-off-000.png`
- `awkward-battle-classic.png` / `awkward-battle-remastered.png` (F7 mid-battle in Echuilles)

## Follow-ups

1. **`UnderwaterLook.shader:146` (`FogAmount` blend):** `colour = colour * through + fog * (1 - through) * _UwFogColour.a` attenuates far walls by `through` even when `FogAmount < 1`, darkening distant surfaces rather than blending at most `FogAmount` toward `FogColour`. Left unchanged so the active choice-gallery matches the shipped look; revisit after the owner picks a preset.
2. **`Runtime/Look/Underwater/README.md`:** Sync prose describing `ViewShare` (summed clipped triangle area, not screen box) and `WetForKind` (requires swim grid in field rooms) once the owner's preset pick lands.
3. **Narrow additive light shafts (`slik11-fp0`, `genk09-fp4`, `lchb08-fp2..4`):** With summed triangle area, full-screen murk overlays (`1.00`) and `cdsp07-fp11` (`0.42`) are hidden while bubbles/motes stay intact, whereas narrow light-ray draws under `0.25` stay drawn; if the owner wants those hidden too, add their specific ids rather than reverting to bounding-box area.
