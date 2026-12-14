land
reviewed head 2f29f3f03

Independent quick review of lane B340 (`final-form-blur`, implementer head `d28e07562`) covering `ModFontRegistry.ResolveWatermark`, `ModHudView.PlaceLabel` / `DrawText`, the TextCore `letterSpacing` unit fix and `getFontFeatures = false`, `ModHudAnim`, and `boss-bars/main.lua`. Two real bugs were found, reproduced with failing-first EditMode tests, and fixed in `2f29f3f03`.

## Findings & fixes (`2f29f3f03`)

1. **Mod/watermark SDF atlases never freed on quit or HUD teardown (`ModHudView.cs`, `Ui.cs`, `ModFontRegistry.cs`)** — failing-first test `WatermarkAtlasIsCachedAcrossBattlesAndLooksAndFreedOnDispose` (failed before fix with `ModHudView.Dispose() must release cached watermark SDF atlases: Expected: 0, But was: 1`):
   - `ModFontRegistry.ClearCache()` was never called anywhere in runtime code. On quit (`Ui.OnDestroy` / `ModRuntime.OnDestroy`) or disabling mods (`ModRuntime.TurnOff`), both the 1024×1024 normal mod SDF atlases and the new 512×512 soft-SDF watermark atlas remained alive, and `Ui.OnDestroy` destroyed `_fontFallbacks` while `ModFontRegistry`'s cached `FontAsset`s still held references to them in `fallbackFontAssetTable`.
   - Fixed by calling `ModFontRegistry.ClearCache()` from `ModHudView.Dispose()` (alongside `HudGlassBackdrop.Dispose()`) and from `Ui.OnDestroy()` before destroying `_fontFallbacks`. Look switches (`LiveLook.Set` / `ModEvent.LookChanged`) do not tear down `ModHudView`, so the watermark atlas is built once, bounded to canonical bundled font resource names, reused across battles, bosses, and Classic/Remastered switches with zero leak per boss, and destroyed cleanly on teardown/quit.

2. **Stale pooled-label metrics when `_underLabels` switches between watermark and normal/OVERKILL modes (`ModHudView.cs`)** — failing-first test `UnderLayerPooledLabelRefreshesFillAndRingMetricsWhenSwitchingBetweenWatermarkAndNormal` (failed before fix with `reused underLayer PooledLabel switching watermark->normal must refresh pl.Fill fontSize even when size matches: Expected: 30.0f +/- 0.05f, But was: 0.0f`):
   - `_underLabels` is shared by `FINAL FORM` watermarks (`watermark = true`) and Look D `OVERKILL` letters (`watermark = false, haloRadius > 0.3f`). Because `PlaceLabel` skipped `ApplyLabelMetrics` on `pl.Fill` while `watermark == true` (and skipped `pl.WatermarkCopies` while `watermark == false`) while updating shared `pl.Text`/`Size`/`Ls`/`Align`/`MaxW`, reusing a pooled label across modes left any metric matching the previous mode stale on the newly shown layer (`pl.Fill` kept unset `0` fontSize/align on `true -> false`; `pl.WatermarkCopies` kept old text on `false -> true`).
   - Fixed by forcing full metric refresh on `pl.Fill` and `pl.WatermarkCopies` whenever `watermarkChanged` is true, and on `pl.Stroke` when re-enabled (`!wasStroke && wantStroke`).

## Static audit

1. **Watermark atlas, FINAL FORM, and OVERKILL paths:**
   - `ModFontRegistry.ResolveWatermark` caches by canonical resource name (`WatermarkByResource` / `WatermarkDefinitions`, bounded to the 7 bundled font resources; `64 pt / 16 px` SDFAA `512×512`).
   - `DrawText` preserves the `Smooth((pt - 0.82) / 0.60)` final-form fade-in in both looks (hidden before `StrikeAt`, full immediately when not in a phase transition).
   - `PlaceLabel` hides `Fill`/`GradWrap` on watermarks, pools the 8 staggered ring copies once per `PooledLabel`, and leaves B338's `OVERKILL` `haloRadius > 0.3f` path (crisp `Fill`, dark outline, coloured halo shadow on `_underLabelLayer`) intact.

