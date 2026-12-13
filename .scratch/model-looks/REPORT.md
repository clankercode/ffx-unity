ready 4eb855a81
# B298 model-looks report

Branch `lane/model-looks`, code head 4eb855a81 (merge of ffxu-dev at cef0e85d9).

| Item | State | Commit |
|---|---|---|
| 3 Bahamut wheel, all aeons with attached parts + idle sheet | ready | 3b4784400 |
| 4 azit04 walls (map 219), class + census | ready | 2b57fd600 |
| 2 Jecht in znkd03 (map 249), class | ready, no live picture (no save reaches it) | 4e77a29ec |
| 1 Rikku's braids/tassels on chains with body capsules | **follow-up**: cause below, no code | none |

Pictures are in `.scratch/model-looks/`. None are in git.

## Item 3: Bahamut's wheel (every aeon with an attached part)

- **Cause.** The aeon page and summon card play a clip idle through `BoneDriver.Play`, which posed only
  the skin bones. Rigid attached parts were never placed, so they stayed at the model root. Bahamut's
  wheel sat under his feet instead of on his back.
- **Change.** `StateView3D.cs`:
  - `BoneDriver.AttachClipBases(bases)` and `PlaceClipRigid` in `Play` place every rigid part from its
    bone each frame.
  - `EnemyModelPreview` loads the model bases (`PartyPickerStage.LoadModelBasesAsync`) and attaches
    them before framing.
- **Class.** Every clip-driven model with rigid attached parts, in every view that uses `BoneDriver.Play`
  (aeon page, summon card, enemy preview). This is not a Bahamut-only fix.
- **Test.** `AeonIdleRigidTests` passes. With the `PlaceClipRigid` call disabled it fails with
  "But was: 2.5" (the part at the root).
- **Aeon idle sheet.** `aeon-idle-sheet-after.png` and `aeon-sheet-after.jpg`, singles in `aeon-after/`
  (10 aeons). Live on devsave 109, x-boss headless: PASS, aeons=10. I looked at it: Bahamut's wheel is
  on his back, and the other aeons are unchanged.

## Item 4: azit04 walls

- **Why it looked wrong (Remastered).** Large parts of the back and left walls were a flat navy void.
  - Before: `azit04-pair.jpg`, `azit04-rem-void-boost.jpg`, `azit04-owner-boost.jpg`,
    `azit04-remastered-before/`.
  - Bisect (`bisect/sheet.jpg`, `bisect/nosky-vs-base.jpg`): only `--no-sky` changed it. Turning off
    rooms-3d, clear-gaps, AO, SSAO or shadows did nothing. Classic was fine.
- **Cause.** azit04 has a far shell: kind-1 node 79, a 160-unit box around a 34-unit room. It is
  opaque and writes depth. Three wall pieces (node 66, subs 27-29) are opaque but do **not** write
  depth.
  - The game draws the far class first, so the walls paint over the shell.
  - In Unity both had queue 2000, so Unity's own sort decided the order.
  - In Remastered the shell drew last, and its fogged colour covered the walls.
- **Change.** `ClassicMaterials.RenderQueue`: opaque kind-1 (far) parts take
  `FarOpaqueQueue = 1990`, so they draw before the room's opaque parts (2000).
  - They stay in Unity's opaque range, so the depth pre-passes and SSAO still see them.
  - Blended queues are unchanged.
