land
reviewed head 5d23e7213

Independent review and owner-feedback fix pass for lane B320 `boss-bars` (`lane/boss-bars`, merged with `ffxu-dev` at `120d5a2b3`).

## Findings and Fixes

### Review Round 1 (API 14 safety, native tests, runtime polish, GC)
1. **API 14 caps, finite validation, and float isolation (`b5b1c57b6`)**: capped `ffxu.ui.settings` rows (`MaxModSettings = 32`), rejected `NaN`/`Infinity` battler/priority arguments on `ffxu.ui.claim`/`unclaim`, bounded per-mod floats (`MaxHudFloatsPerMod = 16`, global `MaxHudFloats = 64`) so one noisy mod cannot evict another mod's floats, and hardened `ModHudView` against stale handles. Added regression tests in `BossBarsApi14Tests.cs`.
2. **Native ABI & C# BattleView wire tests (`75f301550`)**: added `ffxu_battle_scene(NULL) == 0` to `native/ffx-unity-core/tests/smoke.c` and C# `BattleView.TryRead` tests for `ExtraFlags` (`0`, `0x01`, `0x02`, `0x03`, old-plugin padding byte `0`) in `BossBarsApi14Tests.cs`.
3. **Damage float suffix overlap & live Overdrive updates (`6790a156e`)**: shifted damage float anchor clear of `/ max_hp` suffix and ensured Overdrive sub-blade updates live during battle ticks without lagging behind gauge writes.
4. **30 Hz GC reduction & parent caching (`bc87b9a7b`)**: gated `ModHost.Api2` `Battler()` screen-coord writes to only when changed (cutting steady-state Lua proxy allocations by ~45% on average) and cached `ModHudView` group parent lookups per model sync instead of re-resolving every frame.

### Owner Feedback Round 1 (`.scratch/boss-bars/OWNER-FEEDBACK-1.md`)
5. **SDF glyph weight, `"A"` crossbar, gradients, and Herald text styles (`4c87fee7b`)**:
   - Root cause of thin text and missing `"A"` crossbars: Unity UI Toolkit's `unityTextOutlineWidth` strokes inward over the glyph body on small default-sampled SDF atlases.
   - Fixed globally for every glyph by generating high-res dynamic SDF atlases (`FontAsset.CreateFontAsset(ttf, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024)`) in `ModFontRegistry.cs` and splitting `ModHudView` `PooledLabel` into a two-layer stack: a backing `Stroke` label carrying outline + shadow underneath an unstroked (`unityTextOutlineWidth = 0f`) `Fill` label or integer-pixel clipped 4-stop vertical gradient slice stack (`Color`/`ColorMid`/`ColorLow`/`ColorBottom`).
   - Added canonical `HudHeraldStyle` table in `ModHudAnim.cs` matching `HpHerald.Pure.cs` / `BarRenderer.HpBars.cs` (`Cinzel` 36 px / ls 3.6 boss name with 4-stop silver-to-theme gradient, `Cinzel` 15.6 px / ls 5 gold/crimson epithet, `Barlow` 21 px / `Barlow SemiBold` 15 px flush-baseline HP numbers, crimson `FINAL FORM` watermark at 0.28 alpha with crimson glow, curls enabled in both looks), plus `HeraldTextStyleTableAndLuaBossTextMatchSpec` in `BossBarsApi14Tests.cs`.
6. **Blade-polygon clipping, Cinzel Ink fiend plates, and frosted glass in both looks (`0e519c05d`)**:
   - Replaced unclipped `AddRect` ember glow with `HudGeom.ClipBandX` inside the inner blade polygon, added exact 4-stop `AddEmberChipPoly`, added `HudGeom.PointInBlade` + `HudGeom.TryClipChipSparkToBlade` so every fill, chip, glow band, lead edge, refill sweep, tick, and spark stays strictly inside the tapered hexagonal blade (points included) at every scale and aspect ratio.
   - Split `HudMeshCanvas` into 3 ordered passes (`BackVerts` scrim/halos/outer rim -> `GlassVerts` live 1/4-res blurred scene with corrected bottom-up UI Toolkit UV `v = 1 - y / canvasH` -> `Verts` wash/frost/fills/rim/gems/plates) and enabled frosted glass in **both** Remastered and Classic looks (`bool hasBlur = glassTex != null`).
   - Switched fiend plates in `main.lua` from Rubik 13.5/16 to `Cinzel` 12.5 px silver-gradient names + `Barlow` 14.5 px HP + Ink beveled steel-rim frame (`0x8E93B4`); seated phase gems at `y0 - 1*s` and matched curl width/alpha (`1.2*s`, `0.72`).
   - Added `ChipGlowFillsAndSparksStayStrictlyInsideTaperedBladeAtEveryScaleAndAspect` (720p, 4:3, 1080p, 1440p, 4K, including Geneaux `0.9703..1.0` inside the right tip) and `BundledBossBarsUsesCinzelFiendPlatesAndFrostedGlassInBothLooks`.
