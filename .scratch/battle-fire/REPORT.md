ready 4c0aaf58

# B178 battle-fire: Remastered weapon fire in battle

Lane commits on `lane/battle-fire`:

- 2f7353c5: census self-test and Firestrike set-up. This adds a native `--give-firestrike` gate that works only inside
  a self-test, and the C# census.
- 7ced2203: weapon fire follows only shown weapons, in two kinds (blade and gear).
- 7260dd77: a weapon-fire cost window in the census self-test.
- 924f08a7: a blade's fire run is clipped to the weapon's shown box.
- b9d77e6e: a one-plume flame's base stays on its weapon.
- 9ab7dcbf: merge of ffxu-dev (B188, B190).
- 4c0aaf58: merge of ffxu-dev (B181 battle-visuals-2, B185 hair), with checks rerun on the merged tree.
- 88e43890: fixes from the Opus-high review (`.scratch/battle-fire/REVIEW.md`, verdict "fix first"):
  - Must-fix 1 and 2.
  - Should-fix 3 to 6.
  - Nits 7, 8, 9, 11 and 13. Nit 10 is handled by the new cost run below.
  - Nit 12 is left. Its cost is in the measurement below.

## What the fire detector takes as fire in battle (task 1)

The census self-test is `--selftest-torch-bob=DIR --torch-bob-weapon-shots=N`. It writes `DIR/weapon-census.txt` and
logs:

- Every fire draw, with its owner word, character slot, vertex count, unset and origin vertices, and bounds.
- Every held weapon actor, with its holder, bone, model, hidden layer, shown flag, shown bounds and elongation.
- Each character's weapon-fire placement: kept and rejected vertices, miss reason, kind, half length, and whether the
  character is taken.
- Every placed flame, with its distance outside its weapon's shown box.

The census ran on Mi'ihen battles:

- Devsave 32, with `--party=000205ff01030406` (Tidus, Auron and Lulu, plus reserves).
- Firestrike given to 0, 2 and 5 with `--give-firestrike=0,2,5`.
- Battles `--battle=18,0,1`, `18,0,2`, `18,0,5` and `18,1,3`. 18,1,3 is the Dual Horn.

In those battles the Remastered battle fire takes only Firestrike's weapon fire: part 0x3c, owner kind 5
(`EffectReplacements.KindWeaponFire`). Nothing else in battle is replaced:

- The still-flame detector for torches and braziers runs only in the field.
- Spell fire, monster breath and Lulu's doll sparks are not taken, because their owner word is not kind 5.
- Lulu's "moogle fire bits" are Firestrike on her doll (gear), not the moogle effect itself.

Five causes put flames in the wrong place. Each is a class that applies to all weapons:

1. **Unset or placeholder vertices counted as fire.**
   - The capture's draws carry placeholder vertices: some have a colour out of range, others are points the decode
     moved to exactly the origin.
   - These stretched the fire's bounds and its main axis toward the battle origin. The blade rule then spread plumes
     along that false line, which put flames on Tidus's head, in the grass, beside Lulu, and off Auron's blade.
   - Census before: 44 (18,0,1) and 29 (18,0,2) unset or origin vertices in fire draws.
2. **A hidden weapon still placed a flame.**
   - A weapon the camera culls stays posed on `StateView3D.HiddenLayer` (31) for its CTB portrait. With no shown
     weapon, the tracker fell back to the character's root.
   - Auron behind the camera put a plume in front of the Dual Horn's face (owner report 2233).
   - Census before, 18,0,2: 2 hidden weapons placed flames.
3. **Trailing sprites overshot the blade.** Mid-swing the classic sprites trail the blade, so the run passed the tip.
   After causes 1 and 2 were fixed, the run still overshot by up to 5.3 units (18,0,5).
4. **Armour took the fire** (review must-fix 1).
   - Shields and forearm pieces (w066..w098) are held weapon actors too. The tracker chose the actor nearest the
     fire's mean, which was often a forearm piece by the grip.
   - The result was one plume on the arm while the sword's sprites were skipped.
   - Census: armour held the fire 1 to 2 times per battle (after2 and after3 runs).
5. **A blade whose run missed became a bonfire** (review must-fix 2).
   - The blade turned into a large compact plume beside the blade. Flames were 2.6 to 3.8 units off the weapon.
   - The kind flipped between blade and gear across shots, which restarted the flame's smoothing each time.

Flames outside their weapon's box before the fixes, per battle:

