# B589 hd-rikku-ragdoll: Rikku's HD model when she is KO'd: neck and hair pull apart, blue ribbons stiff

Owner reports, build 281, Remastered, ×2, Calm Lands arena battle (Abaddon), Rikku on her HD model. Read only their
text, screenshots and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-22a/reports/2026-12-22_0211_nagi00_a/` (`nagi00_a`, Rikku KO'd): "when rikku dies in
   battle (and not sure if this is her high poly model or not), but her ribbons are static and should be fabric
   instead." The screenshot shows her lying face down with the two long blue ribbons standing straight up in a V.
2. `.scratch/owner-2026-12-22a/reports/2026-12-22_0213_nagi00_a/`: "looks like rikku is the high poly model atm.
   might explain the ribbons when she's KO'd. Also her face and hair can get a little messed up when ragdolling I
   think."
3. `.scratch/owner-2026-12-22a/reports/2026-12-22_0214_nagi00_a/` (free camera close-up): "this is what i mean about
   her hair/face getting messed up". The screenshot shows the face pulled down away from the neck, the hair mass
   still where the skull was.
4. `.scratch/owner-2026-12-22a/reports/2026-12-22_0216_nagi00_a/` (free camera close-up from behind): "yep her chin
   is way too far from her neck and her hair is the wrong angle for her head".

## What is known

- Ragdolls: `Runtime/Battle/Ragdolls/` (R5, B345 ragdoll-float, B425 ko-body, B519 ko-body-stays). `RagdollPlan`
  merges bones into bodies; a head is "a last body that hangs straight off the trunk". The player log of report 4
  says `c007#8 (battler 6) falls ...: 13 bodies, size 16.5`.
- Cloth on a ragdoll: `Runtime/Animation/ClothChains.cs` (B577 added the ragdoll scarf speed cap and sleep;
  `ClothChains.cs` ~line 497 names Rikku's two blue strips, c007 bones 32-37 and 64-69). B483 hangs cloth on bones
  no rig-map chain names. On the HD model the strips may not be driven at all once ragdolled, or may be pinned to a
  body the ragdoll doesn't move, so they keep the pose they had when she fell.
- HD models: B158 hd-faces, B198 hair-roots, B225 hair-blend, B245 hair-rebuild, B482 battle-outfit-models, B507
  x2-yuna. HD faces and hair ride their own bones/rebuilt skin, which the ragdoll's bodies may not carry (the face
  follows one bone set, the hair another, the neck a third).

## Do

1. Reproduce on a developer save with Rikku in the party, HD model on (battle on a flat arena such as the Calm Lands;
   `--battle=` for a quick KO), Remastered, at ×1 and ×2. Take close pictures from the free camera like the owner's.
2. Face and hair: make every HD part (face, hair, hair cards, eyes, lashes) follow the same ragdoll body as the skull
   it belongs to, so nothing tears from the neck. Fix the class: every party member's HD model (Tidus, Yuna, Wakka,
   Lulu, Kimahri, Auron, Rikku, and the FFX-2 models) through one rule, with a census test that fails if any HD
   part's bone is not carried by a body.
3. Ribbons: Rikku's blue strips (and any other HD cloth) keep simulating as cloth while ragdolled, hanging and
   settling on the ground with the body, never frozen in the fall's pose. A test that fails if a cloth chain on a
   ragdolled HD model stops stepping before it rests.
4. Check the standard (non-HD) models don't change.

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, then
  `tools/unity.sh test EditMode "<filter>"` (Ragdoll|ClothChain|your new tests).
- Live: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hd-rikku-ragdoll` on x-left, developer saves only, close-up pictures
  before and after of Rikku and two other HD members KO'd, plus a 60 fps clip of a fall. Look at them yourself.
- Cost: main-thread work with ragdolls up, before and after.

Runner: Opus high (pictures and physics).
