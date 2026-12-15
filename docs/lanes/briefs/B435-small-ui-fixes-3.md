# B435 small-ui-fixes-3: mod menu mouse back, Theater movie skip, the Victorious armour row, Shoopuf map labels, Magus Sisters preview

Owner reports, build 201, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-16b/reports/2026-12-16_0308_hiku19/` (Esc › Mods › Blitz Scorers Editor): "These menus
   need a way to navigate back with the mouse (and ultimately resume the game)".
2. `.scratch/owner-2026-12-16b/reports/2026-12-16_0316_lchb12/` (Luca Theater, a movie from the sphere viewer):
   "skip FMV doesn't work when watching an FMV via movie sphere viewer in luca".
3. `.scratch/owner-2026-12-16b/reports/2026-12-16_0317_lchb12/`: "oh though for these, B will cancel the playback,
   so maybe we say that instead (like we do for the intro cutscene)".
4. `.scratch/owner-2026-12-16b/reports/2026-12-16_0416_hiku05/` (Triangle › Equipment, Rikku): "the formatting on
   \"Victorious\" armour (bottom left of equipment window) is off/broken." The screenshot shows the ARMOUR card with
   one ability per line, wide gaps between them, and the third line (Iceproof) cut off by the card's bottom edge.
5. `.scratch/owner-2026-12-16b/reports/2026-12-16_0350_genk10/` (Riding the Shoopuf, map 291 `genk10`, ×1): "map
   is not aligned to screen properly or at least the subtitles/names aren't aligned to the map." The screenshot shows
   place names ("Luca", "Kilika Port", "Besaid", "Moonflow - North Bank") drawn away from their dots on the map art.
6. `.scratch/owner-2026-12-16b/reports/2026-12-16_0434_hiku15/` (battle, Yuna's Summon list on Magus Sisters):
   "Magus Sisters aeon avatar shows only 1 sister, not all 3."

## What is known

- 1: `Runtime/UI/ModsPage.cs`, `PcMenuModCard.cs`, `PauseView.cs`; mouse back already works in FFXU menus (23e6776);
  the mod pages need a visible Back button (and Resume) like the other Esc pages, and mouse button 4.
- 2-3: `Runtime/UI/SkipFmvButton.cs`, `Media/MovieView.cs`, `UI/IntroSkipHint.cs` (the intro's "B cancels" hint). The
  Theater plays movies through the game's own viewer, where the game's B cancel is the way out.
- 4: `Runtime/UI/FieldMenu/EquipmentPage.cs` (B80, B410 gear cards): ability lines are spaced as if each were a block;
  the class is "a gear card with 3-4 abilities". Fix for every gear card, weapon and armour, at all UI sizes.
- 5: genk10's map is a 2D overlay with names drawn by FFXU (Ui2d/MapLayers, `Runtime/MapLayers.cs`) or the game's text
  layer; find which and why names and art disagree (aspect, scale, the 2D room fill from B51/B11).
- 6: `Runtime/UI/Battle/AeonPreviewPane.cs`, `AeonPreviewModel.cs`: the preview loads one model; Magus Sisters is three.

## Do

Each item: tests that fail first where it is logic; a picture before and after where it is drawing. 1: Back and Resume
on every mod page, by mouse, keys and pad. 2-3: in the Theater, either make Skip FMV work or hide it and show "B
cancels" as the intro does; say which and why. 4-6 as above; fix the class each time.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ModsPage|PcMenu|SkipFmv|IntroSkipHint|Movie|EquipmentPage|Gear|MapLayers|AeonPreview|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-ui-fixes-3`, developer saves only, both looks: the mod page
  Back, a Theater movie (if a developer save reaches Luca's Theater; else say so), the Equipment card at 85/100/150%,
  the Shoopuf map at 16:9 and 21:9, the Magus Sisters preview.

Runner: Opus medium or glm54 (glm54 cannot read pictures: then the lead checks them).
