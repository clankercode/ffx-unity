review subtitle-weight: land
169cbc23

# Review of B200 subtitle-weight

Reviewed `git diff ffxu-dev...HEAD` (lane head `e1e74c1a`, report `f3bd1418`), merged `ffxu-dev` (`17ad59c3`, `169cbc23`), fixed 4 bugs found in review (one commit each, with EditMode tests), rebuilt the Linux player, and verified live on `x-boss`.

The lane solves the owner's report (`genk13`, 3440×1440, UI scale 0.80): in Remastered, bare lines draw full-width white Lato Bold glyphs over an outside-only dark stroke with no shadow, while Classic keeps B184 and "Subtitle background" still adds the feathered band.

## Findings and fixes

1. **High — Button `<mark>` pills turned into an opaque grey slab with black side borders on heavy bare lines** (`MessageView.cs:931-954`, `:1441-1452`, `:1472`; fixed in `82f458dc`).
   - `Markup.Button` emits `<mark=#ffffff26 padding="4,4,0,0"><b>...</b></mark>`. Sending `<mark>` to both `Body` (3.5 px dark outline) and `Fill` caused `Body`'s outline to turn the mark quad opaque with dark vertical edges, and `Fill`'s mark then drew over `Body`'s stroke (`review-runs/crops/zoom-mark-3440.png`).
   - Fix: `MessageView.StripMarks` removes `<mark...>`/`</mark>` for the heavy stroke layer only (zero allocation when no `<mark>` is present; cached per text change in `_rawBody`/`_strokeBody`), and `SyncStyle` restores `<mark>` on `Body` when switching to Classic. Verified in `review-runs/post/crops/zoom-mark-3440-fixed.png` and `HeavyStrokeLayerStripsMarkTagsOnlyAndRestoresThemInClassic`.
2. **Medium-High — Classic `Bare` toggle skipped updating `Body.style.unityFontDefinition`** (`MessageView.cs:1459-1474`, `Ui.cs:62-66`; fixed in `4b13a732`).
   - `SyncStyle` cached only `Heavy` and `_styled`. In Classic, `Heavy` is always `false`, so reusing a window across plated (`Bare=false`, Regular) and bare (`Bare=true`, Semibold) lines returned early without updating the font.
   - Fix: cache `_styledBare` alongside `Heavy`. Tested in `ClassicBareToggleStillUpdatesTheSubtitleFont`.
3. **Medium — `FitFill()` via `GeometryChangedEvent` lagged one layout pass behind `Body`, and empty body left `Fill` displayed** (`MessageView.cs:1206`, `:1351`, `:1379`, `:1514-1521`, `:1615-1626`, `ffxu.uss:295-314`, `docs/dev-tools.md:1220`; fixed in `c958e101`).
   - Copying `Body.layout` into `Fill.style.left/top/width/height` on `GeometryChangedEvent` left `Fill` one pass behind `Body` whenever a bare line opened, resized, wrapped, or typed out; `Ui.Show(w.Body, layout.Body.Length != 0)` also left `Fill` displayed. Comments/docs also called `Fill` a child of `Body`.
   - Fix: wrap `Body` and `Fill` in `.message-body` (`BodyWrap`), stretch `Fill` via `position: absolute; left: 0; top: 0; right: 0; bottom: 0; margin: 0;` in the same Yoga pass, drop `FitFill` and its `GeometryChangedEvent` callback, move `SetGamePitch` body margins and empty-body visibility onto `BodyWrap`, and fix comments/docs. Tested in `FillSharesBodyWrapperAndHidesWithEmptyBody`.
4. **Low — `Ui.LoadCjkFonts` gated CJK bold fallbacks on `_subtitleFont != null` alone** (`Ui.cs:367-393`; fixed in `694b2d3c`).
   - If Lato Semibold were missing while Lato Bold loaded, `_subtitleBoldFont` received an empty `_subtitleFallbacks` list.
   - Fix: `Ui.NeedsSubtitleFallbacks(_subtitleFont != null, _subtitleBoldFont != null)`. Tested in `CjkSubtitleFallbacksBuildWhenEitherSubtitleFaceExists`.

