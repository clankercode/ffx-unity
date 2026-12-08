review fire-fixes: land with follow-ups
b3f0a55d

# Review of lane B161 fire-fixes (Opus high)

Reviewed the lane head c17d3c47 plus its report 8b582748, after merging ffxu-dev (c5288fc4, which brings the xleft.sh
exit-code fix d4049534). There is one fix commit, b3f0a55d. A predecessor reviewer was killed by the 23:36 crash
minutes after it started; it had committed nothing.

## Findings and fixes

1. **Fixed, b3f0a55d: wreckage fires and temple braziers were promoted to multi-plume walls.** This was the cause of
   most of the mean brightness regression.
   - `FireCatalogue.BuildSource` (FireCatalogue.cs:581) built a wide fire for any rule that was a
     `FireType.FireWall` **or** whose measured span was ≥ 48 u (or ≥ 57.6 u horizontally).
   - The game's raw capture bounds for a scattered fire program take in every particle that program spawns. So the
     span test fired on ordinary catalogued fires: 9 `WreckageFire`s (azit00 p1/2/3, azit03 p106, azit06 p0/6, azit07
     p1/4, bika04 p13) and the klyt03 `TempleBrazier`s p9/p10.
   - Each of those got 3-5 overlapping plumes at ×2.05 layer gain. In the lane's census those fires lit 10-30× the
     pixels of Classic (bika04 p13: 160,398 vs 4,853). Mean Rem/Cla went up to 8.64× (azit00 p1), 4.86× (azit03 p106)
     and 3.40× (azit00 p2); the median over the 10 promoted fires was 2.76.
   - Before the lane, the same rooms were close to Classic: azit03 1.08, bika04 0.87.
   - Fix: only a catalogued `FireWall` rule builds a wall. That is the explicit class the lane added for wide
     ground fires such as the klyt10 pit. Every other type stays a single plume, clamped to its recipe's
     `MaxHeight`. `WideFireSpanThreshold` is removed.
   - Test: `FireScreenTests.WideFireWallKeepsFullFootprintAndEmitsMultiplePlumes` (FireScreenTests.cs:340) now also
     asserts that a wide `WreckageFire` (azit06 p0) builds one plume within the recipe height, and that a wide klyt03
     `TempleBrazier` builds one plume. Both assertions fail on c17d3c47.
   - Result: see Checks › census.

2. **HideOnly 6 u pairing (FireRuntime.cs:709-753): sound, general.**
   - A HideOnly helper is hidden only on the same step that a primary within 6 u (`PartnerRadiusSq`) takes a fire
     slot. A primary that is culled, off screen or not yet measured takes no slot, so its helper keeps the game's own
     cards. The worst case is a fire drawn twice for a step; a fire is never missing.
   - Census: helpers hidden in klyt09 (12/12 set-ups), bsyt00, bsvr01 and bvyt10; doubled 0, missing 0 in every room.

3. **Wide fires elsewhere.**
   - After the fix, the only wall in the catalogue is klyt10 p15 (FireWall, with HideOnly partner p16).
   - The other wide-span fires (bika04 p13 at 123 u raw, the azit wreckage, klyt03 p9/p10) render as single plumes, as
     before the lane. bika04 p13 is now 1.01 mean / 0.80 peak against Classic.
   - The klyt10 pit picture (`.scratch/fire-fixes/review/pics/klyt10-cla-rem.png`) shows the brazier and pit in both
     looks.
   - The klyt10 wall's paired mean ratio reads 0.60 in this run against 0.95 in the lane's. Classic's own reference for
     the same fire also moved (mean 0.171 → 0.120, span 106 → 128 u), so the gap is the sampling of an animated fire,
     not a change: the FireWall path is untouched.

4. **Brightness refit (ScreenGainK 0.86, ScreenPeakGainK 2.20, FireCatalogue.cs:493-495).** The worst over-bright
   fires were all the promoted walls from finding 1. With those fixed, these are batch 1 (18 rooms, same rooms in every
   run):

   | Run | Peak med | Mean med | \|ln mean\| med | Peak within ±25% | Worst mean |
   |---|---|---|---|---|---|
   | Before the lane | 1.04 | 1.03 | 0.160 | 45/54 | 1.47 |
   | Lane (c17d3c47) | 1.10 | 1.34 | 0.312 | 34/53 | 4.86 |
   | Review (b3f0a55d) | 1.03 | 1.27 | 0.251 | 39/50 | 1.58 |

   - There is no night overshoot. On narrow fires, peak/mean is 1.01/1.19 in dark rooms, 1.23/1.44 in mid rooms and
     1.10/1.30 in bright rooms.
   - The remaining mean excess (+25-40%) is in mid/bright rooms. The worst five are bika04 p34, ptkl10 p39, ptkl01 p10,
     bsvr00 p5 and ptkl10 p37, at 1.54-1.58 mean and 1.02-1.24 peak. That comes from the wider silhouette (more lit
     area at the same peak), not from the gain.
   - The owner's complaint (pale daylight flames, klyt01) is fixed: see the klyt01 picture.
   - Gain and ramp are left as they are; a silhouette trim is a follow-up.
   - Classic stays exact: sweep 3/3.

