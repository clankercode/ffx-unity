# Mix Tracker

A bundled FFXU Lua mod (API 28) that observes Rikku's Mix Overdrive in battle, remembers every distinct pair -> result
you have discovered, and shows a compact, draggable battle window when the Mix item menu is open (or when toggled in
battle). All item and Mix result names are read from the game's localized text at run time.

## What it does

- **Learns as you Mix:** Whenever Rikku executes a Mix (`mix_used` event), the mod stores the canonical pair `(item_a,
  item_b) -> result` in `ffxu.store` (`keep_store = true`) along with its use count and first-seen time. Only Mixes you
  actually performed count as "seen" outside cheat mode.
- **Battle tracker window:** Opens automatically while Rikku's Mix item pick list (window kind `0x14`) is open, and can
  be toggled anytime in battle. Available mixes (craftable from your current inventory) are listed first with a `READY`
  mark and ingredient count chips; unavailable mixes follow muted. Drag the title bar to reposition the window (the
  position is remembered across restarts and clamped on screen across aspect ratios and UI scales).
- **Cheat mode (All Mixes by Tier):** Requires **Settings › Mods › Allow cheat mods**. When on, unlocks the **All
  Mixes** tab showing all 64 Mixes from the game's `prepare.bin` table grouped into tiers **S, A, B, C, D, E**, with a
  **"You can make now"** callout singling out your best immediately craftable S/A Mixes at the top. When cheats are off,
  the cheat section stays collapsed and greyed out.

## Controls

- **Mouse:** Drag title bar to move; click title bar to collapse/expand; mouse wheel or scrollbar to scroll; click tabs,
  tier filters, or a Mix row to inspect extra recipes.
- **Keyboard** (rebindable in `settings.toml` `[keys]` and shown in Settings › Controls):
  - `K`: Toggle Mix Tracker window in battle
  - `U` / `J`: Scroll recipe list up / down
  - `O`: Collapse / expand window
  - `I`: Switch between Seen and All Mixes tabs
- **Gamepad** (chosen so they never conflict with Rikku's Mix grid):
  - **Right Stick Y**: Smooth scroll
  - **L2**: Collapse / expand window
  - **R2**: Page scroll down

## Tier rule (`tiers.lua`)

Tiers live in `tiers.lua` as a pure numeric `result_command_id -> tier` table (`0x308b..0x30ca`, no game text). To
change any Mix's tier, edit only `M.BY_RESULT` in `tiers.lua` and save (hot-reloads automatically):

- **S tier:** Battle-defining party buffs (party 9999 effect, full party Auto-Life/Haste/Regen/Protect/Shell, party
  Nul-all + 5x all four stat stacks, party 2x max HP + 5x physical stacks, party 0 MP cost), full party
  revive/heal/cure, and the highest-power multi-hit / multi-status damage outputs.
- **A tier:** Strong party-wide buffs, heals, and revives (party Protect/Shell/Haste/Regen, party 2x HP, party 2x MP +
  5x magic stacks, party 2x Overdrive fill, party always-crit, single 9999, full party HP/MP/cure) and high-power
  non-elemental damage.
- **B tier:** Solid mid-to-late utility and multi-status/elemental damage (top elemental + 11-status attacks, 3/4 HP
  gravity, party Protect/Shell, party Nul-all, party 2x MP, party 1.5x Overdrive fill, party heal + cure, revive).
- **C tier:** Mid-power elemental or non-elemental damage, 1/2 HP gravity, and single-target versions of strong buffs.
- **D tier:** Low-power damage, basic single-effect heals/cures, and single-target minor buffs.
- **E tier:** Entry-level lowest-power single-element and non-elemental attacks.
