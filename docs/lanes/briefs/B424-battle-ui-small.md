# B424 battle-ui-small: item counts never cut, status chips use two rows, Scan quotes, Sphere Grid magic panel title, mod version tags

Owner reports, builds 198 and 200, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16a/reports/2026-12-16_0012_nagi00_a/` (Calm Lands, `nagi00`, battle): "Chocobo Feather here doesn't show the amount!
   That is bad, we should *always* show the amount. Insofar as truncating/eliding names that are too long, squish
   the text horzontally and/or use a smaller font before any truncation. It'd even be preferable to have a smaller
   font over 2 lines before truncating/eliding."
2. `.scratch/owner-2026-12-16a/reports/2026-12-16_0015_nagi00_a/` (same, target list with Pro Shl Ref Hst +1): "we should not show +1 in the
   status chips for characters in this case (there is plenty of room). But, we should also avoid ever doing it if we
   can. We should show 2 saturated rows before showing "+X" for hidden statuses. And hovering the +X chip with the
   mouse should show a tooltip with all of them. The tooltip should have it's bottom left corner where the mouse is,
   so a mouse cursor overlaps ~0% of the tooltip. There should be similar tooltips for any other status chip that is
   listed, that shows the full status name."
3. `.scratch/owner-2026-12-16a/reports/2026-12-16_0018_nagi00_a/` (same, Scan of Rikku): "re: the quotes around "Yunie" here in the scan. the left
   " is curved as closing quotes rather than open quotes."
4. `.scratch/owner-2026-12-16a/reports/2026-12-16_0149_bsil01/` (Besaid, `bsil01`, build 200): "uhh the thing in top right (cycling via 'v' in sphere
   grid) shows white magic heading but lists black magic." (Screenshot: "WHITE MAGIC" over Fire, Thunder, Water,
   Blizzard, -ra, -ga, Bio, Demi, Death, Drain.)
5. `.scratch/owner-2026-12-16a/reports/2026-12-16_0125_lchb08/` (Luca, `lchb08`, build 200, Esc › Mods): "the version tags for many of these plugins are not
   properly placed". The screenshot shows the 1.0.0 chip beside the name on one-line rows but dropped under the
   name (over the description) on rows with a description.

## What is known

- 1: the item list (`Runtime/UI/BattleMenuView.cs`) cuts the name with "…" and the count with it at 2 columns.
- 2: target rows' chips (Pro Shl Ref Hst +1) in the battle target list; B375 overhead-badges, B387 doom chip.
- 3: B16b message-fixes picked opening quotes by context in game text; Scan's description is drawn by the Scan card
  (B387 added its X), which may take raw text without that rule, or the rule fails on `"Yunie"` after a space.
- 4: `Runtime/UI/SphereGridView.cs` ~3223: `Panel == 4` → "BLACK MAGIC", `Panel == 5` → "WHITE MAGIC"; the list
  shown and the title disagree (swapped mapping, or the list read from the other panel). Check every panel title.
- 5: `Runtime/UI/ModsPage.cs` (B357, B395).

## Do

Fix each as a class: every battle list keeps counts whole (shrink/squeeze names before "…"), every chip row wraps to
two rows before "+N", "+N" and every chip get a tooltip (full status names; bottom-left corner at the mouse), every FFXU text path gets the game's quote rule, every Sphere
Grid panel's title matches its list, version chips sit on the name line on all mod rows. Tests that fail first for
each.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleMenu|Chip|Scan|Quote|SphereGrid|ModsPage|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-ui-small`, developer saves only: a picture of each at
  16:9 85% and 150%.

Runner: agy Neon (pictures).