7. **Multi-form phase capture, Linear glass calibration, and float anchor (`31ed9abb7`, `2b6c83e7d`)**:
   - Added `--boss-bars-phases`, `--party=HEX16`, and `glass=yes/no` reporting to `BossBarsSelfTest.cs` to capture Yunalesca Forms 1, 2, and 3 Final Form live.
   - Calibrated `GlassFrostTopAlpha = 0.06f` for Unity Linear color-space blending (eliminating the milky white top stripe on empty glass bars) and aligned damage floats using measured `SuffixMeasuredWidth`.
8. **`AddThreeStopPoly` scratch-buffer aliasing bug caught on 3× zoom (`1ac429a44`)**:
   - 3× zoom inspection of `fiends-mihen` and `bfa` showed the bottom half of Ink plate 5 px HP lips and faceted phase diamonds missing because `DrawInkPlate` and `DrawFacetedDiamond` passed `_polyD` into `AddThreeStopPoly`, which overwrote `_polyD` on the upper half's `ClipBandY`.
   - Switched `AddThreeStopPoly` and `AddEmberChipPoly` to clip into dedicated `_polyE`, restoring full 5 px 3-stop Ink lips and full 4-sided faceted phase gems (verified on 3× zooms of `fiends-mihen`, `seymour-flux`, `bfa`, and `yunalesca` Forms 1–3).
9. **Clean `ffxu-dev` merges (`23279b577`, `42080be8d`, `5d23e7213`)**: up to `120d5a2b3` with zero conflicts.

## Visuals and Comparison Pack

Inspected the original lane's contact sheets, stills, and 60 fps clips, then captured fresh matched stills on `x-left` at `5d23e7213` across Remastered and Classic, 16:9 and 4:3, Sensor on/off, multi-form phases, helpers, Overdrive sub-blades, and fiends.

Comparison stills and 3× nearest-neighbor crop-zooms are in `.scratch/boss-bars/compare/` with full pair-by-pair table in `.scratch/boss-bars/compare/INDEX.md`:
- **14 matched stills:** `yunalesca-p1-ffxu.png`, `yunalesca-p2-ffxu.png`, `yunalesca-final-ffxu.png`, `yunalesca-4x3-ffxu.png`, `overdrive-sin-ffxu.png`, `seymour-flux-ffxu.png`, `bfa-ffxu.png`, `geneaux-ffxu.png`, `geneaux-hit-ffxu.png`, `geneaux-classic-hit-ffxu.png`, `geneaux-glass-remastered-ffxu.png`, `geneaux-glass-classic-ffxu.png`, `fiends-mihen-ffxu.png`, `fiends-crowd-ffxu.png`.
- **7 3× crop-zooms verified visually:**
  - `zoom-yunalesca-name-3x.png` & `zoom-yunalesca-final-name-3x.png`: solid full-weight Cinzel Bold glyphs (`"A"` crossbar completely intact), smooth 4-stop silver-to-theme gradients, bold gold/crimson epithets, glowing `FINAL FORM` crimson watermark, and full 4-sided faceted diamond phase gems.
  - `zoom-geneaux-chip-3x.png` & `zoom-geneaux-classic-chip-3x.png`: zero orange chip or spark pixels outside the right tapered blade tip at `2,911 / 3,000`, clean `-89` float directly above `2,911`.
  - `zoom-glass-remastered-3x.png` & `zoom-glass-classic-3x.png`: live blurred Kilika foliage right-side up inside the empty frosted glass blade in both Remastered and Classic (`glass=yes`), with subtle frost sheen and no milky stripe.
  - `zoom-fiends-mihen-3x.png`: Cinzel Bold silver-gradient names, Barlow Bold HP numbers, beveled Ink steel rim, and full 5 px 3-stop jade HP lip readable over bright Mi'ihen sky.
- **Clearance:** clear of battle menus, CTB bar, party panel, and subtitles across 16:9 and 4:3 in both looks.

## Safety of API 14

