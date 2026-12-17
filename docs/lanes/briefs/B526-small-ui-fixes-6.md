# B526 small-ui-fixes-6: lightning window place, audio sliders, results columns, desert autosave cactuar

Owner reports, build 231, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17e/reports/2026-12-17_1943_kami00/` (Thunder Plains South, a lightning strike): "during a lightning strike, the window
   showing bolt stats moves to top left (maybe because the minimap disappears?). The minimap should not disappear, and
   the lightning doges window shouldn't move to the top left like that."
   `.scratch/owner-2026-12-17e/reports/2026-12-17_1954_kami00/`: "lightning doges window in top left (should not be). maybe once it has found the
   minimap it can just remember it's position". Screenshot: the window at top left, no minimap.
2. `.scratch/owner-2026-12-17e/reports/2026-12-17_2252_nagi05/` (Settings › Audio): "scrolling over these sliders shouldn't work because when
   scrolling up the list of settings we'll screw up all the audio levels. also, the knobs on these sliders are ugly AF
   and need fixing."
3. `.scratch/owner-2026-12-17e/reports/2026-12-17_2024_bika02/` (Battle results): "the stolen box means the equipment won is too thin and we get stuff
   on multiple lines and truncated/elided ... 3 columns: 1. two rows (gil, item drops) 2. stolen items 3. equipment
   won ... try this layout when: we have stolen items + we have equipment drops." Screenshot: "Detect..." and "Kima..."
   cut off in Equipment won.
4. `.scratch/owner-2026-12-17e/reports/2026-12-17_2017_bika01/` (Sanubia Desert): "idea: when in sanubia desert, instead of a chocobo autosave
   animation, it can be a little cactaur instead! A little easter egg :)"

## What is known

- 1: mod `lightning-dodges` uses `anchor = "under_minimap"` (`Runtime/Modding/ModWindows.cs`, `ModUi.cs`): with
  no minimap it falls back to top left. The minimap hides during the strike event (the game takes control). Keep the
  minimap shown during field events where it was shown, or keep the last minimap place for `under_minimap`; fix it
  for every `under_minimap` window.
- 2: `UI/PcMenuSlider.cs` (`SliderControlSelfTest`). The wheel must scroll the list, never change a slider. Knobs:
  draw them to match the menu chrome (B350); show the lead before/after stills.
- 3: `UI/Resources/ffxu-battle-results.uss`, `UI/Battle/` (B360, B430, B504). Nothing may be elided: a census test
  over the longest item/gear/character names in each language.
- 4: autosave chocobo (B217); a cactuar sheet in the same style for `bika*` rooms. Draw our own art (no game assets
  copied into the repo); show the lead stills.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ModWindows|ModUi|Modding|PcMenu|Slider|BattleResults|Results|Autosave|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live stills per item, both looks, 16:9 and the owner's 2738×1338: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-ui-fixes-6`.
