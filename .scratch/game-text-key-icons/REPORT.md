ready 635e35eca

# B403 game-text-key-icons: report

`lane/game-text-key-icons` on c7353f496; nothing pushed or landed; no mod API taken.

**Not done:** battle help, kernel help and other game text drawn in plain labels still show `[X]`. They never drew a key icon and are not message windows.

## Commits
- **b44d13b0e**: a button code in a message window's text is a glyph run in the line (`KeyRunText`): `ButtonGlyphs`' label for the device, in the look's key colour, a badge behind it, on the baseline at every interface scale. Messages, choices, tutorials and blitzball lists share one decode in `MessageView`, so all get it; one key on a line keeps lane B361's key block. It also fixes a snapped subtitle's endless alternation and a pitched window's last badges standing past its plate.
- **bf8224518**: self-test styles `--prompt-bare` and `--prompt-pitched`, read as flags.
- **635e35eca**: `tools/button-codes.py`: 2622 `{0b:c}` codes, 18 arguments, 8 languages, none unknown; `--check` fails on a new one.

## Tests and checks
`KeyRunTextTests`, 18 cases: each button code gives a glyph run; the baseline offset stays within 1 px at 85, 100, 125 and 150 %, at three font sizes and in a pitched window. Fail-first evidence is kept for the plate rule only (diag28: 3 of 3 fail with the fix off). `tools/unity.sh check` OK; filtered EditMode 255 total, 254 passed, 0 failed, 1 skipped (the known `TextEditorTests.NativeSceneLineSavesSearchesAndRevertsWhenTheGameIsPresent`; the XML's root says `Failed(Child)` with failed = 0); build and x-left sync OK.

## Live
x-left, 1080p, final build, the button-prompt check's own window at the title: no save opened. 42 runs, 126 stills, all PASS, in `.scratch/game-text-key-icons/stills/` as `<run>-{keyboard,xbox,playstation}.png` (`summary.txt`: log lines). Measured pixels only: I cannot see pictures.
- `zkrn03-{rem,classic}-{85,100,125}`: the owner's warp list, 3 keys, 3 badges.
- `nagi05-rem-{85,100,125}`, `nagi05-classic-100`, `nagi05-{rem,classic}-100-bare`: the owner's two-column list, 5 keys, 5 badges.
- `dive-{rem,classic}-{85,100,125}`, each also `-bare`: a choice with one key, 1 badge.
- `manual-{rem-100,rem-100-bare,classic-100}`: a tutorial line, 4 keys, 4 badges.
- `pitch*`, `ppitch*`: key lines at the game's pitch, 85 to 150 %: badges keep the 41.5 px pitch; the last ends 2 px above the plate's border.

## Follow-ups
- The plain-label texts above.
- `<pos>` and `<line-height>` take screen pixels (`Markup.Points`, lane B167).
- A pitched body holds its own 4 pt padding, so its last line ends ~4.5 pt past it.
- The subtitle hold changes shared code (`MessageView.Place`), snapped subtitles only.
