# B482 battle-outfit-models: HD models for every outfit in battle (Remastered), and every swap holds its weapon

Owner reports, build 216, Remastered (one Classic). Read only their text, screenshots and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-16j/reports/2026-12-16_1944_omeg00_a/` (Omega Ruins battle, ×2): "Rikku FFX-2 model doesn't
   hold the equiped weapon. she does have her shield tho." Screenshot: both hands empty, the shield on her forearm.
2. `.scratch/owner-2026-12-16j/reports/2026-12-16_1946_omeg00_a/` (same battle): "Yuna's ffx-2 model hands appear to
   have the left hand not properly aligned. it looks like 5cm too close to her body. seems to be the right pose but
   not actually gripping the pole. her left hand seems okay." (The owner names "left" twice; read the screenshot and
   check both hands: one is in a grip pose a few cm off the staff.)
3. `.scratch/owner-2026-12-16j/reports/2026-12-16_1947_omeg00_a/`: "Also, if we're going to use Yuna's high-poly
   wedding dress in battle when remastered is on, we should use her high poly model in battle for all outfits when
   remastered is on. Same for rikku".
4. `.scratch/owner-2026-12-16j/reports/2026-12-16_1948_omeg00_a/`: "It's good that we have her wedding dress model in
   high poly in battle, looks a lot better than the low poly version." (Keep that.)

## What is known

- `Runtime/Look/ModelDetail/ModelDetailSettings.cs`: `HighDetailFieldEnabled` is "Remastered only; never in battle"
  (owner decision on B90/B116, 2026-12-06: high-detail field models experimental, never in battle). The owner now asks
  for HD in battle for Yuna and Rikku in every outfit, as the wedding dress already does (B439). Decide whether it is
  per character or for everyone; the owner named Yuna and Rikku; do those two and report what it would take for the
  rest (cost, battle-only anims, weapons), but don't switch the others on.
- Weapons and grips: B438 costume-cloth (9d93a245a) added `RetargetFingers` and weapon grips for canonical swaps
  (`Runtime/Animation/RetargetRig.cs`, `RetargetRigView.cs`, `StateView3D.cs`); B108 weapon-group; B191 battle-models.
  Rikku's FFX-2 swap shows the shield (an outfit part) but not the equipped weapon: the weapon may not be attached to
  the swap's hand socket at all.
- B481 heeled-feet (queued) owns feet/soles; B469 wedding-dress-cloth (running) owns the dress cloth.

## Do

1. In Remastered, battle uses the HD model for Yuna and Rikku in every outfit (FFX, FFX-2, wedding), with the same
   anims, effects, outlines, shadows, death/KO and summon handling as now; Classic unchanged.
2. Every swap holds its equipped weapon: the weapon attaches to the swap's hand socket and the grip closes on it
   (both hands for staves). Fix the class for all swaps and weapons (a census: character × outfit × weapon class, socket
   found, hand-to-weapon distance in the grip pose).
3. Tests that fail first: a swap with no weapon socket still gets the weapon; the grip-pose hand is within a small
   distance of the weapon's grip line.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Retarget|WeddingOutfit|ModelDetail|Weapon|BattleModel|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-outfit-models`, developer saves only: a battle with Yuna and
  Rikku in each outfit, close pictures of the hands and weapons, both looks; battle cost (main, GPU, mean and p95)
  against HEAD; sweep `7 15 27`.

## Not this lane

- Feet (B481), the dress cloth (B469).