## Other review checks

- **Cost, memory, IL2CPP:** `SetBodyText` allocates nothing per frame (`StripMarks` returns the input string when no `<mark>` exists and caches per text change). `BodyWrap` removes the `GeometryChangedEvent` callback. `Ui.OnDestroy` (`Ui.cs:1139`) destroys `_subtitleBoldFont` alongside `_subtitleFont`, `_textFont`, `_fontFallbacks`, and `_subtitleFallbacks`. All changes are pure C# / UI Toolkit with no reflection or native delegates (IL2CPP-safe). Note: the lane's cost figures (`1.079/1.687` vs `1.117/1.781` ms main-work, `0.354/0.423` vs `0.357/0.406` ms GPU) were taken on `x-boss` hidden rather than `x-left --exclusive`, though the static second label adds no per-frame C# work.
- **Licence:** `Lato-Bold.ttf` verified via TTF `name` table (`Lato Bold`, `Version 2.015; 2015-08-06`, copyright `2011-2015 by tyPoland Lukasz Dziedzic`, `http://scripts.sil.org/OFL`, matching `Lato-Regular.ttf` and `Lato-Semibold.ttf`). Covered in `THIRD-PARTY-NOTICES.md:62-64` and `unity/FFXUnity/Assets/FFXU/Runtime/UI/Lato-LICENSE.txt`.
- **Scope (`BlitzSelfTest.cs` and `BlitzTests.cs`):** Appropriate, not scope creep. `BlitzSelfTest.cs` already owns `--blitz-sizes-bare`, `--blitz-test-line`, and `--blitz-battle` (B154/B184); adding `--blitz-ui-scale=P` (10 lines, documented in `docs/dev-tools.md:1253`) enables captures at the owner's 0.80 UI scale. `BlitzTests.cs` is the existing home of B154/B184 bare-line tests (`SubtitleBackgroundIsOffByDefaultAndOnlyInRemastered`, `ABareLineHasNoBandByDefault`, `BareBandFollowsTheLookWithoutAWindowUpdate`).

## Pictures inspected (all in `.scratch/subtitle-weight/`)

- **Lane pictures:** `owner-crop-x3.png`, `compare-owner-vs-after-3440-ui80.png`, `compare-luca01-3440-ui100.png`, `compare-dark-3440-ui100.png`, `after2/crop-dark-3440-ui80.png`, `after2/crop-dark-1920-ui80.png`, plus cropped Classic `after2/luca01-003-size-3440x1440-classic.png` and `after2/dark-003-size-3440x1440-classic.png`. Remastered shows full-width white Lato Bold glyphs with a thin outside-only dark stroke and no shadow; Classic retains B184's thinner outlined/shadowed look.
- **Review pre-fix (`e1e74c1a`, `review-runs/crops/`):**
  - `rich-dark-1920-ui80-rem.png`, `rich-dark-3440-ui80-rem.png`, `rich-bright-1920-ui80-rem.png`, `rich-bright-3440-ui80-rem.png`, `zoom-mark-3440.png`: Al Bhed pink (`Peyd ybbun`), blue, red, yellow, and multi-line wrapping aligned cleanly with dark outside-only stroke, **except** `{0b:20}` (`Press S`) rendered as an opaque grey slab with black side borders and washed-out outline (Finding 1).
  - `jp-1920-ui80-rem.png`, `jp-3440-ui80-rem.png`, `jp-3440-ui80-cls.png` (`devsave=30 --language=jp`): Noto Sans CJK JP Bold fallback renders crisp, aligned white kanji/kana (`ダット / ホントに出発しちゃうんスか？`) with outside-only dark stroke in Remastered and B184 in Classic.
  - `battle-1920-ui80-rem.png`, `battle-3440-ui80-rem.png`, `battle-3440-ui80-cls.png` (`devsave=7 --blitz-battle=8,0,4`, Garuda tutorial): Remastered battle subtitle (`Tidus / A flyer...that's / your department, right?`) reads clearly over bright sunlit Besaid sand; Classic unchanged.
  - `band-3440-ui80-rem.png`, `band-3440-ui80-cls.png` (`--subtitle-background=on`): Remastered adds the feathered dark band behind bold text; Classic has no band.
