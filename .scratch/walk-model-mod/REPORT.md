ready ecdc681a4

# B483 walk-model-mod

## Research
- Worker 0's e0 sets the leader (`SetModel`, `SetPartyIndex`, `SetPlayer`). The census found 546 `SetPlayer` calls; 190 set c001 and 17 set c101. Other leaders are rare (bvyt0900 Yuna, the airship, lchb0601).
- Changing the game's model is unsafe:
  - the motions belong to one character;
  - scripts address the worker;
  - the party index is saved;
  - 330 entries re-use the worker.
- Notes: `research/`.

## Design
- The swap is drawing only, through the canonical rig (the same path the outfits use). The game, its scripts and saves never change.
- Only c001/c101 leaders are swapped. Never in battle or blitzball.
- In a cutscene, the first camera cut after control is lost puts Tidus back. The choice returns with control.
- The model is drawn only once it is ready.
- Bundled mod "Walking model": Tidus to Rikku plus outfits.
- Cloth chains that don't map hang (`UnmappedClothSpecs`), which fixes Rikku's strips.

## API 38
- `ffxu.field.set_leader_model(id[, outfit])`: costs 4. Strings are cut to 32 letters. Unknown names return `false, why`; non-strings throw.
- `ffxu.field.leader_model()`: costs 2. Returns `{id, outfit, story_model, shown_model, status}`.
- `ffxu.field.members()`.
- Event `leader_changed`.
- The last caller holds the choice; it goes when that mod stops.
- Documented in `docs/modding.md`. Tests: `ModdingApi38Tests`, `WalkModelTests`.

## Checks
- `unity.sh check`: `FFXU compile ok`.
- EditMode filter + `ClothSide`: `total=365 passed=362 failed=0 skipped=3`.
- x-left walk: PASS (`logs/live-walk7.log`).
  - Yuna, Auron, Rikku and Yuna-wedding, in Classic, Remastered and HD.
  - Room 70→17 keeps the choice; mod-off brings back Tidus.
- x-left cutscene, devsave 71: PASS, "159 scene frames (0 with a leader)… then drawn as c003 with control".
  - This is weak: no leader is flagged during the scene.
  - Saves 6 and 15 give control at once; save 72 takes more than 240 s.

## Pictures
- `shots/walk/` (14)
- `shots/cutscene/`

## Cost
Exclusive run, Auron vs none, devsave 7:

| | mean | p95 | p99 |
|---|---|---|---|
| Main thread | +0.39 ms | +0.22 ms | +0.29 ms |
| Render thread | flat | flat | flat |
| GPU | +0.23 ms | +0.11 ms | +0.04 ms |

## Follow-ups
- `SyncModelBoundsRegistry` for swapped models.
- FFX-2 outfits weren't tested live.
- Hidden-parts mask for cross swaps.
- Hair.0 on foreign motions.
- A cutscene save that flags the leader.

## Owner check
Esc › Mods › Walking model: pick Yuna, Auron or Rikku, then walk in Besaid in both looks, Remastered HD included. Feet should be on the ground, and Rikku's strips should hang. Change rooms and the choice stays. Start a cutscene: Tidus comes back at the first camera cut, and the choice returns when you have control. Turn the mod off: Tidus comes back.
