# Magic Urn helper

A cheat mod (off by default, `cheats = true`) for the Magic Urn battles in the Cavern of the Stolen Fayth
(formations `nagi05_06` and `nagi05_50`). In battle it puts a gold **RIGHT** badge in the shared over-head badge row
above the urn to hit next, and a **TARGET** badge above the urn the target cursor is on (the game's own cursor
flag), so you can see which urn you are aiming at; both follow the drawn head, smoothly at any speed. Nothing is
shown in any other battle (Evrae's airship fight and Evrae Altana included) or in the field.

Enable it in Settings › Mods (with "Allow cheat mods" on). Its log lines name the live read: scene, pick, trap slot,
real slot, right slot, hit_mask and outcome, once per change.

## The rule (from the game's own battle scripts)

Formations `nagi05_06` (scene `0x01AE0006`) and `nagi05_50` (`0x01AE0032`) field five targetable urns at battle
slots 20..24: slot 20 is `m202` (the real Magic Urn) and slots 21..24 are `m255` copies. `AtelBattleSetUp` points every
battle ctrl work's storage 1 at the same `ATEL_WORKS` (`0x01134570`), so the formation and monster scripts share
storage 1: **pick** at `+0x24`, **outcome** at `+0x28`.

- `m202` worker1 handler `e2`, guarded by its `v3` latch (skip if `v3 ~= 0`, else set `v3 = 1`), rolls
  `pick = Random16() % 5` **once per battle** into storage1+0x24 (`m202` worker1 `v0` = `m255` worker0 `v4`). It is
  never re-picked. Before the roll the memory keeps its prior battle's value, and the game's own hit scripts read
  that same memory; the helper reads it live and never guesses.
- On a hit, each urn's `e3` first checks its hit latch (`m202` worker1 `v4` at l27, `m255` worker0 `v8`): an
  already-hit urn is always Wrong! (l28). A first hit latches, then the trap test: `m202` `e3` l27 checks
  `pick == 0`; `m255` `e3` compares the shared pick with its slot at l31/l69 (slot 21), l36/l74 (22), l41/l79 (23),
  l46/l84 (24) — the matching urn (slot **20 + pick**) is the guaranteed Wrong! trap. Any other first hit is a
  Bingo! with 75% chance (`Random16() % 4 == 0` is a Wrong! miss at `m202` e3 l31, `m255` e3 l32 and siblings):
  the real urn pays the rare prize table, a copy pays a common prize 0..7 on a first hit too.
- **Right urn:** the best still-un-hit non-trap urn — the real urn, slot 20, first (it alone pays the rare table),
  then the lowest living un-hit copy (21..24). Once the badged urn is hit it is spent (a second hit is always
  Wrong!), so the badge walks down that order as urns are hit, until every non-trap urn has been hit
  (e.g. owner logs `pick 4, hit_mask 17` → slot 21; `hit_mask 29` → slot 21 still; `hit_mask 31` → nothing left).
  A pick outside 0..4, every non-trap urn already hit, or no living right urn shows nothing.
- **Target urn:** the urn the target cursor is on, read from the game's own `targeted` flag (API 14, the same flag
  the boss bars expand on). No event fires when the cursor moves, so the mod polls it on `update` and shows a
  `TARGET` badge only while an urn is targeted.

The mod uses mod API 46: `ffxu.state.magic_urn` (`known`, `scene`, `pick`, `outcome`, `hit_mask`, read-only) and the
`magic_urn` event, which fires only when the read changes (see `docs/modding.md`). The RIGHT badge is event-driven.
The TARGET badge's poll on `update` is registered only while an urn battle runs and removed when it ends: on the
field and in every other battle the mod runs no Lua per update. Inside the fight it is five fixed row reads, no
loop and no call, and a badge call only when the cursor moves — about 23 small GC blocks per update in this
host (every Lua value a table read makes is a heap object), where the enemy-list scan it replaced cost 140. No `frame`
handler. Both badges are drawn from the load on when the mod is switched on mid-fight.

`hit_mask` is FFXU's native read of each urn's hit latch, taken from the one worker of the urn that owns it, so an
urn reads as hit only when it was hit itself (see `docs/modding.md`, API 46).
