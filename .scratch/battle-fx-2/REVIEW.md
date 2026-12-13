land with follow-ups
reviewed head 87ab3c06b (+ ffxu-dev merge 2a2bda4ae, review commit 5f8078466)

# B300 battle-fx-2: independent review (Opus, medium)

## Findings

1. **Every weapon fire.** The change touches only `Kind.Compact` gear. Compact is decided from the weapon mesh's
   elongation, so it covers claws, dolls, balls and any enemy burning gear. Blade gear is untouched: Tidus, Auron
   and Kimahri still burn as sheets. Legacy (`--weapon-flame-legacy`) keeps the old size and base. Edge cases:
   - **Tiny or empty boxes:** `GearFlameSize` has floors (h ≥ 0.6, r ≥ 0.25) and caps (h ≤ 3.6, r ≤ 1.0), so a
     flame never shrinks to nothing or grows huge. The test covers both bounds.
   - **No renderer bounds** (`hasBounds` false): the old sprite-spread size is used.
   - **Gear hidden mid-attack, or a weapon not drawn yet:** `WeaponShown`/`WeaponLine` return false, so nothing
     is placed and the game's own sprites stay. This path is unchanged.
   - **Gear swapped in battle:** the slot resets when the weapon slot, transform, model or kind changes. The
     offset also restarts when the line part changes (`lineChanged`).

   The lane's sheet (`pics/flame-sheet.png`) shows all 7 members, both looks, and every Remastered plume sits on its
   gear. My own live sheet on head 2a2bda4ae (x-left hidden, Gagazet `--battle=64,0,1`, Wakka, Lulu and Rikku
   burning, 4 shots): `review/review-flame-sheet.png` and `review/review-flame-zoom.png`.
   - **Rikku:** small flame on the claw hand.
   - **Wakka:** flame on the ball's top, idle and while he raises it to throw.
   - **Lulu:** small flame on the doll.
   - No plume covers a body.
   - The self-check passed: 192 weapon-fire draws, 9 flames, 0 outside the weapon.
2. **The centroid read.** It is the mean of the game's own weapon-fire vertices for that character. These are
   already filtered: drawn, and inside the weapon's reach box. The mean is taken in the gear's largest mesh-part
   space (`WeaponLine` part), and it is used only when it falls inside the gear's shown box (`wb0`). Otherwise
   the settled offset is kept; on a first sample that offset is zero, which means the mesh centre. A first sample
   off the box gives the centre until a capture lands on the gear.
   - **Bounds:** at least 3 kept points are needed before the divide by `kept`.
   - **No stale value:** the offset lives in the per-weapon slot, which is cleared on weapon change, after missed
     captures (dead, hidden, left the party) and by `Reset()` (battle end and room change, via FireRuntime).
   - **Idle cost:** the per-vertex work (`pSum += pl`) runs only inside `ObserveCapture`, for weapon-fire draws.
     `EmitSources` adds one vector add per active compact slot. With no fire showing, nothing new runs.
3. **Thrust Kick.** I agree with the report: the game itself never moves or animates the kicked member.
   - Trace `logs/kick-probe10/trace-*.txt` for c006 (Lulu, slot 3): `pos=(-26.11, 0.00, -11.45)` and idle motion
     0x61003/0x61004 are unchanged from the hit (u≈347) to u=418.
   - At u=419 the game sets `hide=0x12`, drawn 0, f2 0x111→0x110, on a camera cut (`cut=1`). FFXU turns her off
     the update after. By u=718 the hide is 0x8 and the motion 0x0.
   - `ms_blow_process` (ffx-rust `ffx-battle/src/chr_damage.rs:456`) only sets the escape flag when +0x617 bit 0
     is set; it plays no motion.
   - `m0312.rs` drives only `A[0x198]` (YKT-63) through MsEffectSetMotion 0xb0/0xb1, plus effect objects at the
     target.
   - The lane's Classic clip shows the same cut.

   No FFXU fix is due. The fly-off is the owner's decision (follow-up 1).
