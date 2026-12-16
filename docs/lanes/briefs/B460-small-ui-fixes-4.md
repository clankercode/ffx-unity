# B460 small-ui-fixes-4: steady fold marks in mod windows; Airship Destinations hides itself at 9/9

Owner reports, build 206, Remastered. Read only their text; never load or copy a report's saves. Text-only lane (no
pictures needed).

1. `.scratch/owner-2026-12-16f/reports/2026-12-16_1029_nagi00_a/` (Calm Lands, a battle): "\"Smarter Autobattle\" has
   the literal 'v' and '>' characters for when it's expanded or not. They are different widths so cause the text to
   move position. We should use a proper icon or unicode or whatever instead. Surely unity has a 'proper' way to do
   this for UI." (The rest of this report, the profile editor, is B464.)
2. `.scratch/owner-2026-12-16f/reports/2026-12-16_1018_hiku21/` (Airship bridge): "Airship Destinations plugin. When we
   are entering the airship menu, check if destinations unlocked is 9/9, if it is when we enter the menu, don't draw
   the window. We can have a plugin setting for this behavior (default on). So basically once you unlock all 9
   destinations, it will stop bothering you unless you want it back. If you are in the airship menu and you unlock some
   destinations to go from eg 8/9 -> 9/9, then the airship destinations window sticks around until you leave the
   airship menu, then next time you load it, it won't automatically become visible."

## What is known

- 1: `Runtime/Modding/ModWindows.cs:746` and `:979` build `"> "`/`"v "` + title. Every mod window and fold row uses
  it. `ModActionsSelfTest.cs:226` already looks for `▸`.
- 2: `StreamingAssets/mods/airship-helper/main.lua` (title `Airship Destinations (%d/%d)` at line 194, settings from
  line 296).

## Do

1. A fixed-width fold mark for every mod window title and fold row: a drawn chevron element (USS-rotated, or a small
   texture) in its own fixed-width box left of the text, so the text never moves when it folds. Not a font glyph
   whose width differs. A test that fails first: the text's x is the same folded and unfolded.
2. airship-helper: a setting "Hide when all destinations are found" (default on). On entering the airship menu with
   all found, the window is not shown; reaching all found while the menu is open keeps it until the menu closes. The
   window can still be opened by hand. Lua tests for the three cases.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ModWindows|ModdingFoldView|ModActions|AirshipHelper|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Never read images (glm). The lead looks at a picture at review.