5. **Weapon fire.** The native read matches upstream.
   - `MsSetWeaponEffectAttribute` (ffx-battle `et_effect.rs`) fills `actor+0xe90+4k` with effect 0x3c+k for each set
     bit of `+0x5d9`. Slot 0 is 0x3c Firestrike, so reading only `+0xe90` (fxevents.rs:101, :710) is right.
     `read_weapon_fires` checks the id's kind byte (0x0d) and index. `MsResetWeaponEffectAttribute` clears the slot.
   - `owner_of_unit` takes the record from the first unit in the parent chain, which tags the root, child and
     particle draws.
   - Clippy is clean, and the native test `weapon_fire_tags_root_child_and_particle_draws_with_character_slot` passes.
   - `WeaponFireTracker` runs at execution order 150, after StateView3D (100), so it reads this frame's bone
     transforms. It re-emits each fire every frame in weapon-local space, so there is no update lag at any frame rate.
   - Release:
     - Battle end, Classic and a room change each reset the tracker (FireRuntime.cs:442, :465, :618).
     - Swap-out, KO and weapon change clear the game's slot, and the tracker drops a fire after
       `MissCapturesToDrop` = 4 captures without it (WeaponFireTracker.cs:19).
     - All tracker state is in fixed arrays (`MaxTrackedWeapons`, `MaxWeaponSources`), so a leak across battles cannot
       grow.
   - Classic still draws the game's cards: `SkipWeaponFire` is set only while the fire setting is on in Remastered.
   - Live check: see Checks › battle.

6. **Lua API 5 (`ffxu.fire.state/tune/reset`, ModHost.Api5.cs).**
   - Values are bounded and unknown keys refused. The per-mod tuning stack is cleared in `StopApi5`, which is called
     from `Stop` (error, unload and reload all go through it).
   - It has no Classic path. API 4 mods load (Modding tests pass).
   - Minor: `state`/`tune` don't charge the call budget. They are cheap, constant-size calls, so this is a follow-up,
     not a fix.

7. **Cost.**
   - The tracker and the wall mesh allocate nothing per frame: buffers are allocated once, about 0.6 MB at
     `MaxVertices` 8192.
   - `MaxMeasureTris` 2048 is used only while measuring, once per set-up.
   - The probe settle runs once per room (lane's klyt10 run: 25 batches, 25.6 ms in total, worst frame 5.85 ms).
   - With finding 1 fixed, no non-wall fire builds the multi-plume mesh any more, which also cuts the GPU fill in the
     azit and bika rooms.

## Checks (on b3f0a55d unless noted)

- `tools/native.sh clippy`: exit 0. `tools/native.sh test`: 362 passed, 0 failed, 2 ignored, exit 0.
- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Fire|IntroFire|TorchBob|Modding"`: 136/136 passed (results XML
  `.scratch/unity-EditMode.MtPDSDvT.xml`).
- Linux player build: succeeded, 0 errors, synced to x-left and x-boss.
- `tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 self-checks PASS, 3/3 exact map/update matches, median/worst mean
  RGB difference 6.903 / 9.246, `SWEEP EXIT 0`.
- Fire census on x-boss, output in `.scratch/fire-fixes/review/census-rev/`:
  - Batch 1 (18 rooms, 134 fires) and batch 2a (10 rooms, 66 fires): missing 0, doubled 0, extra set-ups 0.
  - Batch 1 numbers are in the table above.
  - All 9 wide-span wreckage fires: median 0.93 mean / 1.07 peak against Classic (lane: 2.76 mean).
  - Highest is azit00 p1 at 3.16 (lane 8.64). Its Classic reference is tiny (peak 0.063), so that ratio is noisy.
  - Narrow fires overall: 1.28 mean / 1.05 peak.
- Pictures, Classic | Remastered (`.scratch/fire-fixes/review/pics/`):
  - klyt10: brazier and pit present in both looks.
  - klyt01: the daylight brazier is a vivid orange flame in Remastered.
- Battle, both looks, x-left, owner Kilika Woods save `klyt00_a` copied into my run folder (copies deleted):
  - Lulu's Fire Moogle, `--battle=18,0,0 --selftest-torch-bob`. The fire is tracked and follows the moogle at
    every rate: PASS at 60 fps (31.5 fps reached on the shared GPU, 237/240 frames), 90 fps (83.9 reached, 360/360)
    and 144 fps (135.8 reached, 360/360).
  - Base swing: dY 0.51 / 0.25 / 0.37 u, which is the weapon's idle motion; no spikes.
  - Pictures (`pics/battle144-cla-rem.png`, `pics/battle144-crop.png`): Classic draws the game's own cards on the
    moogle; Remastered draws one flame anchored to the moogle, with the cards hidden.
  - Log scans clean: 0 exceptions.

## Follow-ups

- The mean ratio is still about 1.25-1.4 on narrow fires in mid/bright rooms (peak is about 1.0-1.1). Trim the
  silhouette's lit area, or fit the mean gain with walls excluded. The lane's refit included the wrongly promoted walls
  in its fit set.
- The klyt10 wall's mean ratio swings 0.6-0.95 between runs. The census should sample an animated wall over several
  frames.
- The 20-battle leak check was not run live. The code bounds it (fixed arrays, reset on battle end), but a
  `--rlf-battles=20` run with a Firestrike weapon would confirm it.
- The weapon-fire live check needs an owner save (no developer save has Firestrike gear); this review used a copy of
  the brief's `klyt00_a` save. A developer save with Lulu's Fire Moogle would let lanes test it without one.
- The `ffxu.fire.state`/`tune` Lua calls don't charge the call budget (cheap, minor).
