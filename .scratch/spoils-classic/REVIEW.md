review spoils-classic: land with follow-ups
reviewed head: d579ad53 (lane head 9636fa81 + 8 review commits, merged ffxu-dev 221786a6)

# Review of lane B121 `spoils-classic`

## Findings and fixes (one commit each)

1. **High — EditMode test mutated real `settings.json` (`4adcf562`, fixed).** `Spoils3DTests.SettingsRowStaysUnlockedAndToggleableInClassic` (`Spoils3DTests.cs:139-167`) set `UserSettings.Current.ClassicLook = true` and stepped the `"3D spoils"` row, which flushed `ClassicLook=true, Spoils3D=false` to `Paths.Data/settings.json` and broke four `IntroFireTests` on subsequent runs; `finally` also called `LiveLook.ResetForTest` instead of `ForgetForTest`. Fixed by adding `OptionsPanel.SuppressSaveForTest` (`OptionsPanel.cs:862`), restoring `prefs` before `Dispose()`, and calling `LiveLook.ForgetForTest()`.
2. **Medium — `ShadowView` gated `RenderSettings.sun` / light config behind a permanent flag (`8caf1593`, fixed).** `ShadowView.Light()` (`ShadowView.cs:234-241`) skipped restoring `shadowResolution`, `usePipelineSettings`, and `RenderSettings.sun` once `_lightConfigured` flipped true, and `LightData()` checked `_light` instead of tracking `_cachedLight`. Replaced `_lightConfigured` with zero-alloc conditional checks and explicit `_cachedLight`.
3. **Medium — `GameStateView.Skipped` dedup dropped real second skips after `Clear()`/`Remove()` (`1fed976f`, fixed).** `_skippedKeys` (`GameStateView.cs:427-448`) never cleared when callers mutated public `Skipped`. Added `_skippedKeys.Count > Skipped.Count` reset and normalized `a.Model ?? ""`.
4. **Medium — JSON span parsers accepted truncated/malformed input and fragile object splits (`6ca93eb1`, fixed).** `FfxGame.TryParseTiming` (`FfxGame.cs:174-206`) did not check `{...}` framing, value delimiters, or `double.IsFinite`; `PollFlashMovies` (`FfxGame.Content.cs:180-222`) split naively on `}` and missed whitespace after `:` in `"name"`. Hardened both (`TryParseTiming`, quote-aware `ParseFlashMovies`, zero-alloc).
5. **Low — `AudioReplacementView` skipped initial `AudioHolds` read before first channel (`bbf9c060`, fixed).** Added one-time `_levelsSeeded` per game session (`AudioReplacementView.cs:75-86`) so initial unheld volumes are captured before a later music/voice hold with 0 B/frame steady state.
6. **Low — `WaterRules.Clarity.Equals` used `==` on floats (`aeb2be64`, fixed).** Switched to `float.Equals` (`WaterRules.cs:67`) so `NaN` equality stays reflexive and matches `ValueType.Equals` / `GetHashCode`.
7. **Tests & Classic Sell shot (`76224809`, `f9b92d98`).** Added 9 EditMode tests in `Spoils3DTests.cs` covering `GameSettings.Arg`/`Flag`, `TryParseTiming`, `ParseFlashMovies`, `Clarity` equality/0-alloc, `ShadowRule.Key`/`ShadowView` camera & sun recovery, `GameStateView.Skipped` after `Clear`/`Remove`, `BattleHudView` Overdrive pulse visibility/cover/results, full `0..118` `ItemIcons.IconUv` 17-column wrap/missing-atlas/key-item/ability/release/0-alloc, and old saved `settings.json` default; added `item-sell-classic.png` capture under `--shop-shots` in `ShopSelfTest.cs:355-363`.

## Verified against upstream & brief (no change needed)

- **Item icons vs `upstream/ffx-rust`:** `item.bin` byte `+0x14` (`ffx-menu/src/tk.rs:12749`), `id >> 12 == 2` item range, sheet `0x3dc0` 17 columns × 15×18 over 256×128 (`ffx-system/src/tolib.rs:10777-10786`, `MaxIconIndex = 118` exact). `menu_us/d3d11/icon.dds.phyre` → `menu/d3d11/icon.dds.phyre` fallback verified; texture created non-readable once per session, released on `Application.quitting`, never re-decoded per room, 0 B/frame from `ItemIconElement`.
- **Native ABI:** `ffxu_item_icon` bounds-checked in Rust (`u16::try_from`, `(id >> 12) == 2`, `table.record`, `rec.get(0x14)`), declared in `ffx_unity_classic.h` and `NativeMethods.cs`, 189 `ffxu_*` exports verified via `nm -D` on installed and built-player `libffx_unity_core.so`, `Interop/README.md` updated.
- **Classic & pictures:** Inspected all 7 lane shots in `.scratch/spoils-classic/shots/` plus 6 new review shots in `.scratch/spoils-classic/shots/review/` (`field-items-{remastered,classic}.png`, `item-{buy,sell}-{remastered,classic}.png` at 1920×1080 on `x-boss`): crisp icons across potions, phoenix down, status cures, elixir, spheres, map, and offensive items in both looks.

