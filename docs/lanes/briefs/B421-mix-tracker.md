# B421 mix-tracker: a Lua mod that learns Rikku's Mixes as you make them, with a cheat view of every Mix by tier

The owner, 2026-12-16 00:1x: "new lua plugin idea: mix tracker. It will observe when you use Rikku's overdrive and see
what items you put in and what result you get. it'll then keep track of that. When you are on Rikku's overdrive menu,
it should be able to show you a window (draggable) of what overdrives you know of / have seen + indicate which are
available. At a minimum for those available you should be able to see what constitutes them. The design should look
good and be highly usable in a battle. Also it should have a cheat mode where it shows you every mix, with top tier
available ones singled out. the mixes should be categoriesed into S tier, A tier, B, C, D, E tier."

## What the mod is

A bundled Lua mod `StreamingAssets/mods/mix-tracker/` (like `primer-helper`, `capture-helper`, `ronso-hint`): on by
default for the tracker, `cheats = true` for the full list. Lua first (RULES "Lua first, grow the API"); add to the
mod API whatever the mod needs, at the next free API number after `ffxu-dev`'s (`ModManifest.CurrentApi`, 25 now;
B416 save-editor and B399 take numbers too: check when you start and again before you finish).

## What is known

- Rikku's Mix: the two-item pick is the battle list of window kind 0x14 (`TOWaitBtlWinPrepare` `0x008a8ac0`), which
  FFXU's command list draws; `MsSetRikkuLimit` (`0x007b0520`) spends the two items and sets the mixed command
  (`docs/formats/overdrive.md`, "Rikku (Mix)"). The pair → result table is game data (find where the game reads it;
  ffx-rust `ffx-battle` and ff33 are read-only references).
- Mods already read battlers, enemies, turn, the party and `ffxu.store` (kept across restarts with
  `keep_store = true`); windows are anchored (`ffxu.ui.window`, API 2) and may be `collapsible` (API 24). There is
  no draggable mod window yet. B409 report-drag (running) makes the bug report box draggable: reuse its drag code
  if it has landed, otherwise build the same way and say so.
- Names of items and Mix results come from the game's own text at run time (never written into the mod or git).

## Do

1. **Observe.** A mod event when a Mix is used: the two items (ids, names), the result (command id, name), who/when.
   The mod records each distinct pair → result in `ffxu.store` (`keep_store = true`), with a count and first-seen
   time. A Mix the player made counts as "seen"; nothing else does outside cheat mode.
2. **Tracker window on Rikku's Mix menu.** While the Mix item pick is open (and only then, plus a key to toggle it
   in battle), a draggable window lists the seen Mixes: result name, its two items, and whether it can be made now
   from the current inventory (counts shown; made-now rows first, then the rest muted). Its position is remembered.
   It must never cover the item list or the command menu by default, and must read at a glance mid-battle: short
   rows, the two items as compact chips, a clear "available" mark, sorted by tier then name. Keyboard, pad and mouse
   all work (scroll, collapse, drag by the title).
3. **Cheat mode** (needs Settings › Mods › Allow cheat mods): every Mix result from the game's table, each with all
   its pairs (or the best pair you can make now plus "+N more"), grouped into tiers **S, A, B, C, D, E**, with the
   top available ones singled out at the top ("You can make now: ..." the best few S/A). While cheats are off this
   part is collapsed and greyed, the same rule as `grant-ap` (B415).
4. **Tiers.** FFXU's own judgement of each Mix result's usefulness, kept as a small table in the mod (result id →
   tier, no game text): S for the strongest effects (e.g. top-power damage, the best party buffs/heals),
   down to E for weakest or situational. Write the rule you used in the mod's README and let a later owner edit
   only that table to change it.
5. **Design.** Make it look good: FFXU's menu style, clear tier badges with distinct colours, readable at 16:9 and
   21:9 at UI scale 85-150%. Show a still to the lead before polishing further.
6. **Tests that fail first:** the event fires once per Mix with the right pair/result; store round-trip; availability
   from inventory counts (0, 1, 2 of the same item); tier sort; cheats-off fold/grey; window drag/clamp to screen;
   mod API gate; no per-frame allocation in the window's draw path (read on open and on inventory change only).

## Checks

- `tools/native.sh clippy`/`test linux` if native changes; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "MixTracker|Modding|ModActions|NativeExports|Overdrive|BattleMenu|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mix-tracker`, developer saves only (one with Rikku and a full
  Overdrive gauge, or a self-test that fills it): make two Mixes, confirm they are recorded and shown on the next Mix
  menu, drag the window, restart and confirm it remembered; cheat mode on and off. Stills at 16:9 and 21:9, UI 85% and
  150%, for the lead.

## Not this lane

Changing what a Mix does, or giving items. Any "suggest which items to buy" planner (follow-up if wanted).
