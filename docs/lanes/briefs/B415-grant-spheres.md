# B415 grant-spheres: grant 1 or 99 of every sphere from the cheat mod; section collapsed and greyed while cheats are off

Owner request 2026-12-15: "add feature to grant AP spheres: when cheats are enabled, allow granting 1 or 99 sphers of:
warp spheres, teleport spheres, friend spheres, blk magic spheres etc. the section should be collapsed and
disabled/unavailable when cheats are disabled."

## What is known

- The bundled cheat mod `unity/FFXUnity/Assets/StreamingAssets/mods/grant-ap` (Grant AP & Spheres, `api = 16`,
  `cheats = true`, off by default) already has a "Spheres (+99)" section with Power / Mana / Speed / Ability ×99 and
  "All 4". It grants through `ffxu.cheats.grant_item(item or items, amount[, done])` (`docs/modding.md`, "grant_item"):
  amount 1..99, numeric item IDs `0x2000..0x206f` or a few slugs, batch up to 16 items, one toast and one log line per
  grant, the same safety gate as `grant_ap`. Native side: `native/ffx-unity-core/src/cheats.rs` (`check_item_request`).
- `ffxu.cheats.allowed()` returns `true` or `false, reason`. Sections and rows: `ffxu.menu.section(id, label, opts)`
  (`collapsed`, `description`) and `ffxu.menu.row(id, label, buttons, opts)` (1..8 buttons per row, 32 entries per mod).
- Mod API numbers in flight: ffxu-dev is on 23 (B396); B395 takes 24, blitz-scorers-cheat takes 25. **Avoid a new Lua
  API if you can** (see Do 3). If you truly need one, stop and ask the lead for the number first.

## Do

1. **Every sphere, by the game's own names.** Read the sphere items from the game's item table (the kernel item names
   FFXU already reads; the same source the inventory and shop screens use): every item whose name ends in "Sphere"
   (Power, Mana, Speed, Ability, Fortune, Attribute, Special, Skill, Wht Magic, Blk Magic, Master, Lv. 1-4 Key, the
   stat spheres HP/MP/Strength/..., Clear, Return, Friend, Teleport, Warp, ...). Don't hard-code a guessed ID list:
   take the IDs from the data, and pin them in a test (an EditMode or native test that reads the table and checks the
   list, so a wrong ID fails). If the slug table in `grant_item` lacks these, add slugs for all of them (or let the
   mod pass numeric IDs; say which you chose).
2. **The mod's sphere section.** Rework "Spheres (+99)" in `grant-ap/main.lua` into sphere groups (for example Basic,
   Key / Level, Magic and Skill, Stat, Travel: Clear / Return / Friend / Teleport / Warp), each row offering **×1 and
   ×99** for each sphere (keep within 8 buttons per row and 32 entries per mod; split rows as needed). Keep the
   existing "All 4 ×99". Use the game's names on the labels (shortened where needed, 32 chars max). Bump the mod's
   `version`.
3. **Collapsed and unavailable while cheats are off.** When Settings › Mods › "Allow cheat mods" is off, the sphere
   section (and the mod's other grant sections) shows collapsed and greyed: buttons can't be pressed, and the
   description says cheats are off and where to turn them on. Turning cheats on makes them usable at once (no reload),
   and turning them off collapses and greys them again. Prefer doing this in the host for every `cheats = true`
   mod's sections (one rule, no new Lua API): find where the Mods page draws a mod's sections and rows and apply it
   there. A click that still gets through must be refused with the existing toast.
4. No per-frame work or allocation from the new rows; the menu reads state only when drawn or when the switch flips.
5. Docs: update `docs/modding.md` (grant_item's accepted items / slugs, the cheat-section rule) and the mod's header
   comment.

## Checks

- `tools/native.sh clippy` and `tools/native.sh test linux` if native changed; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|Cheat|GrantAp|GrantItem|ModActions|ModLogs|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live (developer save only, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/grant-spheres`): with cheats on, grant ×1 and ×99
  of Warp, Teleport, Friend and Blk Magic Spheres and read the inventory counts back (log them); with cheats off, show
  the section collapsed and greyed. Save stills of Esc › Mods with cheats on (section open) and off, and list their
  paths: the lead looks at the pictures (you cannot read images).

## Not this lane

- New mods, AP grants, or anything outside the sphere items and the cheats-off rule.