- **Hard caps:** `MaxHudGroups = 24`, `MaxHudBars = 32`, `MaxHudPlates = 32`, `MaxHudTexts = 64`, `MaxHudFloatsPerMod = 16` (`MaxHudFloats = 64` global), `MaxModSettings = 32`, bounded widths/sizes/priorities (`1..100`), finite-number checks rejecting `NaN`/`Infinity`.
- **Execution budget & read-only state:** `ffxu.draw` / `ffxu.ui.claim` / `ffxu.ui.settings` run inside MoonSharp's instruction/memory/UI budgets; `battle_scene`, `extra_flags`, `monster_id`, `raw_hp`, `raw_max_hp`, `overkill`, `targeted`, `depth` are read-only values on Lua tables (`api >= 14` gated).
- **Claim scoping & lifecycle:** `ffxu.ui.claim` can only suppress lower-priority bar-only `follow` windows (`ModWindows.IsBarWindowSuppressed`) and the fallback native enemy OD gauge (`BattleHudView.EnemyOverdriveCoveredByMod`) — never battle menus, CTB, party panel, or non-bar windows (e.g., `encounters` field counter stays visible). All `ffxu.draw` elements and claims are cleared automatically on mod disable, stop, reload, or battle end.
- **API 1–13 isolation:** unchanged (`ModdingTests` passes intact).

## Native ABI Change

