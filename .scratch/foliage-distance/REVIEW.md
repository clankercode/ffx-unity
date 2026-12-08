review foliage-distance: land
6634a2b6

# B141 foliage-distance review (Gemini 4 Neon, high)

Reviewed at `fd05936d` (code `5278960a`), after merging `ffxu-dev` (`290dbd04` → `3296ae4f`, clean auto-merge in `docs/dev-tools.md`). Five bugs fixed, one commit each (`0b984e6a`..`6634a2b6`).

## Checks before the fixes (`3296ae4f`)
- `tools/unity.sh check`: `FFXU compile ok`, exit 0.
- `tools/unity.sh test EditMode "Foliage|Flora|ScreenFilter|LoadingScreen|LoadHold"`: 113/113 passed, 0 failed.

## What holds up
- **Game hold safety.** `FoliageRuntime` holds via shared ref-counted `GameHost.HoldPause` (`PauseHolds`) and `AudioPause.Hold` with distinct owners, so Esc, F12, B95 (`RoomLoadHold`), and B81 ("Pause while minimized") never unpause each other. Native `Boundary::wait_at_frame` runs `discount_hold` on release (same clock behavior as B95). Wall-clock caps (2 s reveal hold, 3 s pending black) always release even while minimized (B61/B69 10 Hz / 1 render/s) or unfocused, and `ClassicMapGameData` reads from the archive off the game thread (no deadlock while paused). `MovieView.IsActive` and `SetupFlow.Covering` release immediately. At ×2/×4 speed, `HoldBlack` keeps the fade slot black even if the game's fade-in ended while `StateView3D` held the previous room.
- **Fade filter and shared code.** `ScreenFilterView.HoldBlack` overrides drawing only in `EffectRenderPasses.ScreenPass` — never writes to game memory. `LoadingScreen.cs` (+2 lines) only keeps an already-`Shown` loading screen up while `RevealHolding` is true, so B106's battle-return suppression (`Shown == false`) and fading-out loading screens stay unaffected. `DreamPass` (553) and `ShatterPass` (554) keep their pass ordering after `ScreenPass` (552); `ShatterCopy` re-copies the unfaded field once `HoldBlack` clears.
- **Distance ×2.** All 7 layers (`FoliageGrass`, `FloraGroundCover`, `FloraBushes`, `FloraUnderwater`, `FloraDetail`, `FloraVines`, `FloraJointPlants`) draw with procedural bounds (`1e4` / group bounds) and smooth shader fade over the last 25–30% of `_MaxDistance` (no CPU culling pop at the new far edge; underwater motes stay capped at 220).

