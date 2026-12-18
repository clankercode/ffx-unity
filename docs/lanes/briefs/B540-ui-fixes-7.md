# B540 ui-fixes-7: real sliders, and the sphere grid's two bottom-left panels never overlap

Owner reports, build 243, Remastered, airship bridge (`hiku19`). Read only their text, screenshots, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-18f/reports/2026-12-18_1057_hiku19/` (Settings › Audio): "how did you fix the sliders
   without fixing the sliders? have you ever seen a slider that looks like this? no. because it's wrong."
   The shot: each slider's handle is a hollow ring sitting above the track, not centred on it; the track is a thin
   line; the filled part and the handle don't meet.
2. `..._1027_hiku19/` (Sphere Grid): "in bottom left, the grid stats window thing and node info window thing overlap
   slightly for some heights of the node info."

## What is known

- Sliders: `Runtime/UI/Resources/ffxu.uss` and `pc-menu.uss` (B526 added wheel handling only). The dragger is offset.
- Sphere grid: `Runtime/UI/SphereGridView.cs` (Grid Stats [T] panel above the node info panel, B515).

## Do

1. Sliders: one slider style for every FFXU slider (Settings, mod settings, any other): handle centred on the track,
   filled part ending at the handle centre, track thick enough to read, hover/focus/drag states. Census every slider
   in the UI and fix the class. A before/after sheet of every slider page.
2. Sphere grid: lay the two panels out from their measured heights so they never overlap for any node info height
   (test with the tallest node text in each language) and at 16:9, 21:9 and 4:3.
3. Tests: slider handle centre within 1 px of the track centre (layout test), panels' rects disjoint for the census.

## Checks

- `tools/unity.sh check`; check-test-filter, EditMode with `Slider|Settings|OptionsPanel|SphereGrid|UiOrderTests|AllocationWindowsRuleTests`.
- Live stills on x-boss hidden or x-left, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-fixes-7`, both looks.