- **Review post-fix (`694b2d3c`, `review-runs/post/crops/`):**
  - `zoom-mark-3440-fixed.png`, `rich-dark-1920-ui80-rem.png`, `rich-dark-1920-ui100-rem.png`, `rich-dark-3440-ui100-rem.png`: `[S]` button pill is now translucent with no black side borders, `S` keeps its aligned stroke, Al Bhed pink and colour tags remain crisp, and 2-line wraps stay pixel-aligned at both 1920×1080 and 3440×1440, UI 0.8 and 1.0.
  - `luca01-ui80-000..003`, `luca01-ui80-008-bare.png`, `luca01-ui80-010-bare.png`, `luca01-ui100-002..003`: bright-stone Luca cutscene lines (Datto, Wakka, 2- and 3-line subtitles) show crisp outside-only stroke, no shadow, no halo gap, no doubled edge in Remastered, and unchanged B184 in Classic.
  - `besaid-ui80-000-size-1920x1080-remastered.png`, `besaid-ui80-002-size-3440x1440-remastered.png`: bright sunlit Besaid sand with Al Bhed pink, colour tags, `[S]` button pill, and multi-line wrap — crisp and legible throughout.

## Checks

- Before fixes (`f3bd1418`):
  - `tools/unity.sh check`: `FFXU compile ok`
  - `tools/unity.sh test EditMode "Message|Subtitle|Ui|Font|Blitz"`: `233/233` passed (`0` failed, `.scratch/unity-EditMode.tx3EzuV9.xml`)
  - `python3 -I tools/check-privacy.py`: `privacy: clean`
  - 5 `x-boss` runs (`rich-dark-ui80`, `rich-bright-ui80`, `jp-luca01-ui80`, `battle-ui80`, `band-bright-ui80`): all PASS, `log-scan` 0 errors.
- After fixes and merge (`169cbc23`):
  - `tools/unity.sh check`: `FFXU compile ok`
  - `tools/unity.sh test EditMode "Message|Subtitle|Ui|Font|Blitz"`: `237/237` passed (`0` failed, `.scratch/unity-EditMode.z9JANS21.xml`)
  - `tools/unity.sh build linux64 --full`: `FFXU build linux64: Succeeded (0 errors)` (at `694b2d3c`; subsequent merge `169cbc23` touched only `ko-ragdoll` and `flora-rooms`)
  - `python3 -I tools/check-privacy.py`: `privacy: clean`
  - 5 post-fix `x-boss` runs (`rich-dark-ui80`, `rich-dark-ui100`, `luca01-ui80`, `luca01-ui100`, `bright-besaid-ui80`): all PASS, `log-scan` 0 errors.

## Owner check

In Remastered at 3440×1440 (UI scale 0.8 and 1.0), check cutscene subtitles (e.g. Moonflow `genk13` Kimahri or Luca `luca01` Datto), a battle tutorial subtitle, an Al Bhed line with pink letters, and a prompt with a button key icon. Letters should be bold with full fill width, a thin dark stroke outside only, and no shadow; button prompts should keep a light translucent pill without black side borders. Press F7: Classic keeps the previous outlined/shadowed look, and Settings › Interface › "Subtitle background" still toggles the dark band in Remastered.

## Follow-ups

None blocking. Minor notes only:
- During a brief (~150 ms) window opacity fade, UI Toolkit multiplies `Panel.style.opacity` per child so `Fill` briefly composites over `Body`'s dark face at partial alpha; imperceptible at normal speed.
- The lane's frame-cost numbers were captured on `x-boss` hidden rather than `x-left --exclusive`, acceptable here since the static label adds zero per-frame C# work.
