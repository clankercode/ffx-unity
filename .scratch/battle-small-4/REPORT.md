ready d6b9fa41b

# B441 battle-small-4: report

## What changed

- **Target rows** (`BattleMenuView.cs`, `MenuList.cs`, `ffxu-battle.uss`): a long name takes the HP line under it,
  never an ellipsis; a name too long for the row shrinks or wraps to two lines; chips take one line then.
- **Row rule** (`TargetStatusStrip.UpdateRowLimit`): reads the name, HP line and strip as laid out (nothing measured)
  and is re-asked from `GeometryChangedEvent`s. Asking once a game update (new texts not laid out yet:
  `MeasureTextSize` gives NaN, 0 or another text's width) failed 1 of 5 live runs.
- **KO framing** (`KoFraming.cs`): the margin was 8 % of the frame, more world units the farther the camera; now an
  eighth of the lying body's size.
- **Tests**: new `BattleMenuTargetNameTests` (every fiend and party name, 8 languages, 16:9 and 4:3, UI 85/100/150 %)
  and `KoFramingMarginTests`. Docs: `UI/README.md`, `docs/dev-tools.md`.

## Checks (committed code)

- `nice -n 15 tools/unity.sh check`: `FFXU compile ok`, exit 0.
- `nice -n 15 tools/unity.sh test EditMode "<lane filter>"`: 44 tests, 43 passed, 0 failed, 1 skipped. Filter:
  `BattleMenuTargetNameTests|KoFramingMarginTests|BattleMenuListFitTests|KoFramingFitTests|KoBody|BattleStatusChip`.
- The brief's filter: 118 tests, 117 passed, 0 failed, 1 skipped.
- The skip: `EveryPartyModelKeepsABodyOnEachLimbWithClothWeightless` (needs `FFXU_HD_CENSUS_DIR`).
- Fail first: `before.xml` 8 tests, 1 passed, 7 failed; `failfirst-update.xml`:
  `ARowIsLaidOutRightInTheUpdateItsNameAndHpChange` failed with the old rule.
- Not run: the full EditMode suite, native tests, a live 4:3 or UI 100 % run.

## Live (x-left, `tools/xleft.sh run --`, developer saves only)

Census arguments: `--devsave=58 --battle=8,0,0 --party=06010500020304ff --ui-scale=85 --selftest-ragdolls
--ragdoll-census --ragdoll-shove=1.5`. Target rows arguments: `--devsave=82 --mods --selftest-battle-ui-small`.
All with `--language=en --assume-focus`.

- ko-before, build 213's player: PASS, 16 checks; battler 5 steps back 59.3.
- ko-after, this lane's player: PASS, 16; back 10.7; every body whole, clear of the HUD.
- ko-off (`--ko-framing=off`): PASS, 13.
- tn85, tn150, `--ui-scale=85` and `150`: PASS; rows right after 8 frames.

Logs: `.scratch/xleft/<stamp>.log`; x-left cleaned.

## Pictures (not looked at; the lead checks)

`.scratch/battle-small-4/pictures/`: `target-names.png` (Target list, UI 85 % and 150 %), `ko-framing.png` (battlers 1,
5, 6: before, after, off), `ko-b5.png`. Stills: `.scratch/xleft/<run>/`.

## Follow-ups

- Standing fighters get no margin of their own (a step back drops nothing that is in shot).
- Three Japanese names show at 18-20 px.
- A row may show its old chips for one frame if the panel skips a layout.
- Left in `.scratch/`: `battle-small-4/` (report, prompt, scripts, cited logs and XMLs, `pictures/`; 7.5 MB);
  `xleft/` (six logs, eleven stills; 33 MB).
