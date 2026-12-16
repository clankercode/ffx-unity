ready caaf7419a

# B403 game-text-key-icons: report

`lane/game-text-key-icons` on c7353f496; nothing pushed or landed; no mod API taken.

**Not done:** plain-label texts (battle, kernel help) still show `[X]`; B465.

## Commits
- **b44d13b0e**: a button code in a message window's text is a glyph run (`KeyRunText`): the device's label, the look's key colour, a badge, on the baseline at every interface scale. Messages, choices, tutorials and blitzball help share one decode (`MessageView.Rich`); one key with its words keeps lane B361's key block. Also fixes a snapped subtitle's alternation and pitched last badges past their plate.
- **bf8224518**: self-test styles `--prompt-bare`, `--prompt-pitched`, read as flags.
- **635e35eca**: `tools/button-codes.py`: 2622 `{0b:c}` codes, 18 arguments, 8 languages, none unknown.
- **caaf7419a**: test for the two late texts.

## Late owner reports
Both are event messages with code `0x31` (`bvyt1100` #13; `bltz0200` #44, #99, #100): in the census. Builds 202 and 209 drew the grey `<mark>` box, the base's only key box (`MessageView.Rich`). Now `bvyt11`'s hint is a key block (badge round the C, no colon); `bltz02`'s help, a description, gets a glyph run and badge on its last line.

## Tests and checks
`KeyRunTextTests`, 19 cases: each button code gives a glyph run; the baseline offset stays within 1 px at 85, 100, 125 and 150 %, three font sizes, pitched too; the owner's texts each give a badge. Fail-first: plate rule only (diag28); the last by reading the base. `tools/unity.sh check` OK; filtered EditMode 256: 255 passed, 0 failed, 1 skipped (the known `TextEditorTests.NativeSceneLine…`); build and x-left sync OK.

## Live
x-left, 1080p, build of 558a7f659 (later commits: tests only), button-prompt window at the title, no save opened: 55 runs, 165 stills, all PASS (`.scratch/game-text-key-icons/stills/<run>-{keyboard,xbox,playstation}.png`). Pixels only: I cannot see pictures.
- `zkrn03-*`, `nagi05-*`, `dive-*`, `manual-*` (warp list, two-column list, choice, tutorial): 3, 5, 1, 4 badges.
- `pitch*`, `ppitch*` (the game's pitch, 85 to 150 %): 41.5 px badge pitch, the last 2 px above the plate's border.
- `bvyt11-*`: one badge round the key (31×29 px at 85 %), words beside it.
- `bltz02-*`: one badge (27×21 px at 75 %), ink 2 px inside, bottom on the words' baseline; pitched: 4 px of plate under it.

## Follow-ups
- The plain-label texts above.
- `<pos>` and `<line-height>` take screen pixels (`Markup.Points`, lane B167); a pitched body keeps its own 4 pt padding; the subtitle hold changes shared code (`MessageView.Place`).