- **Class.** Every room with an opaque far part.
  - Census `farshell-census.txt`, all 276 3D rooms imported and read:
    - 124 rooms have an opaque far part, and the fix moves its draw order.
    - **20 have the azit04 cause** (an opaque far part plus opaque room parts that don't write depth):
      azit04, bika00, bjyt00, bsil00, bsil01, bsil03_a, cdsp00_a, cdsp01, genk01, genk15, kino07,
      kino09, lchb18, mcfr03, ptkl01, ptkl02, ptkl06, ptkl13, ptkl16, znkd08.
  - In the other 104 rooms the far part already drew behind by depth, so only the order changes.
- **Tests.** `RoomFarShellOrderTests`:
  - `OpaqueFarShellDrawsBeforeTheRoomsOpaqueParts` fails without the fix (1/2 fail in
    `logs/test-farshell-nofix.log`).
  - `OpaqueFarShellStaysOpaque` keeps the shell in the opaque range and the room at 2000.
- **After.** Live, devsave 7 plus warp 219, x-boss headless, both looks (`azit04-*-after/`).
  - `azit04-watch02-before-after.jpg`: the upper left wall is drawn where the navy void was.
  - `azit04-before-after.jpg` and `azit04-rem-frames.jpg`: every other frame is unchanged in both
    looks. Classic is unchanged.

## Item 2: Jecht in znkd03 (map 249)

- **Cause.** Jecht (n238, slot 3) is fading during the scene: Actor.Alpha 0.9.
  - A fading character's clones (`ActorFader`) write no depth (B249), and they sat at queue 3000.
  - znkd03's blended room parts that write depth (the throne sheet, MASK cards; queues 3100-3599)
    drew *after* him. Wherever they stood behind him, they covered him.
  - Only his beard card, which writes depth, was left (`znkd03-owner-crop.jpg`,
    `znkd03-before-sheet.jpg`).
  - The game draws the faded character after the room's blended parts.
- **Change.** `ActorFader.FadedQueue`: a faded character takes 3600-3789, after every room blended
  band (≤3599) and before the post parts (3790/3800).
  - Its own order holds: opaque parts at 3600+, cards at 3620+ in model order, lenses after.
  - Cards keep their own blend. The B249 depth pre-pass is unchanged.
- **Class.** Every fading character (story fades, deaths with fade, Actor.Alpha < 1) in a room with
  blended parts that write depth.
  - Census `blendz-census.txt`: **252 of 276 rooms** have such parts, so before this a faded
    character there could be cut off from behind.
- **Tests.** `FadedActorOrderTests`:
  - `AFadedCharacterDrawsAfterTheRoomsBlendedParts`.
  - `AFadedCharacterKeepsItsOwnOrder`.
  - `TheFadeClonesTakeTheFadedQueues`: a real ActorFader on a body plus a card. It fails without
    the fix (`logs/test-fade-nofix.log`).
- **Live.** No developer save reaches story 1630 (znkd03 Jecht). The warp from devsave 6 refuses
  ("cannot warp while an event effect is playing"), and zn61 timed out in maca04.
  - The proof is therefore the tests plus the census. There is no live after picture, and the owner
    check below covers it.

## Item 1: Rikku's braids and tassels: FOLLOW-UP

- **What made azit04 1925 "funny".** Rikku is lying down with Tidus over her, and her braids stick
  straight **up**, stiff and against gravity.
- **Cause.**
  - B245 `HairSurface` takes Rikku's braid and feather cards out of the game's cloth:
    `ClothView.SetBase(item, int.MinValue, 0)`.
  - It moves them only with the head-space spring (`PartyHairProfile.Rikku`, 4 chains, max
    displacement ~0.48, `_FfxuHairDisp0..3` in ClassicSurface.hlsl).
  - That spring is a small offset around the head's rest pose, not a hanging chain with gravity in
    world space. When she lies down, the braids keep their head-space shape and point up.
  - `ClothChainDriver` (Animation/ClothChains.cs) exists only for replacement models. No game model
    uses it.
- **Why it's a follow-up.** The fix replaces the braid path for three characters. It needs:
  - world-gravity chains with body and head capsules, fed from the HairSurface knots;
  - idle and run pictures for both looks;
  - the cloth cost A/B with and without Rikku.
  
  That is its own lane, and items 2-4 were ready.
- **Chain list (pinned hair and tassel chains today).**

| Character / model | Part | Path today | Swings? |
|---|---|---|---|
| Rikku c007/c107 | 2 braids + feathers | HairSurface (Remastered), head spring only | only a head-space wobble; **wrong when lying down** |
| Yuna c002/c102 | hair tail / tie | HairSurface (Remastered) | head-space wobble only |
| Kimahri c004/c104 | mane | HairSurface (Remastered) | head-space wobble only |
| Yuna | sleeve tassels | game cloth / ClothFallback | yes (game cloth) |
| Lulu c006 | 4 long braids | game cloth / ClothFallback | yes |
| Wakka c005/c105 | hair tail | game cloth (c00x counterpart) | yes |
| Auron c003 | strap | game cloth / ClothFallback | yes |
| Tidus, Wakka, Auron, Lulu | hair | PartyHairProfile spring (not HairSurface; not checked in this lane) | head-space spring |
| Swords (B46) | tassels | sword-tassel chains | yes |

  - Classic keeps the PS2 cloth for all of them.
  - **Nothing new swings in this lane.**
  - Follow-up: give the HairSurface set (Rikku, Yuna, Kimahri) hanging chains with gravity and body
    and head capsules, then picture idle and run in both looks.

## Checks

- `tools/unity.sh check`: "FFXU compile ok".
  - After my code: `logs/check3.log`.
  - After the ffxu-dev merge at 4eb855a81: `logs/check4.log`.
- `tools/unity.sh test EditMode "Cloth|Hair|Model|Aeon|Anim|Room"`: exit 0, total 617, passed 591,
  failed 0, skipped 26 (`logs/test-brief.log`). The skips are census and GPU tests that need exports.
- Each fix has a test that fails without it:
  - aeon: `logs/test-aeon.log` passes; it fails with the `PlaceClipRigid` call removed.
  - far shell: `logs/test-farshell.log` 2/2 vs `-nofix` 1 fail.
  - fade: `logs/test-fade.log` vs `-nofix` 1 fail.
- **Native.** I changed no native code. The ffxu-dev merges brought native code, so I ran
  `native.sh build linux` and `install-unity` before the player build. I did not run native
  clippy/test: there is no lane diff to check.
- **Sweep.** `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/model-looks tools/xleft.sh sweep 7 15 27` on x-left
  at 12b357f86:
  - 3/3 PASS; checkpoints matched; 3 exact map/update matches.
  - Median / worst mean RGB difference 6.889 / 9.261.
- **Cost.** No cloth code changed (item 1 is a follow-up), so there is no cloth-chain cost to measure
  yet, with or without Rikku.
  - Items 2 and 4 change only render-queue numbers: no new draws, passes or materials. A faded
    character already had clones.
  - Item 3 places rigid parts once per frame on the aeon page and summon card only (≤10 transforms).
  - I ran no benchmark. It is a sort-order change.
- **Boxes cleaned.** `xleft.sh --host x-left clean --all` (448M) and `--host x-boss clean --all` (372M).

## Owner checks

1. **Bahamut's wheel.** In a build with B298, open the aeon page (or a summon card) for Bahamut. The
   wheel is on his back, not at his feet. Other aeons look as before.
2. **azit04 walls.** In Remastered, go to the Al Bhed home room where Kimahri says "Yuna!" (map 219).
   The back and left walls are drawn, with no flat navy area above the door or at the upper left.
   Classic looks as before.
3. **Jecht in znkd03.** In the Zanarkand dream scene in front of the throne, Jecht's whole body shows
   while he fades, not just his head and beard.
4. **Rikku's braids (still open).** Rikku's braids still don't hang when she lies down (azit04 1925).
   A follow-up lane is needed, so there is nothing to check yet.
