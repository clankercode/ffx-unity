# B471 pause-map-white: the pause menu's map preview sometimes shows a white box

Owner reports, build 212, Remastered. Read only their text, screenshots and `snapshot.txt`; never load or copy a
report's saves.

1. `.scratch/owner-2026-12-16h/reports/2026-12-16_1628_mihn02_2/` (Highroad agency front, map 334, during a cutscene): "sometimes, returning to this
   menu page will give us a white box instead of the minimap." The screenshot shows the Esc menu's left panel with a
   plain white rectangle where the map should be.
2. `.scratch/owner-2026-12-16h/reports/2026-12-16_1629_mihn02/`: "but just unpausing and reopening the menu will load the minimap correctly."

## What is known

- The Esc menu's left panel (B453 esc-menu-shell, B111 pause-info): `Runtime/UI/PauseView.cs`, `PauseInfoView`,
  `Runtime/UI/Ui.cs`. The preview is the room map/minimap render (B12 map, B96, B466). A white box is usually an
  Image whose texture is null or a RenderTexture that was released/lost (`IsCreated()` false) while still assigned.
- Seen when coming back to the page (from a sub-page), during a cutscene.

## Do

1. Reproduce: open Esc during a cutscene, go into a sub-page (Saves, Settings) and back, several times; also across a
   room change and a look switch.
2. Fix the class: every UI image fed by a RenderTexture checks `IsCreated()`/null before drawing and re-renders or hides
   (never shows white). Find every such image (map preview, portraits, party models) and route them through one helper.
3. A test that fails first: release the preview's texture, return to the page, assert it re-renders (or is hidden).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Pause|EscMenu|Map|Minimap|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|SafeScroll"`.
- One live picture, developer saves only, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/pause-map-white`: the page after
  returning from a sub-page during a cutscene.
