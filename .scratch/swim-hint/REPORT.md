ready 61ea35462

B361 swim-hint: the swim hint is one left-aligned block of key badges. The fix is in MessageView, for every game
window whose lines are each one key and its words.

**Where the text comes from.** The game's message window 1 in Baaj (`bjyt02`), not FFXU text:
`{09:30}\n{0a:41}{0b:33}: Surface\n{0b:32}: Dive{0a:41}`, bare + heavy, bottom right. `MessageView.Markup` drew
each `{0b:c}` as a letter in a mark, and the lines centred.

**Change**
- `KeyHintRows` (new): a hint is a text whose every non-empty line is one button code and the words after it,
  with no other code than `{09:..}`, `{0a:x0}`, `{0a:x1}`; at most 6 lines, 48 characters a line.
- `MessageView`: such a window draws a badge column and a words column (`.message-key`, the intro-skip key's
  look). Badges come from `ButtonGlyphs` (device and bindings) and are relabelled when either changes. Limit: a
  sentence with a key in it keeps the in-text key, because a badge cannot flow inside a wrapped label.
- Class: 7 FFXU hint lines that wrote game buttons as fixed letters now name them through `ButtonGlyphs`:
  sphere grid footer (2, redrawn on a device or binding change), abilities, equipment, aeon pages (2), arena
  footer.

**Tests that failed first.** Rule + tests only (57fdb2168), `test EditMode "KeyHint"`: exit 2, 6 run, 3 failed:
`ASwimHintBlockIsLeftAligned`, `ASwimHintWindowIsDrawnAsKeyBadgesThatFollowTheDevice`,
`OtherTextKeepsItsRichButtons` (`.scratch/unity-EditMode.lpcjm6My.xml`). With the block (b2ebd55a5): 6 of 6.
The keyboard and pad text, rebound-key and rule tests need only the rule, so they passed in both runs.

**Checks**
- `tools/unity.sh check`: compile ok.
- `test EditMode "ButtonCodes|ButtonPrompt|Hint|Hud|Swim"` + `MessagePages`: 80 of 80. After the class fix,
  the same + `SphereGrid|Abilities|Equipment|ExtraMenus|Arena`: 231 of 231, exit 0 (`7JbGvncg.xml`).
- Live, developer save 104 (swim forward about 14 s), `--selftest-swim-hint`: PASS, exit 0. Keyboard "Z","X";
  Xbox "X","A"; PlayStation "□","×"; badges at one left edge (x=1188), words at one (x=1228). Run 1, before
  the self-test fix, exited 1: it counted frames, not game updates; the product was right.
- `sweep 7 15 27` on the final build: 3 of 3 exact, exit 0.
- The 7 changed FFXU hint lines: compiled and under the EditMode filter, not looked at live.

**Pictures made (I opened none)**
`.scratch/xleft/swim-hint-keyboard.png`, `swim-hint-xbox.png`, `swim-hint-playstation.png` in this worktree.

**Owner check:** swim in Baaj (your `bjyt02` save): the hint at the bottom right is one left-aligned block of
key badges, "Surface" and "Dive", with your keys (Z / X, or the pad's).

**Left, key names still plain letters**
- `AnywhereLoadView`: static `KeyHints` / `PadHints` arrays by device kind (Xbox names for every pad); needs
  rows built from `ButtonGlyphs`.
- Menu help in the bracket style (`[Esc] Close    [Enter] Confirm`): about 15 views; a shared badge row first.
- The 7 moved lines stay one line of text.

**Not done:** the message id in `bjyt02` and the Atel call that opens the hint (reproduced instead); developer
save 1 showed no hint in 220 s of swimming, unexplained.

**Leftovers in `.scratch/swim-hint/`:** `chain2.sh`, `patch4.py`, `msg*.txt`, `test-cases.txt`, `*.log`.