4. **Cost.** The lane's +0.10 mean / +0.60 p95 is the whole Remastered weapon-fire pass, on against off (three
   burning members). It is not the cost of B300's change. B300 adds one vector add per kept fire vertex and none
   per frame. B276 (flame-stick) measured the same on/off pass as flat (3.280/4.827 → 3.255/4.821 ms). The lane's
   own on-off-on-off windows already differ by 0.06 ms at p95 between the two "off" windows, and the box was
   busy (61% CPU, 7% others on the GPU).

   My rerun (x-left `--exclusive`, same args; others 0.5% of the GPU, box CPU 25%):

   | | off → on (mean / p95, two pairs) |
   |---|---|
   | main work | 3.410/5.245 → 3.481/5.564; 3.323/5.237 → 3.470/5.658 |
   | render | 1.357/1.846 → 1.305/1.745; 1.243/1.646 → 1.355/1.814 |
   | GPU | 3.127/3.913 → 3.150/3.789; 3.020/3.792 → 3.186/4.227 |

   That is about +0.1 ms mean and +0.3-0.4 ms p95 for the whole feature: three plumes plus their lights, per frame.
   The p95 tail sits with the fire mesh build and lights (FireReplacement), which B300 did not touch. Cutting it
   would mean a cost round on the fire pass, not on this lane, so I made no cut here (rule: no long cost rounds).
5. **Tests.** Each of the 4 new tests matches its claim. My mutation dropped the `GearMiddle` lift in
   `EmitSources`: FireScreenTests went 44 passed / 4 failed (`ACompactFlameBurnsOnItsGearNotOverTheBodyAboveIt`,
   `AGearBurnsWhereTheGamesFireBurnsOnItNotInsideIt`, and the two older gear-placement tests B300 updated).
   The file was restored, and `review/mut.log` says so. The lane's own mutations cover the size change and the
   inside-the-box guard.
6. **Minor.** The B300 header comment and the `GearMiddle` summary still said the plume's middle sits on the
   gear's centre; fix 2 moved it to the fire centroid. Fixed in 5f8078466 (comment only, compile ok). No other
   change was needed.

## Fixes

- 5f8078466 `review(battle-fx-2)`: header and `GearMiddle` doc say where the plume's middle sits. Comment only, so
  no test.
- 2a2bda4ae: merged ffxu-dev (B304 tutorial-machines, including the native arena change) with no conflicts. Native
  was rebuilt and installed before the player build.

## Checks (all on this review's runs)

- `tools/unity.sh check`: "FFXU compile ok" on 87ab3c06b (`review/check.log`) and again after the comment fix
  (`review/check2.log`).
- `tools/unity.sh test EditMode "Fire|FireScreen|WeaponFire|VfxActor|StateView|GameFrames"`: 145/145 passed, 0
  failed, exit 0 (`review/test.log`, `review/test-result.xml`).
- Mutation: 4 failed, exit 8 (above).
- Build: `tools/native.sh build` + `install-unity`, player build, `xleft.sh sync` on 2a2bda4ae: "BUILD+SYNC OK"
  (`review/build.log`).
- Live flame on x-left (hidden), both looks: PASS (`review/run-flame.log`; pictures above).
- Cost, x-left exclusive: torch-bob PASS (`review/run-cost.log`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-fx-2-review tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact
  map/update matches, all within 12/255, median/worst 6.896/9.371 (`review/sweep.log`).
- Not run by me: a Thrust Kick replay. I read the lane's trace and the ffx-rust source instead. The windowed 60
  fps clip was not re-recorded; I looked at the lane's attack tiles (`pics/rikku-rem-attack-zoom.png`).
- Boxes cleaned: x-left (382 MB removed); x-boss had nothing.

## Follow-ups

1. Owner decision: an FFXU-made fly-off for ejected members (escape flag with hide 0x12). This is the lane's
   follow-up 1; it covers Thrust Kick, Banish-type, Bribe exit and Yojimbo leaving.
2. Check the other ejections live (lane follow-up 2).
3. Enemy burning gear was not shot live. It goes through the same Compact path and is covered by tests only.
4. Weapon-fire pass p95 (+0.3-0.6 ms with three plumes): if wanted, a small cost look at FireReplacement's mesh
   build and lights. This belongs to the fire pass, not B300.
5. `--pose-fight` stalls in Classic at YKT-63 (lane follow-up 3).

## Owner check

"Mt. Gagazet battle (or any battle) with Rikku holding a fire weapon, Remastered look: the flame is about claw size
and burns on her claw hand, idle and when she attacks, never over her body. Wakka's fire ball burns on the ball, not
inside it; Lulu's doll has a small flame on the doll. Press F7 for Classic: the flames sit in about the same places.
Swords (Tidus, Auron) are unchanged. Thrust Kick (Bevelle, YKT-63 as the last enemy): the camera cuts to YKT-63 and
the kicked member is gone when it cuts back, in both looks. That is the game's own behaviour; decide whether FFXU
should add its own fly-off."

Left in `.scratch/battle-fx-2/review/`: logs, `test-result.xml`, the two flame pictures and the review scripts. Not
in git.