## Findings and fixes
1. **Live Classic (F7) held the game and forced `HoldBlack` (high) — fixed `0b984e6a`.** `FoliageRuntime.cs:428,453`. Under live Classic (F7), `Built(settings)` still pre-builds foliage (B67) so `settingUp` is true while `foliageShown` is false. `TickRevealHold` did not gate `allowed` on `foliageShown`, so F7 Classic held up to 2 s and enabled `HoldBlack` on every room change, and pressing F7 mid-hold did not release. Gated `allowed`, `BlackFadeDrawn`, and `UncoveredFramesBeforeReveal` on `foliageShown` (`HoldAllowed`). Added `LiveClassicNeverHoldsAndReleasesWhenSwitchedTo`.
2. **Non-black fades turned solid black & additive flashes counted as covers (high) — fixed `07a7652f`.** `FoliageRuntime.cs:366-481`, `ScreenFilterView.cs:21-26`, `EffectRenderPasses.cs:102`. `ScreenCovered` accepted any `ScreenFadeView` blend (including additive flashes); `HoldBlack` was set unconditionally whenever `_revealHold.Holding` was true, painting opaque black over white story fades (modes 4/5) or non-black `ScreenFadeView` covers when slot 4 was clear; `BlackFadeDrawn` matched partial mode-3 fade-outs (`Sg_FadeOut`); and `ScreenFilterView.Drawn` did not skip subtractive filters (`subtract == true`). Restricted `ScreenFadeView` cover to `Blend == 0`, tracked `_holdBlack` so only black-covered holds set `HoldBlack`, restricted `BlackFadeDrawn` to mode 2 (fade-in), ignored subtractive slots in `Drawn`, and added `SubsystemRegistration` reset for `HoldBlack`. Added `NonBlackFadesAndAdditiveFlashesAreNotTurnedBlack` and subtractive slot test.
3. **Room-change state leak & hold/black leaks on refusal/disable (medium) — fixed `ffe734bc`.** `FoliageRevealHold.cs:89-95`, `FoliageRuntime.cs:244,459-481`. When a room changed while holding and the next room arrived uncovered, `Step` returned `Release` with `_decided = false`, allowing a later cover on that room to hold mid-room. Also, `HoldPause` refusal returned before updating `HoldBlack`, and `FoliageRuntime` lacked `OnDisable` cleanup. Marked the incoming room decided on release, fell through to sync `HoldBlack` on refusal, and added `OnDisable` cleanup. Extended `ARoomChangeEndsTheOldHold`.
4. **`DistanceScale` / CLI did not guard `NaN` or `Infinity` (medium) — fixed `64793f31`.** `FoliageRevealHold.cs:15-28`, `FoliageRuntime.cs:333-348`. `Mathf.Clamp(float.NaN, .25f, 8f)` returns `NaN`, poisoning every layer's `MaxDistance`, and `--foliage-distance-scale=Infinity` passed `f > 0` and clamped to 8 instead of falling back to default. Added `FoliageDistances.ClampScale` and `ParseScale` with `float.IsFinite` guards. Added `DistanceScaleClampsAndRejectsNonFiniteValues`.
5. **`LastHoldMs` echoed previous room's hold on non-holding rooms (low) — fixed `6634a2b6`.** `FoliageRevealHold.cs:104`. Spotted live in `hut-hold`: 2D hut `bsvr04` (0 plants, 0 ms setup) logged `hold 940 ms` from `bsvr00`. Reset `LastHoldMs = 0` on room change when not holding. Extended `HoldsACoveredRoomUntilItsFoliageIsReady`; re-verified live (`bsvr04` now logs `hold 0 ms`).

## Checks after the fixes (`64793f31` / `6634a2b6`)
- `tools/unity.sh check` (`6634a2b6`): `FFXU compile ok`.
- `tools/unity.sh test EditMode "Foliage|Flora|ScreenFilter|LoadingScreen|LoadHold|Effect"` (`6634a2b6`): **166 passed, 0 failed, 4 skipped** (170 total; +3 new tests, 2 extended).
- `tools/unity.sh build linux64` (`6634a2b6`): `Succeeded (0 errors)`.
- `python3 -I tools/check-privacy.py`: `privacy: clean` on every commit.
- **Pop-in on `x-boss` hidden** (`--selftest-foliage --foliage-popin-check --foliage-no-views --mute --assume-focus`):
  - Beach (`--devsave=7 --foliage-walk=20,41`): `bsil00` 0f (803 ms), `bsil02` 0f (203 ms), `bsil03` 0f (577 ms) — PASS.
  - Beach control (`--no-foliage-hold`): `bsil00` **75f**, `bsil02` **22f**, `bsil03` **40f** — FAIL (confirms pop-in check catches old behaviour).
  - Kilika woods (`--devsave=15`): `klyt00` 0f (558 ms) — PASS.
  - Mi'ihen (`--devsave=7 --foliage-jump=95 --foliage-walk=107,95`): `luca06` 0f (226 ms), `mihn00` walked 0f (191 ms) (initial debug warp `--foliage-jump=95` has no fade: 54f, expected).
  - Besaid hut → village (`--devsave=10 --foliage-walk=69,17/83,142,17/83`, at `6634a2b6`): `bsil06` 0f (1020 ms), `bsil07` 0f (403 ms), `bsvr00` 0f (872 ms), `bsvr04` 0f (0 ms), hut exit → `bsvr00` 0f (493 ms) (only existing non-B141 fail: `no plant recognised in map-bsvr-bsvr04`).
  - Save 27 (`lchb00`): 0f (374 ms).
