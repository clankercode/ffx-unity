# B162 status-page: Triangle › Status and Overdrive, the full pages

Part of "Triangle menu pages" in `docs/lanes/BACKLOG.md` (owner, 2026-12-08 18:4x: "we need to build menu pages (for
triangle menu)"; "each of the other menu pages that are rather basic can get an agent to go over them and fix them
up to be fully featured"). B150 `party-picker` (member strip, page split) and B151 `items-page` have landed; B152
`abilities-page` and B153 `equipment-page` are running next to you.

## Start from

`tools/wt.sh new status-page` (from `ffxu-dev`). Your pages are `Runtime/UI/FieldMenu/StatusPage.cs` (`MainMask`
bit 6) and `OverdrivePage.cs` (bit 21), both `MemberPage` text rows today. Change only these and new files of your
own. If you must touch `FieldMenuView.cs`, `FieldMenuPage.cs` or `Ui.cs`, keep it to a few lines and say so in the
report: other page lanes edit next to you. A page may implement `IFieldMenuPage` directly, as `ItemsPage` and
`EquipmentPage` do (custom layout, `Rows => null`, `Render(s, game, text)`, `Pump`, `StripHost`).

## What is known

- Status today: HP/MP, 8 stats, AP, S.Lv and Overdrive charge as plain rows. The game's Status page has more:
  the member's level-free stats with equipment bonuses, elemental affinities (weak, resist, immune, absorb),
  status immunities from armour, the current statuses, total AP and next S.Lv, Overdrive charge, the weapon and
  armour with their auto-abilities, and (on the game's second page) the learned abilities count.
- Overdrive today: one row (`Charge x/y Mode n`). The game's page lists every Overdrive mode (Warrior, Comrade,
  Stoic, ...) with the learned ones, the selected one, and each mode's use count toward learning (kernel
  `overdrive` mode table, save counters).
- B150 follow-up (3): the Status page stays teal in Classic and its bottom row clips below 720p under the member
  strip. Fix both.
- Rules: B29 (FFXU never writes the party or the save; any change, such as selecting an Overdrive mode, is the game's
  own inputs while its menu is up). B117 `formation`, B102 `shop`, B151 `items-page` and B153 `equipment-page` show
  how to drive a game menu: read its state, draw it, clicks walk the game's cursor with taps then confirm, hover
  never acts, Back as the game does. Names and help text come from the kernel tables in the game's language
  (`ffx_import::kernel_name`; descriptions sit beside the names, see `schema.rs` `NAME_HELP` in `upstream/ffx-rust`).
- RULES "Lua first": layout constants, labels and colours fit a Lua-readable table where it suits; readers and
  drivers stay in C# and native.

## Do

1. **Read what the game's Status and Overdrive pages show** (native read added to the snapshot or a page reader like
   `items.rs`/`equipment.rs`, read only while the page is open): the member's stats with and without equipment,
   elemental affinities, status immunities, current statuses, AP and next S.Lv, the Overdrive modes (learned,
   selected, counts toward learning), and the page's cursor or sub-page.
2. **Draw both pages as full FFXU pages**, both looks (Classic not teal), with B150's member strip on top: grouped
   stats with bonuses shown, element icons or colour-coded labels, statuses, gear with auto-abilities, a mode list
   for Overdrive with the selected one marked and progress bars for the counts. 4:3 to 21:9 and 720p to 4K without
   clipping.
3. **Inputs:** keyboard, pad and mouse as the other FFXU menus do. On Overdrive, clicking a learned mode selects it
   through the game's own inputs. The member strip switches member (L1/R1). Back as the game does.
4. **The general check:** a fresh party member, one with many Overdrive modes learned (a late developer save), a
   member with statuses, Kimahri and Aeons excluded or shown as the game does, both looks, the other Triangle pages
   unaffected.

## Checks

- EditMode: row and group building from a fixed snapshot, element and status mapping, the Overdrive select's taps.
  `tools/unity.sh check`; `tools/unity.sh test EditMode "FieldMenu|StatusPage|OverdrivePage|PartyPicker"`. Native:
  `tools/native.sh clippy`, `build linux`, `install-unity linux`, `test` if you add a reader.
- Live (x-boss hidden, x-left for pictures; developer saves only): open both pages, switch members, select an
  Overdrive mode and check the game's state changed. Pictures in both looks at 720p and 1080p under
  `.scratch/status-page/`. A self-test (`--selftest-status-page`). `tools/xleft.sh sweep 7 15 27` stays exact.
  Cost: main-thread work while open; 0 while shut.

## When done

`.scratch/status-page/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): what the game's pages show and where
it's read, the pages, inputs, cases checked, pictures, cost, files changed, tests run, owner-check text.
