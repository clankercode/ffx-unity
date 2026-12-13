ready d06e749cb
# B274 speaker-names: report

## Cause
Lane B250's `MessageView.SubtitleParts` split a subtitle's first line off as the speaker only when that line equalled a
saved party member's name (`snap.Save.Members`). Every speaker outside the saved party failed that test (the owner's
two reports at mcfr01 and stbv01, plus anyone the save had not yet met), so their name stayed inline with the line.

## The game's own source
The game marks a speaker with a first line made only of name macros, followed by a line break and the spoken text:
- `13 3x`: a party name (the save's names, `g_SaveChrNames` 0x01132ddc, 0x14 bytes each, 18 slots);
- `19 xx` / `1a xx`: entries of `g_MacroDic` (0x01869eb0) sections 6 and 7. These are the per-language name
  dictionaries loaded from `macrodic.dcp`. Section pointer at `table-0x4c+sec*4`; entries are u16 offsets, 4 bytes apart.
- Two names can be joined by a separator of at most 3 characters (for example "A & B").
- A few lines write the name in plain characters. These count only when they equal a section 6/7 entry or a party name,
  which the core reads from game memory at run time.
No names are hard-coded. Every language uses the dictionary that the game loaded for it.

## Change
- Native (`message_text.rs`): `speaker_line()` applies the rule above to the raw message, and `resolve()` appends the
  mark `{08:53}` (bytes 08 53) to the end of the expanded first line, for window slots < 16 only. Code 08 draws nothing
  and is unused in the shipped tables.
- C# (`MessageView.cs`): `HasSpeakerMark` checks that the mark sits before the first line break.
  `SubtitleParts(..., marked)` splits a marked line whoever it names and needs no save. Unmarked lines keep B250's
  party-name rule. Legacy style (3) never splits. `Render`, `DrawTestLine` and `Window.GetSubtitleParts` pass the mark.
- Docs: a B274 paragraph in `docs/dev-tools.md`.
- Commits: 22ea40494 (code + tests), d06e749cb (docs).

## Census (`.scratch/speaker-names/census.{txt,json}`, `tools/census.py` mirrors the native rule)
All event and battle message tables, every language. "Before" counts first lines that B250 split; "after" counts the
lines the new rule splits.

| lang | messages | before | after (macro + plain) | new names |
|---|---|---|---|---|
| en | 20244 | 4976 | 7311 (7036 + 275) | 43 |
| jp | 20400 | 5319 | 7574 (7308 + 266) | 42 |
| fr | 20702 | 5627 | 7863 (7594 + 269) | 43 |
| sp | 20613 | 5529 | 7745 (7479 + 266) | 43 |
| de | 20904 | 5798 | 8028 (7824 + 204) | 42 |
| it | 21753 | 5506 | 7726 (7413 + 313) | 43 |
| kr | 20896 | 5790 | 8055 (7761 + 294) | 43 |
| ch | 22241 | 5784 | 7991 (7770 + 221) | 38 |

- False splits: I read every new EN and JP name. All are real speakers (one is a whole team speaking together). No
  first line of ordinary text, choice or title is split.
- Known misses: these lines stay unsplit, as before. They are plain-text titles that the game does not keep in its
  name dictionaries:
  - EN: about 40 distinct names, such as the fayth, some minor NPCs and the blitzball scout/tutorial headings.
  - JP: also the stadium announcer label, 84 lines.
  These were not split before this change either. Matching them would need a hard-coded list, which the brief rules
  out. The tutorial headings are not speakers anyway.

## Tests
- Native: 8 new tests in `message_text/tests.rs`; native 650 pass / 0 fail / 4 ignored; clippy clean.
- Native mutations (`mutations.txt`, env-gated builds): every new test fails under at least one mutation. The mutations
  are off, party, dict, sep, prefix, codes, after, words, anyplain, noplain, mark and slot. "anyplain" also breaks an
  existing Al Bhed colour test.
- EditMode `GameUiTests`: 40/40. The new tests use synthetic names and text only, including one case per script
  (Latin, JP kana, KR hangul, CH hanzi).
  - Mutation 1 (mark ignored, or seen on any line) fails 12, including every split test (`cs-mut1.log`).
  - Mutation 2 (every first line treated as marked) fails 7: the non-name guards, the later-line mark, the choice and
    B250's old one-word case (`cs-mut2.log`).
  - `AMarkedNameWithNothingSaidIsNotSplit` passes under both mutations because it guards B250's existing no-body rule.
- `tools/unity.sh check`: FFXU compile ok.

## Pictures (x-boss, hidden, devsave 7 and 22 only; `pics/`, crops in `pics/crops/`)
- `styles-en.png` and `styles-jp.png` show a synthetic non-party name (core mark applied) and a party name in each
  `--subtitle-name-style`:
  - Tinted, Badge and Gold put the name on its own styled line in EN and JP.
  - Legacy keeps one plain block, as designed.
  - The JP party line shows the devsave's English-typed name decoded through the JP letter table. That comes from the
    save, not from this lane.
- `cut22-en-sheet*.png` and `cut22-jp-sheet.png` show a real cutscene (Luca, devsave 22).
  - EN: the announcer lines have no speaker line, and nothing is split, which is correct.
  - JP: the announcer title is a plain-text known miss (see the census) and stays unsplit.

## Sweep
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speaker-names tools/xleft.sh sweep 7 15 27` on the d06e749cb player:
3/3 self-checks PASS, 3 exact map/update matches, 3/3 within 12/255, median/worst 6.895/9.483. EXIT 0.

## Owner check
In Remastered, set Settings > subtitle name style to Tinted, then Badge, then Gold.
- Replay the mcfr01 scene with Barthello and the stbv01 scene with Jecht. Each speaker's name should sit on its own
  styled line above what they say, as party members' names already do.
- Party lines should look as before.
- In Legacy style, names stay inline.
- Optionally switch the text language to another one and check that the names are still split.
