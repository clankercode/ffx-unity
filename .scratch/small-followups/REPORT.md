ready 9cf8d0642

# B285 small-followups

1. **Party picker HP bar uses B94 colours (`2398bf8fb`).** `PartyPickerView.Card.Bind` now classifies HP via `PartyBars.ClassifyHp` (delegating to `BattleHudView.ClassifyHp`, no copied thresholds), adds `PickerRow.Ko`, and applies `picker-hp-low` (`#ffb044`), `picker-hp-critical` (`#ff9052`), and `picker-hp-ko` (`#ff9d8a`) to both bar and HP value in Remastered and `.picker-classic` (`ffxu-party-picker.uss`). Added `--picker-hurt` to `PartyPickerSelfTest.cs` and `docs/dev-tools.md`.
   - *Test:* `PartyPickerTests.CardHpBarUsesB94ColoursAcrossAllBoundariesAndBothLooks` tests `0/0`, `0/100`, `24%`, `25%`, `49%`, `50%`, full, and KO-wins through `Card.Bind`, plus both looks' USS rules. Reverting `Card.Bind` fails (`49% (orange): bar low`).
   - *Pictures (`devsave=11`, x-boss headless, `picker-hurt.log`):* `shots/picker-hurt-{remastered,classic}.png` (inspected) — Yuna `259/475` green, Lulu `154/380` (40.5%) orange, Tidus `94/520` (18.1%) red-orange, Wakka `618/618` green, both looks, PASS.

2. **Command-line Choice rows grey centrally (`ef3f46c2f`).** `OptionsPanel.Choice(..., commandLine: true)` records `Row.CommandLine`, adds `pc-binding-fixed` centrally (preserving it across `Refresh`), and drops the 3 per-row adds (`Pause while minimized`, `Frame limit when unfocused`, `Sensor`).
   - *Test:* `ApShareTests.EveryCommandLineLockedRowOnGamePageCarriesFixedClass` and `GamePageHasApShareRowThatTogglesAndRespectsCommandLine` verify `AP share`, `Sensor`, and `Message skip` carry `pc-binding-fixed` when overridden. Dropping `|| commandLine` fails both tests.
   - *Picture (`devsave=7`, `--ap-share=on`, x-boss headless, `settings-ap-share.log`):* `shots/settings-game-ap-share.png` (inspected) — `AP share (command line) ‹ On ›` greyed above unpinned `Sensor`.

3. **`Interop/README.md` symbol count (`a6e63b05d`).** Replaced stale `230` at line 131 with `nm -D --defined-only unity/FFXUnity/Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so | awk '$3 ~ /^ffxu_/'` (pipe to `wc -l`; 253 today).

## Checks & cleanup
- Merged `ffxu-dev` (`58f4dc245`) at `9cf8d0642`.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "PartyPicker|HpColour|BattleHud|OptionsPanel|ApShare|Sensor"`: **61/61 passed** (extended filter **125/125 passed**; mutation **3/3 failed**).
- `tools/unity.sh build linux64`: Succeeded (0 errors).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-followups tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact matches, mean RGB `9.256 / 6.897 / 6.681` (median `6.897`, worst `9.256`).
- Privacy clean (`tools/check-privacy.py`). Lua-first: stayed in C#/USS/docs (3D picker UI Toolkit, OptionsPanel, README).
- Cleaned `x-left` and `x-boss` (`clean --all`); deleted temporary player/logs. Left in `.scratch/small-followups/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, `REVIEW.md` (B257), cited logs (`picker-hurt.log`, `settings-ap-share.log`), and cited shots (`shots/picker-hurt-{remastered,classic}.png`, `shots/settings-game-ap-share.png`).

## Owner-check
- Open Triangle › Status (or Items › Use) with one member below 50% HP and one at/below 25% HP in both Remastered and Classic looks: confirm the below-50% bar and number are orange, the ≤25% bar and number are deeper red-orange, and full/≥50% stay green/white.
- Launch with `--ap-share=on` and open Esc › Settings › Game: confirm the `AP share (command line)` row is greyed like `Sensor` under `--always-sensor` and cannot overwrite your saved setting.
