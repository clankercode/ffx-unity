land with follow-ups 491ad103f

# Review B483 walk-model-mod (Opus, high; review-and-fix)

## Summary

- **Branch:** `lane/walk-model-mod`. The lane was ready at ecdc681a4 (report ff191f95b).
- **Merge:** `ffxu-dev` is merged in (535ecfdf2). `CurrentApi` stays 40. The lane's functions are documented as API 38 in `docs/modding.md`, in order before 39 and 40. No test pins 38. The bundled mod asks for `api = 38`.
- **Fixes:** three, one commit each, each with a test that failed first.
- **Live check:** the walk self-test passed again on x-left after the fixes, and I looked at the pictures.

## Findings and fixes

### F1 (fixed, 13e3029ea): no invisible leader when the story takes Tidus back

**Bug:**
- A room entered with the walker never builds an instance of the story's own Tidus.
- At the cut that hands the leader back, the game's model wasn't ready. The leader's slot showed an empty node, so the leader was invisible for a frame or more. The same happened on "mod off" and on a failed walker.

**Fix:**
- `HoldWalker` keeps the walker drawn, with status `loading`, until the story's model is posed and waiting. The cap is `WalkModel.MaxHandBackFrames` = 90 frames. The rule is `WalkModel.KeepsWalker`.
- When control is lost while the walker is shown (a talk, a chest, a scene starting), `StageStory` gets the story's Tidus ready ahead of the cut.
- A change of choice now keeps any walker until the next one is ready (`IsWalkerOf`), not only the same model.

**Tests:** `TheWalkerStaysUntilTheStorysLeaderIsPosed` and `AChangeOfChoiceKeepsAnyWalkerUntilTheNextIsReady`.

### F2 (fixed, d06e07276): outfits walked on Tidus count as another character

**Bug:**
- `IsCrossCharacter` compared model ids. Yuna's wedding dress (c043/c121), her FFX-2 models, and Rikku's FFX-2 models walked on c001/c101 counted as "same character".
- Because of that they:
  - got no hidden-parts or hair handling for a foreign rig;
  - did not get the `UnmappedClothSpecs` hang;
  - could show a one-frame Tidus between outfit changes.

**Fix:**
- `WalkModel.CharacterOf` maps an outfit model to its member's character.
- Outfits on their own member still count as the same character, so the existing wedding and FFX-2 outfit swaps don't change.

**Test:** `CrossCharacterIsTwoDifferentPartyModels` is extended.

### F3 (fixed, 491ad103f): mini-games draw the story's leader

**Bug:** only battle and blitzball were gated. The walker was drawn during mini-games: the Jecht Shot, chocobo and the other timed games, the conveyor, the lightning dodge, the booster maps and the Sin chase.

**Fix:**
- `WalkModel.IsMinigame` reads the low byte of `MinigameState()`. It is read only while a choice is made, so it costs nothing when the mod is off.
- `Gate.Step(..., minigame)` turns the walker off. The new status is `"minigame"`. The mod's WHY table and `docs/modding.md` are updated.

**Test:** `MinigamesDrawTheStorysLeaderAndKeepTheGate`.

## The seven checks

1. **Drawing only: confirmed.**
   - Every write the lane makes goes to FFXU's own state: `WalkModel` statics, `StateView3D` `_walk*` fields, the actor pool and staging, and cloth specs.
   - There are no game memory, worker, party-index, script or save writes.
   - The self-test's `mod.toml` write goes only to its scratch copy of the mod.
   - A save made with a swap on loads as a normal Tidus, because nothing is saved.
2. **Where it applies.**
   - Only c001/c101 leaders are swapped (`IsSwappableLeader`).
   - Battle and blitzball are off, and mini-games are now off too (F3).
   - The airship (hiku2100) and the rare non-Tidus leader rooms (bvyt0900 Yuna, lchb0601) have a non-Tidus leader, so they report `story` and draw the game's own model.
   - Room change keeps the choice (self-test: room 70 → 17).
   - Mod stop, error, reload or turning it off: `Stop()`, which `Fail()` also calls, runs `StopApi38`, and that resets the choice when its owner stops. Since F1, Tidus comes back without an empty frame.
   - Mod off is an early return: `!chosen && previous == ""`.
