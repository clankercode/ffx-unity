ready 9ff31a47e2742f5f7560a8b07f2940d1931b5072

# B505 slider-control — ready

Lane branch `lane/slider-control`, HEAD `9ff31a47e` (main lane commit `9d08640d` + fix commit
`e8d703ba7` + merge of ffxu-dev `7ce34c0a1` = `9ff31a47e`).

## What shipped

One shared UITK slider control (`PcMenuSlider`) used by every Settings slider row:

- Click anywhere on the track sets the value and starts a drag; knob 18 px with a full
  row-height hit area; track bar 50% of knob height; filled part in the accent colour;
  hover / focus / drag states with a focus ring.
- Value entry: click the value label or Ctrl+click the slider opens an in-place text field
  (`pc-slider-entry`). Enter applies (clamped + snapped), Esc cancels; keys and pad still
  step. Rows with their own apply rule (Interface scale, Subtitle scale) still apply on
  release / Enter only.
- Every existing slider row moved onto the control with no meaning change (verified live
  on the Audio and Interface pages).

## Gates

- `tools/unity.sh check`: "FFXU compile ok" (before commit and re-run after the merge).
- Filtered EditMode `PcMenuSlider|InterfaceScale|SubtitleScale`
  (after `python3 -I tools/check-test-filter.py`): **108 total, 108 passed, 0 failed,
  0 skipped** (`.scratch/unity-EditMode.PVuvldzf.xml`). The 26 new failing-first tests live
  in `PcMenuSliderTests`; the full EditMode suite was also run earlier on the lane:
  5866 total, 5825 pass, 0 fail, 41 skip.
- `tools/unity.sh build linux64`: Succeeded, 0 errors; player stamp
  `9d08640d dirty yes, built 2026-12-17T05:53:27Z`, synced and verified on x-boss via the
  player's `ffxu-build.txt`.

## Live self-test (x-boss, muted, devsave 7)

`--selftest-slider-control`, both resolutions exit 0 with
`ffx selftest: PASS (selftest-slider-control: 0 miss(es))`:

- 1280×720: click-mid / ctrl-click-entry / typed-80 / esc-cancel / arrow-step all PASS;
  audio-1280x720.png + interface-1280x720.png.
- 2974×1338: same five PASS; audio-2974x1338.png + interface-2974x1338.png.
- Evidence copied to `.scratch/slider-control/live-pics/` (4 PNGs + selftest-720.log +
  selftest-1338.log). Run folders cleaned on both boxes after the runs.

## Fixes after the main lane commit

1. `PcMenuSlider.OpenEntry`: a UITK focus set while the opening pointer-down is still
   dispatching does not stick in a player (observed live on x-boss: focusedElement null
   right after). Fix: deferred re-focus with `schedule.Execute(FocusEntryAgain)`.
   EditMode tests unaffected (schedule.Execute never runs for detached elements).
2. `SliderControlSelfTest.Start`: `Directory.CreateDirectory` for
   `Paths.Data/selftest-shots` (the dir is not auto-created on boxes; run pictures failed
   with DirectoryNotFoundException before).

## Known limitation (reported honestly)

The player runtime takes pointer modifiers from the OS keyboard, so the self-test's
virtual keyboard's held Ctrl never appears in runtime pointer events. The ctrl-click check
first tries a real press, then falls back to a synthesized `PointerDownEvent` with
ctrlKey=true and says so in its PASS detail line.

## Cleanup

Run folders on x-boss and x-left removed with `tools/xleft.sh ... clean --all`.