| battle | max (units) | p95 (units) |
| --- | --- | --- |
| 18,0,1 | 58 | 26 |
| 18,0,2 | 3128 | 1.6 |
| 18,0,5 | 452 | 449 |
| 18,1,3 | 32.6 | 11.8 |

## The rule (task 2), with a census

- **Real still flames** (field torches, braziers) stay Remastered and unchanged. The weapon tracker runs only in battle.
- **Weapon and gear fire** (Firestrike) is Remastered only when it can follow its weapon exactly:
  - It is placed in the weapon Transform's own space every drawn frame (60/90/144 fps), so there are no 30 Hz steps.
  - It uses only drawn vertices, never the origin, inside the weapon's reach box.
  - The weapon must be shown, must not be armour, and must hold the most fire points of the character's weapons.
  - Otherwise the character keeps the game's own sprites (`TakenMask`). There is never both and never neither. A
    character whose fire is drawn but not placed is dropped at once.
  - When the mask changes, the effect build rebuilds, so a paused frame cannot keep sprites skipped with no flame.
- **Two kinds**, set by the weapon mesh's elongation only (`BladeElongation = 2.5`):
  - **Blade** (swords, staves, spears) burns along the measured line: up to 4 plumes from grip to tip, clipped to the
    shown blade. A short run is one small blade plume. If a run misses the blade, the settled flame is kept, or none
    is placed.
  - **Gear** (Lulu's dolls, Wakka's ball, Rikku's claws) gets one plume, with its base kept on the gear.
- **Default:** both kinds are Remastered. `--weapon-fire=blade,gear|blade|gear|none` and the Lua key
  `ffxu.fire.tune{blade_fire=, gear_fire=}` choose per kind. `none` or `classic` gives the game's own sprites.

### Census after (88e43890, x-left, 6 held shots per battle, both looks)

| battle | flames | > 1 u out | max out | p95 out | unset/origin left out | hidden weapons | armour-held | kind flips |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 18,0,1 | 39 | 0 | 0.05 | 0.00 | 61 | 0 | 0 | 0 |
| 18,0,2 | 45 | 0 | 0.25 | 0.00 | 0 | 0 | 0 | 0 |
| 18,0,5 | 52 | 0 | 0.58 | 0.03 | 0 | 0 | 0 | 0 |
| 18,1,3 (Dual Horn) | 37 | 0 | 0.00 | 0.00 | 0 | 4 (no flame) | 0 | 0 |

Before the fixes, flames reached up to 58 / 3128 / 452 / 32.6 units outside their weapon in these four battles.

Misses kept the game's own sprites, 13 of 68 character-shots in total:

- **NoWeapon (7).** Lulu's doll was thrown (`holder=-1`), so the only weapon actor she still held was armour (w090).
  Before the fix, that armour took the fire.
- **TooFewPoints and OffWeapon (6).** The sprites trailed the blade mid-swing.

## Per owner report

### 2026-12-09_2002_mihn00_a and _a_2: flame on Tidus's head, flames in the grass

- **Cause:**
  - Causes 1 and 2 above. Placeholder and origin vertices stretched the fire toward the battle origin (the grass).
  - With no shown weapon actor, the fire was placed on the character's root (the head).
- **Fix:**
  - `WeaponFireTracker.cs:465-468`: `Drawn` rejects unset colours, invalid points, NaN and the exact origin.
  - `WeaponFireTracker.cs:183-186`: only points inside the weapon's reach box count.
  - `WeaponFireTracker.cs:563-590`: `FindWeapon` uses only held, shown, non-armour weapons, never the character's
    root.
  - `WeaponFireTracker.cs:157`: a miss drops the flame.
- **Pictures:**
  - Before: `.scratch/battle-fire/pics/shots-before-1801/shot-0{0..5}-remastered.png`.
  - After: `.scratch/battle-fire/pics/shots-after4-1801/shot-0{0..5}-{remastered,classic}.png`.
- **Checks:**
  - 18,0,1: max distance outside 58.08 → 0.05 units; p95 26.45 → 0.00.
  - 61 placeholder or origin vertices are now left out.
- **Tests:**
  - `WeaponFireIgnoresPlaceholderVerticesAtTheOrigin` now also covers a doll 3 units from the origin, with all 16
    origin points left out.
  - `WeaponFireChoosesTheBurningWeaponOfTwoAndNeverTheHead`.

### 2026-12-09_2010_mihn00_a: Lulu's moogle fire bits misplaced

- **Cause:**
  - The same unset and origin vertices stretched the doll's fire (cause 1).
  - The single plume sat on the centre of the trailing sprites, metres off the doll.
  - Once her doll was thrown, the fire went to her armour (w090), which is cause 4.
- **Fix:**
  - `WeaponFireTracker.cs:275`: the gear plume's base is clamped into the doll's shown box.
  - `WeaponFireTracker.cs:569`: armour is never the fire's weapon.
  - `WeaponFireTracker.cs:584`: the weapon whose box holds the most drawn fire points wins.
- **Pictures:**
  - Before: `.scratch/battle-fire/pics/shots-before-1802/shot-03-remastered.png`.
  - After: `.scratch/battle-fire/pics/shots-after4-1802/shot-03-remastered.png`. One plume is on the doll; the
    Classic look is beside it.
- **Checks:** 18,0,2: max distance outside 3128 → 0.25 units; armour-held 1 → 0.
- **Tests:**
  - `TheSwordHoldsItsFireNotAnArmourPieceByTheGrip`, with w090 and a small w040 piece.
  - `AOnePlumeBaseStaysOnItsWeapon`.
  - `AFireNotPlacedThisCaptureGivesItsSpritesBackAtOnce`.

### 2026-12-09_2225_mihn00_a: Auron's fire sword looks bad; weapon fire in general

- **Cause:**
  - The sword burned as 2-3 blobs along the false axis that the origin points made (cause 1).
  - Mid-swing the run overshot the tip (cause 3).
  - A run that missed the blade became a bonfire beside it (cause 5).
- **Fix (blade kind):**
  - `WeaponFireTracker.cs:216`: the kind comes from the mesh's elongation only.
  - `WeaponFireTracker.cs:240`: `ClipRun` clips the run to the shown blade.
  - `WeaponFireTracker.cs:249`: a miss keeps the settled blade flame.
  - `WeaponFireTracker.cs:372`: up to 4 thin plumes run from grip to tip, and a short run is one small plume.
  - `WeaponFireTracker.cs:221`: `TransformVector` keeps world lengths for a scaled weapon.
- **Choosing the game's own fire:** set it per kind with `--weapon-fire=gear` (blades Classic), or in Lua with
  `ffxu.fire.tune{blade_fire=false}`.
- **Pictures** (blade flame, then the game's own):
  - Attack: `.scratch/battle-fire/pics/shots-after4-1805/shot-0*-remastered.png` and `-classic.png`.
  - Overdrive (Bushido), Remastered: `.scratch/battle-fire/pics/od-after4-rem-sheet.jpg`, with frames in
    `od-after4-rem/`. Flames run along the blade during the slash.
  - Overdrive, Classic: `od-after-cla-sheet.jpg`.
  - Overdrive before: `od-before-rem-sheet.jpg`, one plume near the hilt.
- **Checks:**
  - 18,0,5: max distance outside 452 → 0.58 units; p95 449 → 0.03; kind flips 1 → 0.
  - The Overdrive run logged 0 exception or error lines.
- **Tests:**
  - `BladeFireRunsAlongTheBladeAndFollowsItEveryFrame`.
  - `ABladeRunMidSwingIsClippedToTheWeapon`.
  - `ABladeRunOffTheBladeNeverBecomesAPlumeBesideIt`.
  - `AShortBladeRunIsOneSmallPlumeOnTheBlade`.
  - `AScaledWeaponKeepsItsFireRunInWorldUnits`.

### 2026-12-09_2233_mihn00_b: Dual Horn (picture: a flame in front of its face)

- **Cause:** Auron's sword was culled behind the camera and posed only for his CTB portrait on layer 31. Its fire was
  still placed in the world, in front of the Dual Horn (cause 2).
- **About the report text:** the Encounter-counter health bar over the Scan result is not about fire and is not in
  this lane's brief. It is left for the lead.
- **Fix:**
  - `StateView3D.cs:2294`: `WeaponShown` returns false for an inactive or layer-31 weapon, or one with no shown part.
  - `WeaponFireTracker.cs:157`: a hidden weapon places nothing and is dropped.
  - `WeaponFireTracker.cs:357`: such a weapon is checked again every frame in `EmitSources`.
  - `EffectReplacements.cs:259`: only taken characters lose their sprites.
  - `FireRuntime.cs:462`: a mask change triggers a rebuild.
- **Pictures:**
  - Before: `.scratch/battle-fire/pics/shots-before-1813/shot-02-remastered.png`.
  - After: `.scratch/battle-fire/pics/shots-after4-1813/shot-02-remastered.png`. Nothing is in front of the Dual
    Horn; Tidus's blade and Lulu's doll burn on their weapons.
- **Checks:** 18,1,3: max distance outside 32.55 → 0.00 units. 4 hidden weapons were seen, and none placed a flame.
- **Test:** `WeaponFireNeverUsesTheCharacterWhenItsWeaponIsHidden`.

### Field torches unchanged

`.scratch/battle-fire/pics/torch-after/overview.png`, with `remastered.png`, `classic.png` and `summary.txt`. This is
the klyt01 brazier on devsave 17:

- It is still detected and drawn Remastered: 12 fires.
- Its base is steady: dY 0.00 to 0.55 units, the same as torch-bob.

## Checks

- **Unity,** on the merged tree 4c0aaf58:
  - `tools/unity.sh check`: compile ok.
  - `tools/unity.sh test EditMode "Battle|Fire|IntroFire|TorchBob|Modding"`: 350/350 passed, 0 failed (result XML).
    That includes the 6 new tests and the merged battle-visuals-2 and hair tests. It was 346/346 at 88e43890.
- **Native,** on the merged tree 4c0aaf58:
  - `tools/native.sh clippy` ok.
  - `test`: 456 passed, 0 failed, 3 ignored.
  - `build linux` ok and `install-unity linux` ok.
- **`tools/xleft.sh sweep 7 15 27`:** 3/3 PASS, 3 exact map/update matches. Mean RGB difference: median 6.897, worst
  9.285 out of 255.
- **Player runs** (at 88e43890, before the ffxu-dev merge, which touched no fire code): devsaves only (32 and 17), all through `tools/xleft.sh` with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-fire`.

## Cost

The run was exclusive on x-left, battle 18,0,1, 9 flames for the whole of both "on" windows. Order was off, on, off,
on, 10 s each, uncapped. Per-frame figures are main-thread work less present wait, the render thread, and GPU time.
The table shows the mean of the two pairs, on minus off:

| | mean | p95 |
| --- | --- | --- |
| main work | −0.10 ms | +0.00 ms |
| render | +0.03 ms | +0.07 ms |
| GPU | −0.04 ms | −0.04 ms |

All of these are within run-to-run noise. Per-window samples were 2100 to 2249. The raw lines are in
`.scratch/battle-fire/pics/cost-b/weapon-census.txt`.

The earlier cost-a run had flames in only one "on" window: main +0.15 / +0.10 ms, render +0.06 / +0.10 ms, GPU
+0.08 / −0.06 ms.

The tracker allocates nothing per frame.

## Exposed to Lua

- `ffxu.fire.tune{ blade_fire = bool, gear_fire = bool }`:
  - These are new keys. The existing keys `weapon_fire`, `brightness` and `warmth` are unchanged.
  - The new keys reset when a mod unloads, like the other fire tuning.
  - They came within API 5 without a version bump. An older build answers `false, reason`. This is documented.
- `ffxu.fire.state()` has new fields `blade_fire` and `gear_fire`. `docs/modding.md` now says what `weapon_active`
  counts: weapons being tracked, not only flames drawn.
- New command-line flags, in `docs/dev-tools.md`:
  - `--weapon-fire=`.
  - For self-checks only: `--party=HEX16` (now parsed safely), `--give-firestrike=a,b,c` (native gate: only inside a
    self-test), and `--torch-bob-weapon-shots`, `-gap`, `-attack` and `-cost`.

## Left as follow-ups

- **Review nit 12:** `WeaponShown` recomputes bounds and elongation for every weapon on every frame. The measured cost
  above includes this. An elongation cache per model would trim it.
- **2233 report text:** the Encounter-counter health bar over the Scan result is not fire. The lead should route it.

## Owner-check text

**Battle weapon fire (B178).** Start a Mi'ihen fight with Tidus, Auron and Lulu, all with Firestrike weapons, in the
Remastered look.

- Tidus's and Auron's swords should burn as a thin row of flames along the blade. The flames should follow the blade
  smoothly through attacks and Auron's Bushido Overdrive.
- Lulu's doll should carry one flame on the doll.
- There should be no flames on heads, in the grass, on arms or shields, or floating in front of monsters (for example
  the Dual Horn) when a character is off-screen.
- Mid-swing or off-screen, a weapon may briefly show the game's own fire sprites instead. It is never both.
- F7 to Classic should show the game's own sprites everywhere.
- Mods can choose per kind with `ffxu.fire.tune{blade_fire=false}` or `{gear_fire=false}`.
- Field torches and braziers (for example Kilika temple, klyt01) should look as before.