- `native/ffx-unity-core/src/battle.rs`, `src/abi/battle.rs`, `native/include/ffx_unity_battle.h`, `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Battle.cs`.
- **Two-way compatibility:** `extra_flags` reuses previously-zero padding byte 11 of `FXBV` battler records (unchanged header/record sizes and version, so old C# readers ignore it and old native libraries deliver `0`). `ffxu_battle_scene(g)` is an additive C export guarded in C# by `EntryPointNotFoundException` (`_noBattleScene = true` -> returns `0`).
- **Agreement with B319 Sensor (`native/ffx-unity-core/src/sensor.rs`):** both restrict overkill fields to monster slots (`>= FIRST_MONSTER` / `0x14..=0x1b`), read threshold `+0x5a4 > 0` and counter `+0xf60 <= 0`, check overkill flag `+0xf5f != 0`, and gate on `ffx_battle::death::bridge::NO_OVERKILL.get(mem) == 0`.
- **Tests:** Rust unit test `extra_flags_read_overkill_and_threshold_spent_and_scene` + `battle_scene_returns_zero_without_a_game`, C ABI `smoke.c` (`ffxu_battle_scene(NULL) == 0`), and C# `BattleView.TryRead` `ExtraFlags` tests.

## Licences

- Four SIL OFL 1.1 fonts (`Cinzel-Bold.ttf`, `BarlowSemiCondensed-Bold.ttf`, `BarlowSemiCondensed-SemiBold.ttf`, `Rubik-SemiBold.ttf`) under `unity/FFXUnity/Assets/FFXU/Runtime/UI/Resources/`, paired with full `Cinzel-OFL.txt`, `BarlowSemiCondensed-OFL.txt`, `Rubik-OFL.txt`, and attribution in `THIRD-PARTY-NOTICES.md`.
- Bundled `StreamingAssets/mods/boss-bars/` adapts `ffx-bossbars` (Unlicense OR CC0-1.0), noted in `THIRD-PARTY-NOTICES.md`.
- No GPL/LGPL code and nothing game-derived entered git; `python3 -I tools/check-privacy.py` clean.

## Cost

Measured on `x-left` (`--exclusive`, `1861x1024 Vulkan`, Geneaux + 2 Tentacles, A/B/A/B 8 s each, frosted glass active `glass=yes`, `.scratch/xleft/20261214-160015-605386.log`; `1ac429a44` changed only scratch array index `_polyD -> _polyE` with identical geometry/vertex counts):

`GPU during the run: others 0.5% on average, 1.1% at most (16:00:21 gnome-shell:1.1), over 21 samples; GPU busy 58% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 28% at most`

- `off-1` (1788 f): `mods` 0.078 ms (p95 0.161 / p99 0.177), `mods alloc` 1,689 B (p95 10,560 / p99 10,560), `frame GC` 4,787 B (p95 13,136 / p99 13,264), `mainWork` 2.816 ms (p95 3.795 / p99 4.232), `render` 1.255 ms (p95 1.648 / p99 1.733), `gpu` 3.189 ms (p95 3.891 / p99 4.627).
- `on-1` (1698 f): `mods` 0.218 ms (p95 0.621 / p99 0.672), `mods alloc` 13,839 B (p95 96,496 / p99 96,560), `frame GC` 24,523 B (p95 99,072 / p99 99,312), `mainWork` 3.098 ms (p95 4.356 / p99 4.889), `render` 1.264 ms (p95 1.632 / p99 1.825), `gpu` 3.357 ms (p95 4.370 / p99 5.479).
- `off-2` (1807 f): `mods` 0.077 ms (p95 0.160 / p99 0.185), `mods alloc` 1,675 B (p95 10,560 / p99 10,560), `frame GC` 3,179 B (p95 13,136 / p99 13,136), `mainWork` 2.854 ms (p95 3.876 / p99 4.214), `render` 1.240 ms (p95 1.610 / p99 1.745), `gpu` 3.177 ms (p95 3.787 / p99 4.832).
- `on-2` (1701 f): `mods` 0.221 ms (p95 0.632 / p99 0.729), `mods alloc` 13,873 B (p95 96,496 / p99 96,560), `frame GC` 24,501 B (p95 99,072 / p99 99,136), `mainWork` 3.129 ms (p95 4.468 / p99 5.045), `render` 1.268 ms (p95 1.651 / p99 1.779), `gpu` 3.357 ms (p95 4.400 / p99 5.469).
- **Mean delta (Off -> On):** `mods` +0.14 ms, `mainWork` +0.28 ms, `render` +0.02 ms, `gpu` +0.17 ms, `mods alloc` +12.2 KB/f (down from +20.6 KB/f in the pre-review report after `bc87b9a7b`; 0 B/frame in host animation and label pooling).

## Checks (at `5d23e7213`)

- `tools/native.sh clippy`: 0 warnings.
- `tools/native.sh test linux`: **733 passed**, 0 failed, 4 pre-existing ignored, 0 game-gated skipped.
- `tools/native.sh build linux` & `tools/native.sh install-unity`: ok (`libffx_unity_core.so` built at `5d23e7213`).
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Mod|Lua|BattleHud|Sensor|Encounter|BossBar"`: **1,588 passed, 0 failed**, 27 skipped, 2 inconclusive in unrelated `HairStrandTests`/`QuitCodesTests` (real `settings.json` touched by a live desktop FFXU player during the run); `BossBarsApi14Tests|SelfTestRetapGuard`: **27/27 passed, 0 failed**.
- `tools/unity.sh build linux64`: Succeeded (0 errors), synced to `x-left`.
- Live `--selftest-boss-bars` on `x-left` (0 exceptions across all `log-scan.py` checks):
  - Remastered Geneaux (`boss`, attack + Sensor): PASS (`20261214-163108-1357212.log`, `glass=yes`).
  - Classic Geneaux (`classic`, attack + Sensor): PASS (`20261214-163108-1357213.log`, `glass=yes`).
  - Mi'ihen fiends (`fiends`): PASS (`20261214-161909-1062019.log`).
  - Seymour Flux (`boss`): PASS (`20261214-162245-1153688.log`).
  - Braska's Final Aeon (`boss`, attack): PASS (`20261214-162245-1153689.log`).
  - Yunalesca all 3 forms (`boss`, `--boss-bars-phases`): PASS (`20261214-163153-1373932.log`).
- `tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS**, 3/3 exact map/update matches, median / worst mean RGB diff **6.895 / 9.139**.
- Box cleanup: `x-left` cleaned (`Removed /data/shared/ffxu-runs/boss-bars-review (839M)`), `x-boss` clean.

## Follow-ups (non-blocking)

- Minor polish items noted in `.scratch/boss-bars/compare/INDEX.md`: Yunalesca Form 3 epithet in `catalog.lua` reads `MOTHER OF THE CALM` vs `MOTHER OF THE ETERNAL CALM` in `ffx-bossbars`, and BFA's twin helper plates slightly truncate `YU PAGODA (RIGH...` at default 220 px helper width.

## Owner check

Owner check: try in build NNN: fight Yunalesca (including Final Form), Sinspawn Geneaux (take a hit to check the clipped ember chip and `-89` float), and Mi'ihen fiends in both Remastered and Classic looks; inspect `.scratch/boss-bars/compare/` (`INDEX.md` + 3× zooms); toggle Settings › Mods › Boss bars › HP visibility to `Only with Sensor/Scan` (frosted glass empty track visible in both looks, name/frame/phase marks kept, fill/numbers hidden); disable Boss bars and confirm `encounters` HP labels return.