## Checks

- `FFX_GAME_DIR="$(tools/find-game.sh)" tools/native.sh test`: **315 + 1 + 1 + 1 passed, 0 failed, 3 ignored** (2 unit + 1 audit). `tools/native.sh clippy`: **0 warnings**.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode` (at `d579ad53`): **1,860 total, 1,853 passed, 0 failed, 7 skipped** (`Spoils3DTests` 45/45).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`, `ffxu_item_icon` verified in player plugin.
- `tools/xleft.sh sweep 7 15 27` (`d579ad53`): **3/3 PASS**, exact map/update matches (`7: 9.051`, `15: 6.896`, `27: 6.667`; median `6.896` / worst `9.051`).
- **Results cost (`x-left --exclusive`, `d579ad53`, `1861×1024`, RX 5700 XT, Vulkan):**
  - **Remastered** (`GPU during the run: others 0.6% on average, 1.5% at most (04:35:37 gnome-shell:1.5), over 29 samples; GPU busy 45% on average; shader clock 800-920 MHz, memory clock 100-875 MHz; box CPU busy 36% on average, 57% at most`, `firstOpen 10.931 ms`, spoils `5.623 ms`):
    - Off (`4536` frames): main-work `1.916 / 3.030 / 3.351 ms`, render `0.763 / 1.002 / 1.119 ms`, GPU `1.784 / 1.950 / 1.961 ms`, frame-gap `2.647 / 3.267 / 3.563 ms`, GC `161.097 B/frame`
    - On (`4328` frames): main-work `1.972 / 3.064 / 3.301 ms` (`+0.056 ms`), render `0.825 / 1.051 / 1.144 ms` (`+0.061 ms`), GPU `1.862 / 2.035 / 2.043 ms` (`+0.078 ms`), frame-gap `2.773 / 3.326 / 3.588 ms`, GC `161.043 B/frame` (`0 B/frame` delta)
  - **Classic** (`GPU during the run: others 0.6% on average, 1.2% at most (04:38:41 gnome-shell:1.2), over 28 samples; GPU busy 38% on average; shader clock 800-815 MHz, memory clock 100-875 MHz; box CPU busy 21% on average, 32% at most`, `firstOpen 13.210 ms`, spoils `6.870 ms`):
    - Off (`5988` frames): main-work `1.362 / 2.461 / 2.761 ms`, render `0.568 / 0.726 / 0.834 ms`, GPU `1.300 / 1.354 / 1.363 ms`, frame-gap `2.005 / 2.654 / 2.902 ms`, GC `160.754 B/frame`
    - On (`5580` frames): main-work `1.372 / 2.453 / 2.772 ms` (`+0.010 ms`), render `0.629 / 0.792 / 0.880 ms` (`+0.062 ms`), GPU `1.381 / 1.433 / 1.441 ms` (`+0.081 ms`), frame-gap `2.151 / 2.719 / 2.948 ms`, GC `208.820 B/frame`
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Follow-ups

1. **Leftover results-screen allocations (~161 B/frame base, +48 B/frame in Classic spoils-on):** ~96 B/frame from `SaveController.Tick` and ~64 B/frame from merged `pause-info`/`char-shadows`/`weapon-group`, plus ~48 B/frame in Classic when the spoils atlas renders (likely URP submission without Remastered's blur backdrop); out of scope for B121.
2. **Dead `_snapshotResult` / `ReadSnapshots` in `FfxGame.cs`:** unused since `SnapshotsHeld` switched to `ReadSnapshotTiming`; tidy in a future interop cleanup.
3. **Left in `.scratch/spoils-classic/`:** `PROMPT.md`, `LEAD-NOTE-0335.md`, `REVIEW-PROMPT.md`, `REPORT.md`, `REVIEW.md`, `shots/` (7 lane PNGs + 6 review PNGs under `shots/review/`). Remote run folders cleaned on `x-left` and `x-boss`.
