review battle-fire: land
0a0b2fba

# Independent review of B178 `battle-fire`

Reviewed `git diff ffxu-dev...HEAD` (lane ready `4c0aaf58`, report `6775d0e1`, plus merge of `ffxu-dev` `d0476640` at `0a0b2fba`).

## Findings and fixes (one commit each)

1. **Medium — Turning off `weapon_fire` or `FireLook.On` skipped `RefreshWeaponFires` (`e7de1605`)**
   - `FireReplacement.cs:441-451`, `FireRuntime.cs:491-497`, `FireRuntime.cs:641-664`.
   - `FireReplacement.Tick` gated `RefreshWeaponFires?.Invoke()` behind `if (FireLook.WeaponFireOn)` and returned early when `!FireLook.On`, bypassing `FireRuntime.RefreshWeaponFiresForFrame()`'s `!active` cleanup. Toggling `ffxu.fire.tune{weapon_fire=false}` (or `FireLook.Override=false`) left `_weaponFires.ActiveWeapons`, `EffectReplacements.WeaponFireTaken`, `NeedsWeaponFireOwners`, and `_builtTaken` stale and never called `Draw.RequestRebuild()`, causing both Remastered and Classic weapon fire to disappear on a paused frame and a 1-frame empty gap while running. `OnLook(classic: true)` and `StepDetection` off-paths also omitted clearing `WeaponFireTaken` and `_builtTaken`.
   - **Fix:** Always invoke `RefreshWeaponFires` in `FireReplacement.Tick`, clear `WeaponFireTaken`/`_builtTaken` and call `RequestRebuild()` on `OnLook(classic)` and `StepDetection` off-paths. Added EditMode test `TurningOffWeaponFireOrFireLookStillRefreshesToRestoreClassicSprites`.

2. **Medium — Weapon swaps/rebuilds on the same slot left stale fire; zero-length blade fell into Compact style (`df3646ed`)**
   - `WeaponFireTracker.cs:64-79`, `:250-258`, `:287-297`, `:355-374`, `:556-596`.
   - `WeaponSlot` keyed only on `WeaponSlotId` and `Kind`, not `Transform` or `Actor.Model`. Equipping a different weapon in battle (or rebuilding the actor node on the same slot) kept emitting stale local-space Remastered flames onto the newly equipped weapon (even non-Firestrike gear) for up to `MissCapturesToDrop` captures, and blended old blade coordinates into a new Firestrike weapon. Also, `EmitSources` gated the blade branch on `s.LocalHalfLen > 0f`, sending a tangent-clipped `halfLen == 0` blade into the Compact styling branch.
   - **Fix:** Track `WeaponTransform` and `WeaponModel` in `WeaponSlot`; skip emitting immediately on Transform mismatch and reset settling on swap; remove the redundant `s.LocalHalfLen > 0f` guard so blades always use blade styling. Added EditMode tests `SwappingWeaponModelOrTransformLeavesNoStaleFire` and `AZeroLengthClippedBladeStillUsesBladeStyle`.

3. **Perf / internal nit 12 — Cache weapon elongation per model and add fast `IsWeaponShown` (`e248ccb5`)**
   - `StateView3D.cs:2303-2354`, `WeaponFireTracker.cs:346-360`, `FireRuntime.cs:358-360`, `:420-430`, `:460`.
   - `EmitSources` called `StateView3D.WeaponShown(slot, out _, out _)` every rendered frame, scanning parts and recomputing skinned world bounds and mesh elongation only to discard them.
   - **Fix:** Cache elongation per model (`PoolKey`) in `StateView3D.WeaponShown` (reading `Part.Mesh` directly) and add a bool-only `StateView3D.IsWeaponShown(slot)` passed into `EmitSources` (zero `r.bounds`, zero `TryGetComponent`, zero per-frame GC). Added EditMode test `EmitSourcesUsesFastIsShownPathWithoutCallingBoundsShown`.

## Review checklist summary

- **Census & per-kind choice:** Verified `FireCatalogue` has no `/btlmap/` rooms and `WeaponFireTracker` only observes `KindWeaponFire` (part `0x3c`, Firestrike). Spells (Fire/Fira/Firaga), Bushido Overdrive explosions, monster breath, and Dual Horn effects remain untouched Classic sprites in both looks. Field torches/braziers (`klyt01` `torch-after`) are unchanged (12 fires, dY 0.00–0.55).
- **Pictures inspected (owner reports, lane before/after, and reviewer live runs):**
  - Owner `2002_mihn00_a` / `_a_2` & `2010_mihn00_a`: stray flames in grass, behind Tidus's head, and floating above/left of Lulu; fixed in `shots-after4-1801/shot-00..02-remastered.png` and `shots-after4-1802/shot-03-remastered.png` (flames sit strictly on Tidus's/Auron's blades and Lulu's doll; spell VFX untouched in `shot-02-remastered.png`).
  - Owner `2225_mihn00_a`: Auron's sword had 2 large off-blade blobs; in `shots-after4-1805/shot-00-remastered.png` and `od-after4-rem-sheet.jpg`, 4 flames align along the blade and track through Bushido, while `shot-00-classic.png` and `od-after-cla-sheet.jpg` restore Classic wisps cleanly.
  - Owner `2233_mihn00_b`: flame in front of Dual Horn's face from hidden Auron; in `shots-after4-1813/shot-02-remastered.png` and `shot-04-remastered.png` (Auron hidden on layer 31), nothing floats in front of Dual Horn and Lulu's close-up doll flame matches Classic's placement.
  - Reviewer live run `.scratch/battle-fire/review-pics/dualhorn-1813/shot-00-{remastered,classic}.png` and `shot-03-remastered.png` (x-boss, `0a0b2fba`): 36 flames across 4 shots with attacks, 0 flames >1 u outside weapon (0.00 u steady, max 0.99 u mid-swing), 0 unset/origin verts, 0 armour-held, 0 exceptions.
  - Reviewer live run `.scratch/battle-fire/review-pics/gear-only-1801/shot-00-{remastered,classic}.png` (`--weapon-fire=gear`): Tidus/Auron blades show Classic fire sprites (`taken=0`) while Lulu's doll burns Remastered (`taken=1`, 0.00 u outside), with no double-drawing or missing fire.
  - Field torches: `.scratch/battle-fire/pics/torch-after/{overview,remastered,classic}.png` — Kilika brazier renders identically to before.
