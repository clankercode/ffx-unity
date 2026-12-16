ready ee554cd1b

# B482 battle-outfit-models: report

Feature commit 3571b180b, merged with ffxu-dev at ee554cd1b. This report is committed on top of that.

## Design

1. **HD Yuna and Rikku in Remastered battle, every outfit.**
   - `ModelDetailSettings.ResolveModel(..., battleHd)` maps c002→c102 and c007→c107 in Remastered battle (`HighDetailBattleEnabled`, `BattleHighDetail`). FFX-2 (x2_c201/x2_c202) and wedding (c121) swaps resolve as before.
   - Classic keeps the game's battle models.
   - Menu figures keep the old rule through `ResolveMenuModel` (PartyPickerStage uses it).
   - No other character changes. See "Other characters" below.
   - Anims, effects, outlines, shadows, death/KO and summons go through the same retarget path as the field HD swap. The live runs cover idle and victory; KO and summons were not run live in this lane.
2. **Every swap holds its weapon (`Runtime/Animation/HeldGear.cs`, new).**
   - `PlanFor` puts the weapon on the holder's socket (Weapon.R or Item.L). A rig without that socket uses the nearest mapped bone. This is the class fix: the FFX-2 Rikku report had her weapon missing because the prop had no place on her swap.
   - `MatchFollow`/`PoseFollow`: props with joints that follow the arm in the game (Rikku's w062 claw, 3 joints) are matched once and then follow the shown forearm.
   - `CloseOffHand`: on two-handed weapons (staves), the off hand closes on the weapon line with a two-bone IK.
     - Weight comes from `GripWeight`, the game's own off-hand distance to the line in forearm lengths: full up to 0.6, zero from 1.0.
     - So the hand closes only where the game's hand actually holds the staff.
     - This fixes report 2 (hand a few cm off the pole).
   - Rikku's claw: in the game, the claw replaces her forearm (c007 hidden-parts bit 1). B302 hid the claw on swaps. Now `HiddenPartElement` collapses the swap's matching forearm element (11) instead, so the claw takes the sleeve's place.
3. **Census.**
   - Each holder × prop logs one `ffx hold:` line after 90 frames (`HoldCensusFrames`).
   - The line gives: socket element, distance from the game's place, follow joints, frames gripped, game/shown off-hand distance before → after, minimum weight, and the game hand-to-line ratio in forearms.
   - Bug found and fixed on the way: the grip asked `WeaponLine` with the actor id instead of the slot, so every row said "no line".

## Red tests (failed before the fix)

- `AnimReadersTests` (XML `.scratch/unity-EditMode.GcDuQ7wO.xml`): `test-run total="4" passed="1" failed="3"`. Failed:
  - `GripWeightIsFullOnTheLineAndGoneAForearmAway`
  - `TwoBoneSolvePutsTheHandOnTheGripLine`
  - `OffHandClosesOnTheStaffOnARetargetedHolder`
  - `SwapWithNoWeaponSocketStillHoldsTheWeapon` passed against the old code, so it did not fail first as the brief asked; it now guards the fallback.
- `ModelDetailTests.EverySwapHoldsItsWeaponOnItsSocket` (`runs/redtest2.xml`, 1/0/1). It failed on 10 cells:
  - `c102 x weapon socket`, `c102 x claw on forearm`, `c102 x hand`, `c102 x unmapped`
  - `x2_c026 x claw on forearm`, `x2_c202 x claw on forearm`
  - `c107 x weapon socket`, `c107 x claw on forearm`, `c107 x hand`, `c107 x unmapped`
- `RemasteredBattleShowsYunaAndRikkuHdInEveryOutfitClassicUnchanged` failed on the old rule (`runs/test2.xml`): `Expected: "c002" But was: "c043"`.
- The old `HighDetailFieldNeverSwapsInBattleAndIsRemasteredOnly` became `HighDetailFieldIsRemasteredOnlyAndBattleSwapsOnlyYunaAndRikku`. `MenuFiguresKeepTheirModelsWhileBattleTakesHd` is new.

## Checks

| Check | Result |
|---|---|
| `tools/unity.sh check` (lane) | `STEP check OK: FFXU compile ok` |
| EditMode, lane (`Retarget\|WeddingOutfit\|ModelDetail\|Weapon\|BattleModel\|QuitCodes\|SelfTestRetapGuard\|FloatSortGuard\|AllocationWindowsRuleTests\|AnimReaders`) | `total="176" passed="173" failed="0" skipped="3"`, exit 0 |
| Post-merge: `tools/native.sh build linux` + `install-unity linux` (the merge changed `native/`) | `STEP native build OK`, `Installed .../libffx_unity_core.so, built at ee554cd1b` |
| Post-merge `tools/unity.sh check` | `STEP check OK: FFXU compile ok` |
| Post-merge EditMode, same filter | `total="176" passed="173" failed="0" skipped="3"` (`.scratch/unity-EditMode.m16X8atU.xml`) |
| Sweep `7 15 27` (x-left) | `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.893 / 9.141` |
| Live, Remastered (x-boss, devsave 105, `--battle=34,0,0`, Yuna ffx/x2/wedding × Rikku ffx/x2) | 3/3 `selftest model-detail: PASS` (batch4) |
| Live, Classic, on merged HEAD ee554cd1b | 3/3 PASS (batch5) |

The 3 skipped tests are the real-model census tests that need `FFXU_HD_CENSUS_DIR`.

**Hold census** (90 frames each). Gripped = frames where the off hand closed on the staff. Off hand = game → shown before → after. Ratio = game hand to line, in forearms.

| Look | Holder | Weapon | Socket | Gripped | Off hand | Weight | Ratio |
|---|---|---|---|---|---|---|---|
| Rem | c102 (FFX Yuna) | w016 staff | 24 Weapon.R | 50/90 | 0.551 → 0.551 → 0.551 | 1.00 | 0.24-1.93 |
| Rem | x2_c201 (FFX-2 Yuna) | w016 | 24 Weapon.R | 54/90 | 0.551 → 0.497 → 0.551 | 1.00 | 0.24-1.93 |
| Rem | c121 (wedding Yuna) | w016 | 24 Weapon.R | 52/90 | 0.551 → 0.633 → 0.551 | 1.00 | 0.24-1.93 |
| Cla | x2_c001 (FFX-2 Yuna) | w016 | 24 Weapon.R | 55/90 | 0.551 → 0.498 → 0.551 | 1.00 | 0.24-1.99 |
| Cla | c043 (wedding Yuna) | w016 | 24 Weapon.R | 55/90 | 0.551 → 0.615 → 0.551 | 1.00 | 0.24-1.97 |
| Rem | c107 (FFX Rikku) | w062 claw | 8 Weapon.R, 3 follow joints | 0/90 (worn, not held) | – | – | 1.81-2.44 |
| Rem | x2_c202 (FFX-2 Rikku) | w062 | 8 Weapon.R, 3 follow joints | 0/90 | – | – | 1.95-2.51 |
| Cla | x2_c026 (FFX-2 Rikku) | w062 | 8 Weapon.R, 3 follow joints | 0/90 | – | – | 1.95-2.51 |

- The Item.L props (Yuna w073, Rikku w098) sit on elements 38/43, are never gripped and have ratios of 1.1-2.7. That is correct, because the game's off hand isn't on them.
- After the grip, the largest shown off-hand distance equals the game's own (0.551). The off hand goes where the game's hand is.

**Battle cost** (x-left RX 5700 XT, devsave 105 `--battle=34,0,0 --bench=battle`, Remastered; mean / p95 / p99 ms):

| Run | Main work | Render | GPU | GC KB/frame |
|---|---|---|---|---|
| head-1 | 4.766 / 6.225 / 6.782 | 1.769 / 2.195 | 3.545 / 3.651 | 1.02 |
| lane-1 | 5.151 / 6.504 / 7.195 | 1.717 / 2.167 | 3.688 / 3.760 | 1.09 |
| head-2 | 5.093 / 6.819 / 7.971 | 1.703 / 2.287 | 3.559 / 3.651 | 1.04 |
| lane-2 | 5.162 / 6.509 / 7.047 | 1.722 / 2.201 | 3.693 / 3.766 | 0.99 |

Lane minus HEAD, averaged over the two rounds:

| | Mean | p95 |
|---|---|---|
| Main work | +0.23 ms | −0.02 ms |
| Render | −0.02 ms | – |
| GPU | +0.14 ms | +0.11 ms |

The GPU cost is the two HD models: c102 has 2.07× and c107 2.38× the low model's triangles. Main work is within run noise (head-1 vs head-2 differ by 0.33 ms).

## Pictures

All are under `.scratch/battle-outfit-models/runs/live/<tag>/`, with tags `rem|cla` × `yffx-rffx|yx2-ron|ywedding-rffx`. Views are `idle|victory-x2` × `c002|c007` × `body|hand-l|hand-r`, plus `victory-x2-full`.

- `rem-yx2-ron-idle-c002-body.png`: FFX-2 Yuna HD, both hands on the staff.
- `rem-ywedding-rffx-idle-c002-hand-l.png`: wedding Yuna, off hand on the staff. The fingers are fairly open (follow-up 1).
- `rem-yffx-rffx-idle-c002-body.png` and `-victory-x2-c002-body.png`: FFX Yuna HD in battle, idle and victory.
- `rem-yx2-ron-idle-c007-body.png` and `-hand-l.png`: FFX-2 Rikku HD with the claw on her forearm, over the green arm warmer. The claw is visible again, not hidden.
  - The warmer's upper flare shows through at the claw's top edge, near the elbow (small green patches over the blue plate).
  - The forearm and hand don't cut through it.
  - The claw sits on the game's own socket (Weapon.R, element 8), and its 3 joints follow the shown forearm. I did not try a separate hand-socket placement. The show-through is the flare's own geometry, which sits wider than the claw; trimming it needs a sleeve-cut mask (follow-up 2).
- `cla-yx2-ron-idle-c002-body.png` (merged HEAD): Classic FFX-2 Yuna holding the staff with both hands.
- `cla-yx2-ron-idle-c007-hand-r.png`: Classic FFX-2 Rikku with the claw.
- Victory close-ups of Rikku's hand-r are partly blocked by props in the camera's path. The idle views show the same placement.
- An earlier round's pictures are in `runs/live1/`.

## Other characters (not switched on)

| Character | HD triangles | HD skin joints | × low model |
|---|---|---|---|
| c101 Tidus | 18924 | 143 | 1.92 |
| c103 Auron | 16823 | 139 | 1.94 |
| c104 Kimahri | 13347 | 172 | 1.74 |
| c105 Wakka | 12356 | 139 | 1.57 |
| c106 Lulu | 17551 | 181 | 1.68 |
| c108 Seymour | 10815 | 161 | 1.53 |
| c102 Yuna (on) | 16540 | 143 | 2.07 |
| c107 Rikku (on) | 15200 | 163 | 2.38 |

- **Cost:** two models measured +0.14 ms GPU. Scaling that by model count (not measured) gives about +0.2-0.3 ms GPU for a full HD party. Main cost grows with posed joints (about 140-180 per character).
- **Rigs:** every rig map already has Weapon.R, Item.L and Hand.R/L sockets, so `HeldGear` places their weapons without new code.
- **Needed per character:**
  1. Cloth transfer or a fallback for battle-only parts (B194 sleeves; Lulu's belts, Auron's coat).
  2. Blink/jaw checks in battle anims.
  3. HiddenParts remap gaps for c103-c108 (the `HiddenPartElement` table only covers c007 bit 1).
  4. A weapon-line and grip check per weapon class: Auron's two-hand sword (an off-hand grip like a staff), Kimahri's lance (two-hand), Wakka's ball (no line), Lulu's doll (Item.L, no grip).
  5. Live checks of overdrive, KO and summon poses on each.
- **Suggested order:** Auron and Kimahri first (two-hand weapons, so the grip pays off), then Tidus, Wakka and Lulu.

## Follow-ups

1. Finger curl on the grip. The off hand lands on the line, but the fingers keep the shown pose. Curling them around the staff needs a per-finger IK, or the game's own fist pose from the low model.
2. Rikku's FFX-2 arm warmer flare shows at the claw's upper edge. Fix: a sleeve-cut mask on x2_c202/x2_c026 element 11's flare, or let the claw's follow joints push the flare in.
3. HD battle for the other characters (above).
4. Classic is on low models by design. The FFX-2 swaps in Classic hold and grip the same way.
5. Bench noise: two rounds per side; head-1 and head-2 main differ by 0.33 ms. A third round would tighten the main-work number.

## Owner check

In Remastered, start a battle with Yuna and Rikku (any outfit: FFX, FFX-2, wedding).
- Both should be the high-detail models, as the wedding dress already was.
- Yuna's two hands are on the staff where the game holds it, with no gap on the pole.
- FFX-2 Rikku has her claw on her forearm, not missing, and keeps her shield.
- Switch to Classic (F7): the battle models are the game's own, and the FFX-2 swaps still hold their weapons.
- Look at Rikku's upper forearm: a little of the green arm warmer shows at the claw's top edge (follow-up 2).

## Lua-first

- This lane is model resolution and skeleton posing inside the render path (`StateView3D`, `HeldGear`), with no UI, so no Lua code fits here.
- The HD-in-battle rule is a per-character table (`BattleHighDetail`). A later Lua API could let mods choose which characters show HD in battle, through the same table.
