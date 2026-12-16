# B461 ui-polish-5: a crisp fading next-page mark; a Stolen section that fits; gear exchange without stale steals or size jumps

Owner reports, builds 206/209, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load
or copy a report's saves.

1. `.scratch/owner-2026-12-16f/reports/2026-12-16_1047_nagi07/` (Calm Lands arena, dialogue; the owner's crop is
   `owner-shot.png` there): "on some dialog (such as this), it goes over multiple pages or something. In this case, a
   little white triangle pointing up flashes. problems: 1. it is lower res than the text and looks fuzzy 2. its
   styling doesn't match the text (should have the same stroke etc) 3. it would be much more aesthetic if it gentle
   faded in and out (with easings)."
2. `.scratch/owner-2026-12-16f/reports/2026-12-16_1334_zkrn02/` (battle results): "the stolen section is much too wide.
   it should integrate nicely with the existing design, not fight with it."
3. `.scratch/owner-2026-12-16h/reports/2026-12-16_1836_kino01/` (Mushroom Rock valley, build 214, gear exchange
   after opening a chest): "when the gear exchange screen comes up after opening a chest, the list of stolen items
   isn't cleared from the last battle." (The screenshot shows "Battle results" with a Stolen band "Rikku · Soft ×1"
   left over from the previous fight.)
4. `.scratch/owner-2026-12-16h/reports/2026-12-16_1836_kino01_2/` (same screen, scrolled): "this page can change size
   when scrolling which is unpleasant. we should make sure the left side is a constant height so we don't have that
   problem." (Scrolling the held list adds/removes the "↑ N more" row, so the panel grows by about 10 px.)

5. `.scratch/owner-2026-12-16j/reports/2026-12-16_1945_omeg00_a/` (Settings › Graphics over a battle, build 216,
   Classic look): "some of the spacing calculations with the chips are wrong so they're on the next line instead of
   same line." Screenshot: the "Classic (Classic look)" / "Off (classic look)" chips beside Pyreflies and Path detail
   drop under the row name, while Foliage, Vines, Shadows and Ambient occlusion keep theirs on the same line. Fix the
   row layout for every settings row with a chip (name + chip measured together; the chip may shrink or the name
   column grow, never wrap), with a test over all rows at the narrowest supported width.

## What is known

- 1: `Runtime/UI/MessageView.cs` ~338 (the mark's triangle texture, built once) and ~2272 (B248: the game's
  next-page mark). The texture is small and scaled up, so it blurs; the text has an outline/shadow the mark lacks.
- 2: `Runtime/UI/BattleEndView.cs` ~210/~654 (B430 results-stolen): a full-width purple band under the three cards.
- 3: `BattleModel.StolenCount` (`Runtime/UI/Battle/BattleModel.cs` ~369/~384) is filled by `BattleData` from
  `ffxu_battle_stolen`. A gear exchange opened from a chest (no battle) shows the last fight's steals, so the steal
  data is not reset when a battle ends or when the screen opens outside a battle. The title also reads "Battle
  results" there. Fix the class: every per-battle results field (steals, AP, spoils, gil, overkills) must belong to
  the battle that made it; a chest exchange shows none of them.
- 4: `BattleEndView.cs` ~585/~596 (`More(...)` rows above/below the held list) and ~1050 (B386 whole-row fit).

## Do

1. The next-page mark: drawn at the text's real pixel size (vector mesh or a texture sized to the UI scale), the same
   colour, outline and shadow as the message text, and a gentle eased fade in/out instead of a blink. All dialogue
   kinds, all UI scales, both looks where it applies.
2. The Stolen section: part of the results grid (e.g. a card in the row beside Items/Equipment, or rows inside Items
   with a "stolen" mark), in the panel's own colours, not a full-width band. Keep it readable with several thieves.
3. Tests that fail first where a rule exists (mark size follows scale; results layout census), plus pictures.
4. Chest gear exchange: no steals or other battle-only rows from an earlier fight (test that fails first: results
   from a battle with a steal, then a chest exchange, shows no Stolen band); title fits the case (e.g. "Gear
   exchange" alone).
5. The held list keeps one height while scrolling: reserve the ↑/↓ more rows' space (or overlay them) so the panel
   never changes size (test: panel and column heights equal at the top, middle and bottom of a long list).
6. Settings rows with a look chip keep name and chip on one line (report 5): the class over every chip row, both looks,
   all UI scales (test: no chip row wraps at the narrowest width); add `OptionsPanel|Settings` to the test filter.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "MessageView|BattleEnd|ResultsStolen|Results|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Pictures with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-polish-5`, developer saves only: a multi-page message at
  UI 100/150%, a short clip of the fade (60 fps), results with one and with three thieves; a chest gear exchange right after a battle with a steal;
  the held list scrolled top/middle/bottom (same panel size).
