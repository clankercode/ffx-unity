# B153 equipment-page: Triangle › Equipment, a proper equip screen

Owner (2026-12-08 18:4x): "equip is similar in that there's a hidden character select menu then you get a very
basic UI for equipping (we need a better, proper UI)". Part of "Triangle menu pages" in `docs/lanes/BACKLOG.md`;
one page lane of several running in parallel after B150 `party-picker`'s page split. B150 does the character select
(posed 3D party models); this lane does the equip page after it.

## Start from

`tools/wt.sh new equipment-page fb43b6ba` (B150's page split on `lane/party-picker`). Your page is
`Runtime/UI/FieldMenu/EquipmentPage.cs` (`MemberPage`, `IFieldMenuPage`, `FieldMenuRows`). Change only your page's
files, plus new files of your own; if you must touch `FieldMenuView.cs`, `FieldMenuPage.cs` or `MemberPage`, keep
it to a few lines and say so in the report (other page lanes edit next to you). B150 is building the picker and a
member strip on `lane/party-picker`: merge that branch (not `ffxu-dev`) when the lead tells you it has more, and
embed its strip so the member can be switched on the page (ideally the member's posed 3D model large beside the
gear).

## What is known

- Today the page shows two text rows: `Weapon <name>` and `Armour #<number>` (the armour isn't even named).
- B80 `gear-compare` (`Runtime/UI/Battle/GearCompareModel.cs`, `GearComparePane.cs`, brief
  `docs/lanes/briefs/B80-gear-compare.md`) already compares a piece of gear with what's worn (abilities, slots,
  stat changes) for the shop and spoils: reuse it. B102 `shop` (`Runtime/UI/Shop/`) draws gear lists. Gear names:
  `UiText.Gear` / `GearName`; gear records `FfxGame.GearRecord`.
- Rules: B29 (FFXU never writes the party or the inventory; every change is the game's inputs while its menu is
  up), B117 `formation` / B102 `shop` for driving a game menu (clicks walk the game's cursor with taps then confirm;
  hover never acts; Back as the game does).

## Do

1. **Read the game's Equipment page state**: the slot cursor (weapon, armour), the list of gear that member can
   wear with each piece's name, abilities and slot count, who wears it now, the list cursor and scroll, the help line,
   and the game's stat preview if it has one. Add what's missing to the snapshot, read once per update.
2. **Draw a proper equip screen**: the member (B150's model when it lands) with their two slots, each with its
   name, abilities and empty slots; choosing a slot opens the list of what fits, sorted as the game sorts it, with
   the B80 comparison pane for the highlighted piece (stat changes in colour, abilities gained/lost), pieces worn by
   others marked. Both looks; 4:3 to 21:9; long lists scroll.
3. **Inputs**: keyboard, pad and mouse (click a slot, a piece; wheel; hover highlights and fills the compare pane
   only), equip through the game's own confirm, Back as the game does, L1/R1 (or the strip) to switch members.
4. **General check**: every member, a weapon with 4 abilities and with empty slots, armour, a celestial weapon if a
   devsave has one, equipping a piece another member wears (the game's swap), a member with one choice, both looks;
   the game's own equipment read back after closing matches what was drawn.

## Checks

- EditMode: the page's rows and compare values from a fixed snapshot, taps from a cursor to a clicked piece.
  `tools/unity.sh check`; `tools/unity.sh test EditMode "FieldMenu|EquipmentPage|GearCompare"`.
- Live (x-boss hidden, x-left for pictures): the general check with keyboard and mouse; pictures in both looks under
  `.scratch/equipment-page/`; a self-test (`--selftest-equipment-page`). `tools/xleft.sh sweep 7 15 27` stays
  exact. Cost while open; 0 while shut.

## When done

`.scratch/equipment-page/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the game's Equipment state and
where it's read, the page, inputs, cases checked, pictures, cost, files changed, tests run, owner-check text.
