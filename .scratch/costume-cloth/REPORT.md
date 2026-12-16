ready 36572bb9e

# B438 costume-cloth: report

**Item 1, Kimahri beard seam (64c5c5d9a).** Card cores drew after SSAO and were missing from the depth-normals
prepass. Now every card core draws before SSAO and has a depth-normals pass (class fix for all hair/fur cards).
HairCardSsaoTests 3/3, all failed first. Pictures: shots/kw3-after (azit03), shots/kc-after (devsave 7 battle).

**Items 2, 4-5: Rikku scarf, wedding feathers (c1ba8d484).** One rule set for every outfit chain. A chain stays on
its bind-pose side of the legs and arms, and authored-out chains spring and collide. Cloth runs in 120 Hz substeps
on game time. ClothSideTests 3/3, all failed first. Clip: shots/clips/rikku-60fps.mp4 (FFX-2 Rikku, battle 34).

**Item 3, FFX-2 Yuna skirt.** Already cloth (6 chains, #302). No change.

**Item 6, battle hands (9d3fc53f2).** New RetargetFingers: every canonical swap pairs finger chains with the game's
by knuckle, then down the chain, and turns them with the game's finger bones. Covers wedding and FFX-2 models.
RetargetFingersTests 2/2, both failed first. Pictures: shots/bat-wedding-before vs bat-wedding-fingers (hand-r grips the staff), bat-x2-after.

**Item 7, heeled feet: not fixed.** soleGap in kami00: wedding −0.051, stock −0.014, so the heels are on the
ground (shots/bat-wedding-feet). The owner's nagi00_a float did not reproduce, and I found no Calm Lands battle
id. Follow-up: a nagi00_a repro, then sole anchoring in RetargetRig.Build.

**Checks.**
- `unity.sh check` ok at 36572bb9e.
- Filtered EditMode (Cloth|Hair|ModelDetail|WeddingOutfit|Drape|Retarget|…): 330 total, 305 passed, 0 failed,
  25 skipped.
- Sweep 7 15 27: 3/3 exact.

**Cost.** x-left `--exclusive` battle bench, devsave 7, battle 8,0,4, Kimahri, Remastered. Other GPU users 0.6%.
- Build 213 (before this lane): GPU 3.42/4.38/4.56 ms, main work 4.59 ms, 567 draws.
- This lane: GPU 3.47/4.46/4.61 ms, main work 4.65 ms, 586 draws.
- GPU times are mean/p95/p99. The difference is about +0.05 ms, from the card-core prepass.
- Finger pose time: wedding 0.714 → 0.691 ms (flat).

**Why C#, not Lua.** Retarget, rig and cloth run in the per-frame C# pose batch on native arrays, beside the
SSAO render features. The Lua API has no hook there, and one would put Lua on the hot path.

**Follow-ups.**
- bvyt11 (Tidus shorts, sphere glow) is not done.
- FFX-2 Yuna walking clip: `--md-walk` follows the leader (Tidus), missing Yuna; needs Yuna leading.
- Model-detail clip frames are upside down (mp4s flipped at encode).
