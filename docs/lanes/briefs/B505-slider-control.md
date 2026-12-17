# B505 slider-control: one shared slider: click anywhere, a bigger knob, nicer look, type a value

Owner report, build 227, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-17b/reports/2026-12-17_1321_bvyt09/` (Settings › Audio, sliders): "The sliders we use in the UI are a bit hard to use
   sometimes (and a bit ugly, so fix that at the same time). The issue is that you need to click and drag on the
   slider-knob to move it. Ideally we could click anywhere on the slider to set it to that value, and the knob should
   be easier to grab. The slider bar should be 50% of the height of the slider knob. Both need improved styling. Also
   clicking the value for manual text input is useful. Ctrl+clicking a slider should also let you do manual text input
   (like imgui)."

## What is known

- Slider rows: `Runtime/UI/PcMenuAudioRow.cs`, `PcMenuScaleRow.cs` (UI scale: log positions, snaps to stops, applies
  only when the drag ends because a new size relayouts the whole panel: keep that), `PcMenuSubtitleScaleRow.cs`. Grep
  for any other `Slider`/`SliderInt` in Runtime/UI and the Lua mod UI (`ffxu.ui` settings sliders, if any).
- Menus are ours (UI Toolkit, USS); look across Settings pages; keys/pad: Left/Right step, wheel steps.

## Do

1. One shared slider control used by every slider (fix the class): click anywhere on the track sets the value there and
   starts a drag; the knob is bigger (hit area at least the row's height); the track is 50% of the knob's height;
   styling in line with the menus (filled part in the accent colour, hover/focus/drag states, focus ring for keys/pad).
2. Value entry: click the value, or Ctrl+click the slider, opens a small text field in place; Enter applies (clamped,
   snapped to the row's stops), Esc cancels; pad/keys still step. Rows with their own apply rule (UI scale applies
   on release/Enter only) keep it.
3. Every existing slider moves onto the control with no change of meaning (ranges, steps, log scale, reset buttons).
4. Tests that fail first (EditMode): value from a click position (linear and log), clamp/snap of typed text, Esc
   cancel, Ctrl+click opens entry, keys still step; the UI scale row applies once per release.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PcMenu|Options|Settings|UserSettings|InterfaceScale|GameUi|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (+ classes you add) and `python3 -I tools/check-test-filter.py` on it.
- A live self-test on x-boss (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/slider-control`, developer saves only) that clicks
  the middle of the Audio Music track and types a value, with PASS lines; pictures of Settings › Audio and › Interface
  at 1280×720 and 2974×1338 for the lead to look at (you don't read images).

Runner: DeepSeek-Flash (trial); Opus-medium review; the lead checks the pictures.
