# B452 capture-count: CAPTURED shows which capture it was (7/10)

Owner request, 2026-12-16 (about build 208's B412):

> re "capture-helper floats CAPTURED over a captured fiend (ring or net); mod API 32 adds `ffxu.float_word`": It
> should also show (i/n) after (eg 7/10 for the 7th capture).

## What is known

- The mod is `unity/FFXUnity/Assets/StreamingAssets/mods/capture-helper/main.lua`. It floats `"CAPTURED"` with
  `ffxu.float_word(idx, "CAPTURED", word_spec())` when a badged fiend dies captured.
- At that point the fiend's arena row is known (`w.row`), along with its count after the capture
  (`caps[w.row + 1]`) and the arena's maximum (`s.arena.max`, normally 10). The badge already shows `C n/max`.
- `ffxu.float_word` is B412's API 32; see `docs/modding.md` "Float words". Check whether the word allows the extra
  characters or a second line, and what its length limit is. If `CAPTURED 7/10` doesn't fit the ring or net layout, use a
  smaller second line (extend the API, it's Lua-first: API 33 is B449's, so take the next free number).

## Do

1. Float `CAPTURED 7/10`, where 7 is that fiend kind's count after this capture and 10 its maximum. Two of a kind
   captured in one hit say 6/10 and then 7/10, in order.
2. Do it in the mod if the word API allows it. Grow the API only if the layout needs a second line.
3. Tests first: a pure function for the text (count, max, two at once, count already at max) and the mod's
   existing tests.

## Checks

- `tools/unity.sh check`.
- `tools/unity.sh test EditMode "Capture|FloatWord|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|TextCoreTestFonts"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/capture-count` on developer save 7, B412's capture run: one picture
  of the word with its count.

Runner: glm54. Review: glm54 medium (the lead checks the picture).