- **Smoothness (×1/×2/×4) & camera cuts:** `FireReplacement` steps `_clock` on `EffectClock` game time (`c.Dt`), and `EmitSources` transforms weapon-local anchors every rendered frame from `StateView3D`'s interpolated weapon `Transform` (order 100 -> 150) with `IsWeaponShown` gating hidden/layer-31 weapons immediately on camera cuts.
- **Lua API (`ffxu.fire.tune{blade_fire, gear_fire}`, `ffxu.fire.state()`):** Docs (`docs/modding.md`) match `ModHost.Api5.cs` and `ModRuntime.cs`; validation rejects non-booleans and unknown keys with `false, reason`; tuning resets on mod unload (`ResetTuning` -> `KindDefault`); zero per-frame allocations.
- **IL2CPP & GC:** C# 9 compliant, no `Reflection.Emit` or managed delegates passed to native (`NativeMethods.cs` uses `[DllImport]` with `[In] byte[]`), zero per-frame allocations in `WeaponFireTracker` and `StateView3D.IsWeaponShown`.

## Checks at `0a0b2fba`

- `tools/unity.sh check`: `FFXU compile ok`
- `tools/unity.sh test EditMode "Battle|Fire|IntroFire|TorchBob|Modding"`: **354/354 passed**, 0 failed (was 350/350 before review; +4 new tests)
- `tools/native.sh clippy`: ok (0 warnings)
- `tools/native.sh test`: **456 passed, 0 failed, 3 ignored** (0 game-gated skipped)
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`
- `python3 -I tools/check-privacy.py`: `privacy: clean`
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, median / worst mean RGB diff **6.896 / 9.413** (7: 9.413, 15: 6.896, 27: 6.666)
- **Cost (x-left `--exclusive`, battle `18,0,1`, 9 flames in both `on` windows, `off/on/off/on` × 10 s uncapped, n = 1889–2049/window):**
  - `GPU during the run: others 0.6% on average, 1.2% at most (04:01:27 gnome-shell:1.2), over 26 samples; GPU busy 52% on average; shader clock 800-1615 MHz, memory clock 100-875 MHz; box CPU busy 44% on average, 52% at most`
  - Pair-averaged delta (on minus off):
    - main-thread work (less present waits): mean **−0.100 ms**, p95 **+0.080 ms**
    - render thread: mean **+0.008 ms**, p95 **−0.002 ms**
    - GPU: mean **−0.031 ms**, p95 **+0.052 ms**
  - Within run-to-run noise; 0 exceptions (`log-scan: ok`).

## Owner-check text

**Battle weapon fire (B178).** Start a Mi'ihen fight with Tidus, Auron and Lulu, all with Firestrike weapons, in the Remastered look:
- Tidus's and Auron's swords burn with flames along the blade that follow swings and Auron's Bushido Overdrive; Lulu's doll carries one flame on the doll.
- No stray flames appear on heads, in the grass, on arms/shields, or floating in front of monsters (such as the Dual Horn) when a character is off-screen.
- Mid-battle weapon swaps (Equip) and off-screen cuts leave no stale fire; toggling F7 to Classic or tuning `ffxu.fire.tune{weapon_fire=false}` / `{blade_fire=false}` / `{gear_fire=false}` (even while paused) cleanly restores the game's own sprites without double-drawing or missing fire.
- Spell fire (Fire/Fira/Firaga), Overdrive explosions, monster fire, and field torches/braziers (e.g. Kilika temple `klyt01`) remain unchanged.

## Follow-ups (non-blocking)

- **Visual polish (optional):** On long horizontal blades (Tidus/Auron), `MaxBladePlumes = 4` renders as 4 visibly separated upright flame cones; if the owner prefers a denser continuous flame sheet along swords, increase plume overlap or default blades to Classic (`--weapon-fire=gear` / `blade_fire=false`).
- Owner report `2233` text (Encounter-counter health bar over Scan) is already tracked under Owner check 180 / B181 (`d0476640`).
