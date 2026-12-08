# B152 abilities-page: Triangle › Abilities with descriptions, costs and use outside battle

Owner (2026-12-08 18:4x): "abilities is a bit useless because i think you have to select a character first, then
you get the list of abilities. Is there any description to go along with them or just a list?" Part of "Triangle
menu pages" in `docs/lanes/BACKLOG.md`; one page lane of several running in parallel after B150 `party-picker`'s
page split. B150 does the character select (posed 3D party models); this lane does the page after it.

## Start from

`tools/wt.sh new abilities-page fb43b6ba` (B150's page split on `lane/party-picker`). Your page is
`Runtime/UI/FieldMenu/AbilitiesPage.cs` (`MemberPage`, `IFieldMenuPage`, `FieldMenuRows`). Change only your page's
files, plus new files of your own; if you must touch `FieldMenuView.cs`, `FieldMenuPage.cs` or `MemberPage`, keep
it to a few lines and say so in the report (other page lanes edit next to you). B150 is building the picker and a
member strip on `lane/party-picker`: merge that branch (not `ffxu-dev`) when the lead tells you it has more, and
embed its strip so the member can be switched on the page.

## What is known

- Today the page lists the member's command bits as names only (`AddCommands`, up to 12 rows, `text.Kernel(id)`).
  The game's page has categories (Skill, Special, White Magic, Black Magic, ...), each ability's MP cost, greyed
  rows (can't use here / not enough MP), the help line, and using an ability outside battle (Cure, Esuna, Life ...
  on a party member).
- **Descriptions exist**: the kernel `command` and `a_ability` tables each hold a name and a description
  (`upstream/ffx-rust/crates/ffx-kernel/src/schema.rs`, `NAME_HELP`); `ffx_import::Importer::kernel_name` reads only
  field 0 (the name). Add a description read the same way (native, ABI, a `UiText` call), any language, cached.
- Rules: B29 (every change is the game's inputs while its menu is up), B117 `formation` / B102 `shop` for driving a
  game menu (clicks walk the game's cursor with taps then confirm; hover never acts; Back as the game does).

## Do

1. **Read the game's Abilities page state**: category tabs and cursor, the list rows (ability, MP cost, usable or
   greyed), the list cursor and scroll, the help line, the target select when an ability is used. Add what's missing
   to the snapshot, read once per update.
2. **Draw it**: category tabs, the list with MP costs and greyed rows, a description panel for the highlighted
   ability (the game's own text), the member's MP, and Use → target select (B150's picker when it lands). Both looks;
   4:3 to 21:9; long lists scroll.
3. **Inputs**: keyboard, pad, mouse (click a tab, a row, a target; wheel; hover highlights only), Back as the game
   does, L1/R1 (or the strip) to switch members.
4. **General check**: a member with no abilities, one with a long list (late-game devsave), White Magic used outside
   battle on a hurt member and refused on a full one, not enough MP, every party member, both looks.

## Checks

- EditMode: rows and greying from a fixed snapshot, the description lookup (the native read has a test too), taps
  from a cursor to a clicked row/tab. `tools/unity.sh check`; `tools/unity.sh test EditMode
  "FieldMenu|AbilitiesPage|Kernel"`; native tests for the new read (`docs/lanes/RULES.md`).
- Live (x-boss hidden, x-left for pictures): the general check with keyboard and mouse; pictures in both looks
  under `.scratch/abilities-page/`; a self-test (`--selftest-abilities-page`). `tools/xleft.sh sweep 7 15 27` stays
  exact. Cost while open; 0 while shut.

## When done

`.scratch/abilities-page/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the game's Abilities state and
where it's read, the description read, the page, inputs, cases checked, pictures, cost, files changed, tests run,
owner-check text.
