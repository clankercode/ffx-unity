ready 909073b74

## Built
- **Sliders** (`pc-menu.uss`, `PcMenuSlider.cs`): UI Toolkit's default flex axis is column, so `align-items: center` centred the handle sideways only. Track and handle now share the slider's centre line: an 18 px solid round handle on a 10 px bordered track, the fill ending at its centre, gold on hover, selected row and drag.
- **Sphere grid** (`SphereGridView.cs`): the HUD column's bottom reserve follows the measured node-info footer height and the dock's minimum height shrinks to match, so the stats panel stops 8 px above the footer.

## Census
Every value slider is the shared `PcMenuSlider`: Audio 6, Interface 2 (scale, subtitle size). Mod settings have none; scroll bars are Unity scrollers, untouched. A source-scan test fails if runtime code constructs `Slider`/`SliderInt`.

## Tests
- `PcMenuSliderLayoutTests` (new, 5 tests): handle centre within 1 px of the track centre, fill ends there, track at least 8 px, states differ, every slider on both pages at 1920×1080 and 1024×768, source scan.
- `SphereGridLabelLayoutTests` (+2 tests): panels disjoint in eight window/scale cases and for stand-in tall node text in all eight languages at four windows, collapsed and open.

## Commands and results
- `python3 -I tools/check-test-filter.py "Slider|Settings|OptionsPanel|SphereGrid|UiOrderTests|AllocationWindowsRuleTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard"`: ok.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "<same filter>"`: 443 total, 442 passed, 0 failed, 1 skipped (pre-existing `HairColdPrepTests` census skip), per the result XML.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-fixes-7 tools/xleft.sh --host x-boss run --headless --fresh --timeout 240 --size 1024x768 -- --selftest-sphere-grid=stats --devsave=7 --assume-focus --mute --language=<code> --sphere-shots=<dir>`: PASS in de, fr, it, es, kr, ch, jp; also PASS at 2560×1080, both looks; `--selftest-slider-control` PASS at 1920×1080; `--selftest-subtitle-scale` PASS. I read the stills: handle on the track, panels apart.

## Known
- Subtitle-size row: no before-still.
- My first diagnosis (hover tooltip) was wrong; the second panel is the node-info footer.
- Per-language EditMode text is stand-in text (tests never read the game's text files); live stills show the game's own text for the self-test's node only.
- Stills come from the player built before both ffxu-dev merges; neither brought in a file of this lane.
- Full EditMode suite not run: only the slider class, its stylesheet and the grid view changed. C# only, no Lua API change.

## Next lane
A taller footer shrinks the stats panel, which scrolls. The footer's fixed strings ("Unlocked by", hints) are still English-only, outside this brief. Stills and sheets are in `.scratch/ui-fixes-7/`.
