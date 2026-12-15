ready 42513a3a7

## Cause
The game wraps each technique the marking player can still learn in `{0a:b1}` (bltz0200 messages 103-133); its high
nibble puts the cyan echo behind the white face (`TOSetDrawInfo`). `MessageView.Markup` kept only the low nibble, so
the line drew white. FFXU's palette was its own, not the game's tint table (FFX.exe `0x00b5f890`).

## Fix (42513a3a7)
- The markup keeps the pen's face and echo nibbles as the game does; a white face over the cyan echo draws `#9cf6fb`.
  Known and unlearnable techniques stay plain.
- The palette is the game's: grey `#8c8c8c`, yellow `#ffd800`, red `#ff4324`, pink `#ff8be0`, cyan `#39ecf7`.
- `--blitz-menus` logs each hovered card's lines with their colour (`mark colours:`).
- C#, not Lua: the fix is where game text becomes rich text.

## Failed first
`BlitzTechColoursTests` on the old code: 10 of 14. Logs: `.scratch/blitz-tech-colours/logs/test-fail-first*`.

## Checks
- `tools/unity.sh test EditMode "Blitz"`: 81/81 (15 new). `MessageText` 39/39, `KeyHint` 14/14, `GameUi` 46/46.
- `tools/unity.sh check`: compile ok. `build linux64`: 0 errors.
- Live (windowed `--exclusive`, `FFXU_XLEFT_DIR`, developer save 24): run 1 (240 s) timed out as halftime opened.
  Run 2 (288 s) walked the menus: `mark colours: row 2 card 103 [-|#9cf6fb|Venom Tackle]` (learnable) and
  `row 4 card 102 [-|-|- - - - - - -]` (nothing to learn, plain). Rows 1, 3, 5: `card -1`. Verdict FAIL (time out):
  a whole match does not fit 300 s.
- Pixels (`logs/pixcensus.txt`, `pictures/`; counted, not read): `056-menu-mark-colours-c2` has 692 pixels of
  `#9cf6fb` in one line, 0 in its glyph-free twin; pictures without a learnable technique: 0.

## Census
- Shipped texts, 8 languages: `41` x20677, `43` x9455, `52` x3403, `88` x3234, `97` x1593, `a1` x1533,
  `b1` x1322, `94` x204.
- Blitz lists with a colour: Set Mark's card and Team Data's "Key Techniques" headings (`b1`), the closed
  "Tournament" row and Assign Positions' placed players (grey), section titles (yellow), the selected Pass/Shoot
  (cyan), tutorial headers. Tech equip, Tech Copy and scouting texts carry none.

## For the lead
- Global change: headings yellow, dimmed names grey, the selected action command cyan. Two `Palette` lines revert it.
- `{0a:a1}` stays white (lane B47).
- Not got live: one card with both a learnable and a known technique; tests cover it.

## Cost
No new allocation. Boxes and run folders cleaned.