2. **`letterSpacing` grep audit (which paths take the new unit conversion):**
   - **Takes the new TextCore unit path (`ModHudView.ApplyLabelMetrics` → `HudHeraldStyle.LetterSpacingToTextCoreUnits`, plus `asset.getFontFeatures = false` in `ModFontRegistry`):** ONLY API 14 `ffxu.draw.*` HUD labels rendered by `ModHudView` (`DrawText`, `DrawInkPlate`, `DrawLightPlate`, `DrawCoBossPlate`, `DrawFloats`). Across all bundled mods (`boss-bars`, `capture-helper`, `encounters`, `grant-ap`, `lightning-dodges`, `ronso-hint`), **only `boss-bars`** calls `ffxu.draw.*` (`main.lua` lines 221, 244, 264, 302, 526, 541, 603, 622). `ModFontRegistry` is used exclusively by `ModHudView` (plus `Ui.cs:440` `SyncFallbacks`).
   - **Unaffected (standard UI Toolkit USS / `Ui._textFont` / `Ui._subtitleFont`, never touch `ApplyLabelMetrics` or `ModFontRegistry`):**
     - Map: `Runtime/Map/Resources/ffxu-map.uss` (lines 20, 28, 33, 43, 63)
     - Setup / loading: `Runtime/Setup/Resources/ffxu-setup.uss` (lines 23, 96)
     - Menus & battle results: `ffxu-abilities.uss` (232), `ffxu-aeon-pages.uss` (29), `ffxu-battle-results.uss` (25), `ffxu-equipment.uss` (311, 412, 546, 602), `ffxu-formation.uss` (113), `ffxu-items.uss` (264, 594), `ffxu-party-picker.uss` (53, 63, 260, 334, 342), `ffxu-sphere-grid.uss` (113, 490, 664)
     - Subtitles, battle HUD, and all other bundled mods: zero `letterSpacing` changes and zero `ModHudView` / `ModFontRegistry` usage.
     - Bundled `.ttf.meta` files (`characterSpacing: 0`): unchanged.

3. **Long epithet shrink rule (16:9, 4:3, narrow plates) & allocations:**
   - Verified `HudGeom.CinzelUpperEm` against `Cinzel-Bold.ttf` `hmtx` (`upem=1000`): max A–Z error `0.005 em`, space exact `0.250 em`.
   - Checked all epithets in `boss-bars/lib/catalog.lua`; widest is `"WARDEN OF THE FINAL SUMMONING"` (`517.6 px` at 1080p, `size=15.6`, `ls=7.5`), followed by `"THE CALM LANDS' ROGUE MACHINA"` (`510.5 px`).
   - Fits with `plate_margin = 40` and `min_scale = 0.6` at 16:9 (`1920×1080` room `900`, `1280×720` room `600`, `960×540` room `450` — all scale `1.0`), 4:3 (`1440×1080` room `900`, `1440×1080` with 320px CTB avoid room `696`, `1024×768` room `640`, `800×600` room `500`, `640×480` room `400` — all scale `1.0`), and narrow plates (`500×720` room `279.6` → scale `0.810`, `480×1080` room `400` → scale `0.773`; `ComputeTextScale` applies identically to burning `OldText` and striking new text).
   - Steady-state allocation verified at `0 B` over 120 frames (`AllocCounter`) in `SubtitleLetterSpacingFixesTextCoreUnitLossFitsLongEpithetsAlignsPhaseAndAllocatesZero`.

## Checks

- `tools/unity.sh check`: `FFXU compile ok (dotnet: 15 projects, 0 errors)`
- `tools/unity.sh test EditMode "BossBar|Modding|HudAnim|Font|Text"`: **297 passed, 0 failed**, 1 pre-existing ignored (`NativeSceneLineSavesSearchesAndRevertsWhenTheGameIsPresent`), including both new regression tests and all existing `BossBarsApi14Tests`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`

## Follow-ups

None.