- **Safety checks on `x-boss` hidden:**
  - Battle return (`--selftest-results-load-flash --devsave=7 --rlf-battles=2 --rlf-speeds=1,4`): **PASS** (2/2 battles, `shownF=0`, `flashes=0`, `maxAlpha=0.000`; holds 299 ms at ×1, 296 ms at ×4).
  - Battle shatter (`--selftest-shatter --devsave=7 --battle=6,0,0`): **PASS** (battle asked during reveal hold at update 35; hold released 1007 ms, glass copied at update 35, 77 transition updates, up to 106 pieces).
  - B95 load-hold (`--selftest-load-hold --devsave=7 --load-hold-devsaves=15,7`): **PASS** (`LoadingScreen` stayed full through B95→foliage handoff and faded smoothly after release; `klyt00` 786 ms, `bsil00` 993 ms).
  - `--look=classic` (`bsil00`, `bsil02`) and `--foliage=off --vines=off --path-detail=off` (`bsil00`, `bsil02`): `hold 0 ms`, `set up 0.0 ms`.
- **Sweep on `x-left`:** `tools/xleft.sh sweep 7 15 27` → **3/3 PASS**, 3 exact map/update matches (7: mean 9.312, 15: 6.896, 27: 6.669).
- **Distance ×2 GPU cost on `x-left` (`--exclusive`, Kilika woods `klyt00`, 1861×1024 Vulkan, 10 s × 2 rounds each):**
  - **High** (`--foliage=high`; `GPU during the run: others 2.6% avg, 49.8% max [single end-of-run sample], 24 samples; GPU busy 55%; shader 800-2020 MHz, mem 100-875 MHz; box CPU 30% avg, 50% max`):
    - 1×: main-work 3.313 ms (p95 6.250, p99 6.683), render 1.281 ms (p95 1.740, p99 2.099), GPU 3.452 ms (p95 4.993, p99 5.011), n=3972
    - 2×: main-work 3.345 ms (p95 6.321, p99 6.772), render 1.283 ms (p95 1.753, p99 2.097), GPU 3.472 ms (p95 4.991, p99 5.006), n=3937
    - Delta: main-work `+0.032 ms`, render `+0.002 ms`, GPU `+0.019 ms` (p95 `-0.002`, p99 `-0.006`).
  - **Low** (`--foliage=low`; `GPU during the run: others 0.5% avg, 1.1% max, 23 samples; GPU busy 56%; shader 800-2020 MHz, mem 100-875 MHz; box CPU 28% avg, 38% max`):
    - 1×: main-work 3.364 ms (p95 6.361, p99 6.902), render 1.273 ms (p95 1.713, p99 2.151), GPU 3.460 ms (p95 4.907, p99 4.926), n=3919
    - 2×: main-work 3.328 ms (p95 6.278, p99 6.755), render 1.277 ms (p95 1.733, p99 2.116), GPU 3.443 ms (p95 4.918, p99 4.930), n=3950
    - Delta: main-work `-0.036 ms`, render `+0.004 ms`, GPU `-0.017 ms` (p95 `+0.011`, p99 `+0.003`).
- **Before/after far-view picture pair (`x-left`, Remastered):** `.scratch/foliage-distance/review/00-map-klyt-klyt00-far-dist-1x.png` vs `00-map-klyt-klyt00-far-dist-2x.png` (5536 px diff; visually inspected: distant canopy vines and forest-floor foliage stay visible cleanly at 2× with no popping or artefacts).

## Owner check
In Remastered, walk out of the three huts on the right side of Besaid village (`bsvr00`), across Besaid beach/crossroads/falls, and into Kilika woods or Mi'ihen: the grass and plants should already be there as the room fades in, never popping in a frame or two late. Look down a long outdoor stretch (Besaid road/village, Kilika woods, Mi'ihen): plants should stay visible roughly twice as far away and still shrink away smoothly at the far edge instead of popping. Try at ×2/×4 speed, returning from a battle, and pressing `F7` to switch to Classic (Classic and Foliage Off should never pause or hold black on room changes). Also watch a white story fade if you hit one: it should stay white, not turn black.

## Follow-ups
- **3D indoor rooms with 0 plants:** 2D-only interiors (`bsvr04`, 0 parts) hold `0 ms`, and `--look=classic` / live `F7` Classic / Foliage Off hold `0 ms`. A 3D indoor room with 0 plants still runs its probe/classify pass before discovering 0 plants (bounded by the 2 s cap; typically a couple hundred ms) because the rules classify room textures dynamically rather than via a room list.
- **Debug warps (`--foliage-jump` / Room Graph):** Warps arrive with no fade cover, so by design they do not hold and still reveal foliage over frames.
- **Left in `.scratch/foliage-distance/review/`:** logs and the `klyt00` far-view 1×/2× pair. Run folders on `x-boss` and `x-left` cleaned (`clean --all`).