3. **Cutscenes.**
   - The rule: the first camera cut in the same room after control is lost turns the walker off. Control coming back turns it on again.
   - A talk with no cut keeps the walker in a close-up. This is by design and documented. With F1, Tidus is now staged during the talk, so a later cut shows no empty frame.
   - A cut while control is still on doesn't turn the walker off, so it can't flicker.
   - I found no devsave that flags a leader during a scene; devsave 71 has none. This stays a follow-up.
4. **Lua API 38: consistent with the rest of the API.**
   - Costs: `leader_model` 2, `set_leader_model` 4, `members` 8.
   - Strings are clipped to 32 characters.
   - Wrong types throw. Unknown members or outfits return `false, why`.
   - Every table returned is read-only.
   - `leader_changed` fires only while some mod handles it.
   - The last caller holds the choice, and it goes when that mod stops.
5. **Cloth.**
   - `UnmappedClothSpecs` is used only when the walker is a foreign rig, at attach time.
   - The wedding and FFX-2 outfits worn by their own member still map their cloth as before, so the census path doesn't change.
   - With F2, outfits worn by Tidus hang their unmapped chains. The live run shows Rikku HD's strips hanging.
6. **Cost and allocation.**
   - With the mod off: an early return, 0 B, about 0 ms.
   - With the mod on: no LINQ and no closures per tick. Pool keys and canonical-swap lookups are cached.
   - Nit: `DrainStaging` allocates a List only while something is staging. This code was already there.
   - The lane's +0.39 ms mean (Auron) is the cost of posing a retargeted cross-character model plus its cloth. I didn't measure it again; the fixes add no per-frame work beyond a few dictionary lookups.
7. **Model ready.**
   - On a switch: the new model is drawn only once posed. Until then the last walker (F1) or the game's model stays.
   - On room load and hand-back: an empty or invisible leader was possible here, and F1 fixed it.
   - I didn't see a T-pose anywhere.

## Checks

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "WalkModel|ModdingApi38|ModdingApi|Modding|ClothSide|Retarget|WeddingOutfit|ModelDetail|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests"`: total 415, passed 412, failed 0, skipped 3.
- Mono player built from 491ad103f. Walk self-test on x-left: `--selftest-walk-model=walk --devsave=7 --mods --assume-focus`.
  - Result: PASS on 12 model/look runs (Yuna, Auron, Rikku and Yuna-wedding in Classic, Remastered and Remastered HD), room 70 → 17, and mod off.
  - Log scan: 0 errors.
- I looked at the pictures: the wedding dress, Rikku in all three looks (strips hang in HD), Auron in room 17, and Tidus back with the mod off. Feet are on the ground.
- Pictures and contact sheets are in `review/shots/` and `review/sheet*.png`.
- x-left folder removed (`xleft.sh clean --all`). The re-saved Settings assets were restored.

## Follow-ups

- **Two mods:** if mod A's choice is overridden by mod B and B then stops, A's choice is lost (`WalkModel.Reset`). A choice stack per mod would fix this.
- **Cutscene check:** a cutscene devsave that flags the leader during the scene would make the cut rule a real live check.
- **Cost:** measure again with an outfit walker on Tidus. After F2 it gets the cross-character path: hidden parts and the hang.
- **The lane's own follow-ups:**
  - `SyncModelBoundsRegistry` for swapped models;
  - the FFX-2 outfits weren't tested live (no x2 archive on the box);
  - a hidden-parts mask for cross swaps;
  - Hair.0 on foreign motions.
- **Nit:** the `DrainStaging` list is allocated while staging.

## Owner check

**Walking model (B483):**

1. In Esc › Mods › Walking model, pick Yuna, Auron or Rikku, or Yuna's wedding dress.
2. Walk in Besaid in Classic, Remastered and Remastered HD. Feet should be on the ground and Rikku's strips should hang.
3. Change rooms: the choice stays.
4. Talk to someone, then let a cutscene start. At the first camera cut Tidus comes back with no blank frame, and the choice returns when you have control.
5. In battle, blitzball and mini-games (the Jecht Shot, chocobo races, the lightning dodge), you see Tidus.
6. Turn the mod off: Tidus comes back at once, never invisible.
