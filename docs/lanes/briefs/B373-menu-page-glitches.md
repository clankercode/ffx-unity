# B373 menu-page-glitches: status next-page flash, aeon page stray inputs

Two owner reports, 2026-12-14 22:49 and 22:51, build 179, Remastered, Airship bridge (`hiku19`), in the Triangle
(game) menu. Read only the text and screenshots: `/data/projects/ffx-unity/.scratch/owner-2026-12-15/reports/`
`2026-12-14_2249_hiku19/` and `2026-12-14_2251_hiku19/` (`report.md`, `screenshot.png`, `snapshot.txt`). Never load
or copy a report's saves.

1. **2249:** "going 'next page' on this status page (for a character, abilities) will flash up a bigger window/box
   for a frame which is annoying ... next page works fine, just has this 1 frame glitch."
2. **2251:** "switching from abilities to attributes and back again (repeatedly) on the aeon screen here can cause
   like weird inputs. sometimes going back to main triangle menu, once i got an error that i didn't have enough items
   (presumably it tried to level up HP or something)."

## What is known

- FFXU's own Triangle menu pages: B150-B153, B162 status-page (`Runtime/UI/`, `FieldMenu*`, `StatusPage*`,
  `AeonPage*`, B211 aeon-pages). A one-frame bigger box usually means the panel is laid out once at its default
  size before its content size is applied (fix: size before first show, or hide until laid out).
- Stray inputs on a tab switch usually mean the key/pad press that switched the tab is also read by the page that
  just opened (or by the game's menu underneath) in the same frame: the confirm that toggles tabs reaching
  "raise HP" with too few items, or a back press leaking to the main menu. The class is "an input consumed by one
  page is delivered again to the next page or the game".

## Do

1. Reproduce both from a developer save on the airship (or any save with aeons), at ×1 and ×3. For 2249, record the
   panel rect per frame across Next page and show the frame with the bigger box; for 2251, log every input the page
   and the game receive across 20 fast tab switches.
2. Fix the class: (a) no FFXU page shows a frame at a size other than its laid-out size (check every Triangle-menu
   page with paging, not only status); (b) an input that switches a tab or page is consumed for that frame for every
   other FFXU page and is never passed to the game's menu. Census both over every Triangle-menu page.
3. Tests that fail first: panel size on the first shown frame after Next page; a tab-switch press is not seen by the
   new page or the game in the same frame.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "FieldMenu|StatusPage|AeonPage|Input"` (adjust).
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-page-glitches`, developer saves only: frame pictures
  before/after; look at them yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-page-glitches tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- New menu features; the game's own menu art.
