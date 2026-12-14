# B371 map-fog: the game's fog of war on FFXU's minimap and map (inside Sin, Omega Ruins, ...)

Owner request 2026-12-15 (also report 2150, build 179): "fog of war effect for discovering map inside sin and in
omega ruins (also other places that have that effect on the minimap if there are any)". FFXU draws its own minimap
and Esc-menu map (`Runtime/Map/`, B12 and later) and shows the whole room; the game's own minimap hides the parts
you haven't walked in some rooms. Bring that back, in FFXU's look.

## What is known (read-only sources: `upstream/ffx-rust`, ff33 notes)

- The game's guide (minimap) object has a fog bitmap pointer at `+0x70` (`ffx-field/src/guide.rs`, `object::FOG`):
  64 x 64 bits (0x200 bytes), non-null only where the fog is kept. `Guide_RevealFog(guide, x, z)` (`0x0091f420`)
  sets the 13 cells of a radius-2 diamond around the player's cell each field frame; cell =
  `((x - ox*10) / 40, (oz*10 - z) / 40)` with `ox`, `oz` the minimap model's `+0x90`, `+0xa8`, clamped 0..63.
- `rcbgGuideSetWalkFog` (`0x0091ce50`): only on maps **0x246, 0x248, 0x24e, 0x24f** does the guide keep fog; its
  bitmap points into that map's 0x200 bytes of the saved walk maps (`MsGetSaveWalkMap`, `0x00785400`), so what you
  have seen is saved with the game. Find which rooms those are (expect Sin's interior and the Omega Ruins) and say
  whether any other room has fog by another path; the owner asked for every place that has the effect.
- `ffx-hook/src/minimap.rs` shows how a renderer that draws its own minimap keeps the game's reveal running (the
  game's fog pass off, `Guide_RevealFog` still called). Check FFXU does the same, so the bits keep filling while our
  minimap is shown, and still fill when it is hidden.
- The game's own draw: `rcbgGuideUpdateWalk` masks the unwalked mesh (`guide_update.rs` around "the fog of the
  unwalked").

## Do

1. Native (read-only, bounds-checked, no game): expose the current guide's fog bitmap (or null) and its cell
   transform per frame, only when it changed (a generation counter), no per-frame copy of 512 bytes when unchanged.
2. Minimap and Esc map: hide what is not revealed, in both looks. Remastered: a soft edge (blurred mask, a slight
   veil, not hard 40-unit squares); Classic: as close to the game's own as possible. Markers in unrevealed cells
   follow the game (check what it does with them). The player's own spot is always shown.
3. Rooms without fog are unchanged (no cost, no mask pass). Fog survives save/load because it lives in the save.
4. A Settings toggle (Map › Fog of war, default on) for players who want the whole map; Lua: `ffxu.map` read of
   "revealed share" if cheap.
5. Tests that fail first: cell transform against the native formula, mask from a known bitmap, no-fog rooms skip the
   pass, toggle off shows all.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Map|Minimap|Fog"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/map-fog`, developer saves only (find ones in or near Sin and the
  Omega Ruins; else Room Graph warp): walk a little, pictures of minimap and Esc map before/after walking, both
  looks; save, reload, still revealed. Look at the pictures yourself.
- Cost: main + GPU in a fog room and a no-fog room (mean + p95).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/map-fog tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- Forced-direction waterfall marks (separate item); changing what the game reveals or saves.
