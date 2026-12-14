land
reviewed head 176f9906c

# Independent review of B358 sphere-stock

## Findings

1. **Game data & 8-language audit (`SphereGridStock.cs`)**:
   - Verified all 112 `item.bin` entries and all 50 `sphere.bin` records directly against the game archive: exactly 30 items (`0x2046`–`0x2063`) have `sphere_id != 0xff` (`0..29`), while records `30..49` in `sphere.bin` are unused dummy entries (`behaviour=0`). No non-sphere item can appear in `FXSB`, all 5 basic activators stay in row 1, and all 25 non-basic spheres land in the right group (Special 6, Key 4, Attribute + Clear 11, Movement 4) with board-matched glyph colours.
   - Testing `FindCommonSphereAffix` + `ShortTag` against all 8 shipped languages (EN/JP/FR/DE/IT/ES/KR/CH) found three bugs (fixed in `69eafba6f`):
     - **Spanish (`sp`) prefix over-capture & duplicate tag**: all 5 basic activators start with `"Esfera de "`, whereas 13 non-basic spheres start with `"Esfera "` without `"de "`. Failing to strip `"Esfera "` left `"E"` prepended and collided Defense (`0x2058`) and Magic Def (`0x205a`) onto duplicate `"EDef"`.
     - **Full-width CJK key spheres (`jp`/`kr`/`ch`)**: kernel text uses full-width `Ｌｖ．１..４`, which `ExtractKeyTag` missed because it only checked ASCII `'0'..'9'`, falling through to wide 4-char `"Ｌｖ．１"`.
     - **Accented Latin words (`fr`/`es`)**: `ContainsNonAscii` (`> 127`) treated accented Latin words as CJK (4 chars vs 3 chars for unaccented Latin). `FindCommonSphereAffix` also stopped after the first two ordinary activators instead of intersecting all of them.
2. **Pooled tooltip horizontal shift & pool hygiene (`SphereGridView.cs`)**:
   - When a later chip disappeared or appeared in the right-aligned (`justify-content: flex-end`) extra stock bar on a single line without changing `_topBar`'s outer rect, the hovered chip shifted horizontally (`205 px` in EditMode) while `_stockTooltip` stayed at the old X because `_topBar`'s `GeometryChangedEvent` never fired (fixed in `176f9906c`).
   - Hidden pooled chips also kept stale `ItemId`s, and `ShowStockTooltip` reformatted strings on unrelated top-bar rebuilds (both fixed in `176f9906c`).
3. **Layout, steady-state cost & live updates**:
   - Verified `1280x720`, `1920x1080`, `2560x1080`, and `1024x768` at Interface scales `100%` and `162%` (largest) in both Remastered and Classic looks, with all 25 non-basic spheres held (EditMode) and devsave 109 (12 held kinds across all 4 groups, live): zero overlap with header, party pills, stats, Use Sphere panel, Inspector, dock, footer, or bottom toolbar (`ToolbarReserve()`, `e95be7280`).
   - Settled `RenderTopBar` allocates `0 B` both idle and while hovering a chip; live sphere consumption and live sphere gains invalidate `ComputeTopBarKey` and update chips immediately, and tooltip hides cleanly when a pooled slot shifts to another item.

## Fixes

- `69eafba6f` (`lane(sphere-stock): fix multilingual short tags across all 8 game languages`): intersect all ordinary activators in `FindCommonSphereAffix`, add multi-word prefix fallback in `StripCommonPrefix`, fold full-width ASCII in `ExtractKeyTag`, and restrict 4-char truncation to wide scripts (`>= U+1100`). Failing-before test: `SphereGridStockHandlesMultiWordPrefixFallbackFullWidthKeysAndAccentedLatin` (failed `Expected "esp", was "Oesp"` before; passed after; 0 duplicate tags across all 25×8 = 200 tags).
- `176f9906c` (`lane(sphere-stock): track hovered chip geometry and clear hidden pool slots`): register `GeometryChangedEvent` per `StockChip` root, clear `ItemId`/`FullName` on hidden pooled chips, and cache tooltip text/colour. Failing-before test: `StockTooltipFollowsHorizontallyShiftedChipHandlesLiveGainAndClearsHiddenPool` (failed `205.0 px` horizontal drift before; `< 2.0 px` after) plus 16-configuration `ExtraSphereStockLayoutMatrixBothLooksAllViewportsAndFooterToolbar`.

## Checks

- `tools/unity.sh check` at `176f9906c`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "SphereGrid|TriangleHeader"` at `176f9906c`: **87/87 passed** (0 failed).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Live `--selftest-sphere-grid=stock --devsave=109 --assume-focus` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-stock-review`, 0 log-scan exceptions; all 42 captured PNGs inspected):
  - `x-left`: `1280x720@100%`, `1280x720@162%`, `1920x1080@100%` — PASS (`extraChips=11 heldNonBasic=12 used=0x2055 count=1->0`).
  - `x-boss` (hidden Vulkan tmc): `1920x1080@162%`, `2560x1080@100%`, `2560x1080@162%`, `1024x768@100%`, `1024x768@162%`, and `1920x1080@100% --language=es` (`[esp 2 | téc 2 | bla 1 | neg 6 | nv1 12 | nv2 17 | nv3 17 | nv4 1 | VIT 1 | PM 2 | ret 5 | ami 1]`) — all PASS.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-stock-review tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS**, 3/3 exact map/update matches, mean RGB diff 6.895 median / 9.297 worst (within 12/255).
- Cleanup: `x-left` and `x-boss` cleaned (`clean --all`); `.build/player/`, `.scratch/xleft/`, `.scratch/sweep/`, and temp Unity logs/XML deleted. `.scratch/sphere-stock/` keeps only the lane's original files (`owner-red-boxes.png` untracked) plus `REVIEW.md` and `review-*.log` / `review-shots/`.

## Follow-ups

- None blocking. Optional polish: at `162%` scale when extra chips wrap onto two lines, hovering a row-1 extra chip anchors its tooltip just below that chip (temporarily covering a row-2 chip while hovered); anchoring below `#sphere-topbar` is an easy tweak if preferred.

## Owner check

- **Sphere Grid extra sphere stock** (B358 `sphere-stock`, reviewed `176f9906c`): open the Sphere Grid on a late-game save (e.g. devsave 109) at 16:9, 21:9, 1280×720 or 1024×768 (100% and 162% Interface scale, Remastered & Classic, any language) and verify all held non-basic spheres appear grouped right-aligned beside stats with zero overlap, full-name + count hover tooltips track chip reflows, and using a sphere updates/hides its chip live.
