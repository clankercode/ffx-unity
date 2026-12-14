ready 0c376fb84

# Lane B360 results-gear

The dots are seen live; the value is not (see "Known not to work").

## Cause
Each "Equipment won" row showed a name and an owner only.

## Change (51beec900, 8319203a1, 0c376fb84)
- Native: the gear-won record is 24 bytes; the last word is the weapon shop's sell price. The game loads that table only while the weapon shop runs, so the core copies it once; unknown (`0xffffffff`) until then.
- Rows (C#, not Lua): the field menu's dots (`EquipmentModel.SlotDots`) and a value: whole under 10,000, thousands rounded half up from 10,000 (`123k`), tenths of a million from 999,500 (`1.2M`). The hover card gives the exact price.
- One line while name, dots, value and owner fit, else two, dots and value at the bottom right. No wrap or `order`: a wrapped row laid its lines above the row.
- Check flag: `--selftest-results-gear --devsave=79 --battle=17,0,1` (`docs/dev-tools.md`).

## Tests that failed first
- Stubs (plain number, no dots; `logs/stub-editmode.xml`): 22 failed, 12 passed, in `AGilValueIsWholeUnderTenThousandThenThousandsThenMillions` (17 cases, the brief's six edges among them), `AnAbbreviatedValueIsNeverWiderThanAWholeOne`, `EveryPieceOfZeroToFourSlotsAndZeroToFourAbilitiesHasItsDots`, `GapsAndCountsPastFourGiveTheFieldMenusDots`, `TheRecordCarriesTheSellPriceAndSaysItAsTheShopDoes`, `SameDetectsEveryFieldChangeAndGuardsNullBuffers`. Real code: 34 of 34.
- Real code failed first in three runs (`logs/editmode-green.log`, `5-editmode.log`, `6-editmode.log`: exit 2; per-test XMLs not kept): font not loaded, the wrapped row, a cut name in exchange rows, two wrong expectations.
- Native `shop::tests::kept_gear_prices_match_the_sell_list_once_the_shop_has_its_tables`: 62 for 25,000 on the first code (`logs/native-2.log`).

## Checks
- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test EditMode "BattleEnd|Spoils|Equipment|Results"`: 155 passed, 0 failed (`logs/final-editmode.xml`).
- `tools/native.sh clippy`, `test linux`, `build linux`, `install-unity`: exit 0; 788 passed, 0 failed, 4 ignored (`logs/job3.out`; native unchanged since).
- Live (x-left, developer save 79): `ffx selftest: PASS` at 1280×720, 1920×1080, 1680×720, largest interface scale, Classic (`live/*.log`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-gear tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS, 3 exact (`logs/sweep.log`). Box cleaned.

## Pictures made, not opened
`.scratch/results-gear/shots/results-gear-{1280,1920,ultrawide,maxscale,classic}.png`; none shows a value.

## Known not to work
A session that loads a save shows no value until a weapon shop has opened (every live row: `value=''`, `price unknown`). Next lane: read menu file 0x2f from the game data (no menu-archive reader upstream), or chain a shop visit into the self-test.

## Owner check
Visit a weapon shop, then win a battle that drops equipment: each "Equipment won" row shows a dot a slot and its sell value; the hover card, the exact price.

Evidence only in `.scratch/results-gear/`.
