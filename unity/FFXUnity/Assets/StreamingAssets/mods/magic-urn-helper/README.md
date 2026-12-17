# Magic Urn helper

A cheat mod (off by default, `cheats = true`) for the Magic Urn battles in the Cavern of the Stolen Fayth
(formations `nagi05_06` and `nagi05_50`). In battle it puts a gold **RIGHT** badge in the shared over-head badge row
above the one urn that is not the trap; the badge follows the urn's drawn head, smoothly at any speed. Nothing is
shown in any other battle (Evrae's airship fight and Evrae Altana included) or in the field.

Enable it in Settings › Mods (with "Allow cheat mods" on). Its log lines name the live read: scene, pick, trap slot,
real slot, right slot, hit_mask and outcome, once per change.

## The rule (from the game's own battle scripts)

Formations `nagi05_06` (scene `0x01AE0006`) and `nagi05_50` (`0x01AE0032`) field five targetable urns at battle
slots 20..24: slot 20 is `m202` (the real Magic Urn) and slots 21..24 are `m255` copies. `AtelBattleSetUp` points every
battle ctrl work's storage 1 at the same `ATEL_WORKS` (`0x01134570`), so the formation and monster scripts share
storage 1: **pick** at `+0x24`, **outcome** at `+0x28`.

- `m202` handler `e2` (signal `0x3d`, k=0, on the urn's own turn) rolls `pick = Random16() % 5` once per battle into
  storage1+0x24 (`m202` worker1 `v0` = `m255` worker0 `v4`). Before the roll the memory keeps its prior value, and the
  game's own hit scripts read that same memory; the helper reads it live and never guesses.
- On a first hit, `m255` `e3` compares the shared pick with its slot index (slot 21 checks `pick == 1`, ..., 24 checks
  `pick == 4`) and `m202` `e3` checks `pick == 0`: the matching urn (slot **20 + pick**) is the guaranteed Wrong!
  trap. The other urns give Bingo! 75% of the time (the real urn pays the rare prize table: Elixir / Stamina Tablet /
  Phoenix Down). A second hit on an urn already hit is always Wrong!.
- **Right urn:** the real urn, slot 20, when `pick != 0`; when `pick == 0` the real urn itself is the trap, so the
  lowest living un-hit copy (21..24) is right. Once the right urn has been hit it is spent (a second hit is always
  Wrong!): on `pick != 0` the badge clears and does not move to a copy (only the real urn pays the rare prize
  table); on `pick == 0` it moves to the next un-hit copy. A pick outside 0..4, every non-trap urn already hit, or
  no living right urn shows nothing.

The mod uses mod API 46: `ffxu.state.magic_urn` (`known`, `scene`, `pick`, `outcome`, `hit_mask`, read-only) and the
`magic_urn` event, which fires only when the read changes (see `docs/modding.md`). It is entirely event-driven: no `update` or
`frame` handler, so it costs 0 B of GC a frame while waiting.
