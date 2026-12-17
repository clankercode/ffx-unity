# B514 walk-model-yuna: Yuna as the walking model moves like Yuna, her hair moves, her dress stays above the floor

Owner reports, build 229, airship. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17d/reports/2026-12-17_1607_hiku19/`: "Yuna when used as a character in the overworld stands quite masculinely. Does she
   stand like this when we play as her in the via purifico? I think she has different body/running animations there.
   If so, we should swap in those running animations when using female character models. (Also, there might be
   running animations we can use from ffx-2 also if we need)"
2. `.scratch/owner-2026-12-17d/reports/2026-12-17_1611_ssbt03/` (left: the game's Yuna, right: the walking model with her wedding model): "re yuna's
   gait / idle leg positions". `.scratch/owner-2026-12-17d/reports/2026-12-17_1612_ssbt03/`: "Much harder to tell from behind (arm angles and hand
   positions are the only thing that really give it away)."
3. `.scratch/owner-2026-12-17d/reports/2026-12-17_1615_ssbt03/`: "yuna's hair, when she's using the yuna wedding dress skin, doesn't really act like
   hair. did we add hair physics to it? we should make it work for these models wherever they're used."
4. `.scratch/owner-2026-12-17d/reports/2026-12-17_1617_hiku02/` (2D room): "in 2d rooms, yuna's dress hangs down below the floor. Is it possible to
   let it be obscured by the invisible floor similarly to if the floor were a normal visible mesh? If it also
   physically works basically the same as a normal floor, that'll bode well for if/when we add physics to the dress
   so that the tail of it collides with the ground and trails along behind her."

## Added report (2026-12-17 16:25, build 229, Remastered, ×1.5)

`.scratch/owner-2026-12-17d/reports/2026-12-17_1625_hiku20/` (Airship cabin, field, wedding-dress Yuna leading):
"yuna's wedding dress can get kinda screwy when running against a wall. maybe using her other animations will
help". The screenshot shows the dress's back hem streaming out behind her in one long sheet while she runs into the
side wall. Check the cloth while the leader runs against a wall (body blocked, run animation still playing): the
cloth must follow the body's real motion, not the animation's intended travel, and stay draped. Include this case in
the census and a live picture.

## What is known

- Walking model: B483 walk-model-mod (`Runtime/WalkModel.cs`), B439 yuna-wedding-outfit, B469 wedding-dress-cloth.
  The walking model plays the leader's (Tidus's) animations on Yuna's mesh.
- Yuna is playable in the Via Purifico with her own field set; FFX-2 has female sets too (B302 x2-models).
- Hair: B442 hair-motion, B245 hair-rebuild (`Runtime/Look/Hair/`); hair specs may be keyed by the character, not the
  mesh in use.
- 2D rooms: the floor is the walk mesh only (no drawn floor), so nothing hides what goes below it.

## Do

1. **Animations:** when the walking model is a different character, play that character's own field set (Yuna's
   Via Purifico set; else an FFX-2 set) mapped to the same moves (idle, walk, run, turn), with the leader's timing.
   The class: every walking-model pick uses its own character's set when one exists.
2. **Hair:** hair physics follows the mesh in use, so every model with hair specs gets them wherever it is shown.
3. **2D floor:** in 2D rooms, an invisible depth-only floor from the walk mesh hides what goes below it, and cloth
   collides with it (a plane/mesh collider the cloth already understands).
4. Tests that fail first for each.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "WalkModel|Hair|PartyHair|Cloth|Costume|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (real class names) and `python3 -I tools/check-test-filter.py`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/walk-model-yuna`, developer saves only: 60 fps clips of
  idle/walk/run front and back (before/after), the hair moving, a 2D room with the dress; cost; sweep `7 15 27`.

## Not this lane

- FFX-2 Yuna's own hair/skirt faults: B507 x2-yuna.
