# B403 game-text-key-icons: keys drawn in the game's own text still use the old grey boxes

Owner report, build 194, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves (none were copied).

1. `.scratch/owner-2026-12-15d/reports/2026-12-15_1829_nagi05/` (Cavern of the Stolen Fayth, map 56 `nagi05`, the warp pad): "These keys
   (rendered via stuff from the game) still use the old ugly 'key' icon things. we want nice pretty ones that
   align well."
2. `.scratch/owner-2026-12-16a/reports/2026-12-16_0001_zkrn03/` (build 198, Zanarkand Ruins, `zkrn03`, the warp pad
   by the Dome): "We had a similar ticket for cavern of stolen fayth: the up/down/c instrucitons here that are part
   of the text in lower right have ugly buttons and they should be pretty instead." (Screenshot, lower right:
   "↑: Dome Corridor / ↓: Ruins / C: Confirm" with grey key boxes.)

## What is known

- The screenshot (bottom middle) shows the pad's choice text: "↑: Chamber of the Fayth / ←: ??? / C: Confirm /
  ↓: Entrance / →: ???". Each key is a grey square with a glyph, set off the baseline from the text.
- FFXU draws its own hints through `ButtonGlyphs` (B361 swim-hint, `KeyHintRows.cs`). The game's own text gets
  key codes in `MessageView.cs` (B29 message-text, B16b). BACKLOG notes ~l.715-723 and ~1095(e): the glyph scan misses
  run-time decoded text. These rows still go through the old key-box path.
- The game puts button codes inside its text (`{0a:..}`-style tags; B376 kept the highlight tags out of
  KeyHintRows).

## Do

1. Find every path where game text can draw a key or button (message windows, choice text, tutorials, battle help,
   minigames, Lua mod text). Route them all through the same `ButtonGlyphs` icons FFXU uses, for the current
   device and its bindings. Size them to the line and align them on the text's baseline.
2. Do a census: scan the game's text for every button code and check that each maps to an icon (none left on the old
   path).
3. Write tests that fail first: decoded text with each button code gives the new glyph run; the baseline offset
   stays within 1 px at UI scale 85/100/125%.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "MessageView|KeyHint|ButtonGlyph|Text|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/game-text-key-icons`, developer saves only: the nagi05 pad
  text (or another choice with keys), a tutorial with buttons, and the keyboard and pad glyphs, in both looks.
  Look at every picture and say what it shows.
