review battle-models: land with follow-ups
69841a34

# Review: B191 battle-models

## Findings and fixes

1. **Critical — Ipiria (`m023`) and lizard family (`m022`/`m025`/`m027`/`m239`) tongue vertices still exploded across the screen in the lane's "after" clips (fixed, `4640ad46`).**
   - `PoseJobs.cs:175-212`, `StateView3D.cs:1582-1606,2980-3043`: watching `.scratch/battle-models/clips/after-rem-x1` (`0103.jpg`–`0111.jpg`, 127,527 teal pixels at `0110.jpg`) and `after-rem-x2` (`0041.jpg`–`0042.jpg`) showed the owner's reported glitch still happening on Ipiria's tongue (elements 107–110, not its tail). When parent element 107 collapsed to zero (`HiddenScale = 1e-3`), child 108 had a sheared-flat matrix (`det = -1.42e-9 > 1e-10`) that `ComputeLocalsJob` divided by `1e-3` (local scale `~520`, float32 cancellation flipping sign to positive), and child 109/110 absorbed `1000×` local positions. Blending parent (`0.2 -> 1e-3`) and child (`1 -> 520` / pos `0.1 -> 100`) produced `50×`–`200×` explosions (`det = -2.29e4`, jumps `134u`).
   - **Fix:** added `NativePose.IsCollapsed` (`|det| <= 1e-10` or sheared flat `|det| < 1e-4 * |x||y||z|`) and `NativePose.SnapOnly` / `StateView3D.Pose.Snap` for bones with `|gDet| <= 1e-6` (matching `upstream/gd-ffx`) and their descendants, so parent and child snap together at `t < 0.5 ? a : b`. Added `MirroredBoneBlendTests` cases (`AShearedFlatMatrixIsCollapsedWhileSolidNonUniformOnesAreNot`, `AChildUnderACollapsedParentSnapsInLockstepWithoutExploding`, negative same-hand managed pose).
   - **Result:** Ipiria drawn faults dropped to **0** (0 hidden + 0 other) across ×1/×2 in both looks, and **0** on `m022`, `m025`, `m027`, `m239`.

2. **Medium — `SpikeCensus.Verdict` and `GameHidden` could mask failures (`9892d3d2`).**
   - `SpikeCensus.cs:80-86,238-240`: `Verdict(0, 0)` returned `SKIP`, which could hide a battle that stalled/exited before spawning monsters; changed to require `updates > 30` before `SKIP` (all 6 legitimate SKIP battles ran 176–181 updates).
   - `GameHidden` guessed from `|det| < 1e-6` (not a game hide flag) and excused jumps, turns, and scale explosions (`det = -8150`, `out 79`) as "game-hidden", hiding finding #1. Added `IsGameCollapsedFault` so only genuine near-zero drawn collapses (`|drawnDet| < 1e-6`) on a game-collapsed element count as `DrawnHidden`; jumps, turns, and blow-ups always count as `DrawnOwn`. Updated `SpikeCensusTests`.

3. **Verified OK:**
   - **Opposite-hand snap (`PoseJobs.cs:71-86`, `StateView3D.cs:1600-1606`):** `Scale.x * Scale.y * Scale.z` matches the full 3×3 determinant sign (`Rotation` is unit quaternion). Negative-scale bones that stay left-handed (`MirroredBoneBlendTests.ABoneOfOneHandStillBlends`), turning/flipping monsters (`SO(3)`), and mirrored weapons blend normally. Snap choice `t < 0.5f ? a : b` is monotonic per update at ×1/×2/×4 and clamps to `Alpha = 1.0` on Esc pause.
   - **Portraits (`BattlePortraits.cs:975-985,1766-1830`, `PortraitSelfTest.cs:215-250`):** `AnchorShare = 0.05f` and `PartShare = 0.22f` are named constants with rationale. Real separate parts (Gui's arms, Geneaux's tentacles, Echuilles's Sinscales, Sin's Fin) keep their own models; anchor boxes (Gui's head `0.5×0.2×0.4` on `186`-unit body, and Seymour Flux's Mortiorchis `0.4×0.1×0.4` on `146`-unit body) picture their part on the body cleanly. Reuses existing cached `DrawList` and shared atlas/canvas `RenderTexture`s (no per-frame rebuild, no RT leak, zero heap alloc).

## Pictures and clips

- **Ipiria (`22,1,0`, `m023`):** new 60 fps clips in `.scratch/battle-models/review/clips/fixed-{rem,cla}-x{1,2}.mp4` (480 frames each, 1,920 total). Visually verified former glitch frames (`0029`/`0033`/`0224`/`0228` rem-x1, `0066` rem-x2/cla-x2) and pixel-scanned all 1,920 frames: 0 explosions, no pinch, no pop.
- **Portraits (`.scratch/battle-models/review/portraits/`):** Sinspawn Gui (`27,0,0`) and Seymour Flux + Mortiorchis (`65,0,0`), both Remastered and Classic. Gui Head fills 90% of disc (`framed part of its body (head point)`); Mortiorchis fills 87% (Rem) / 83% (Cla) (`framed part of its body (head point)`).

## Checks (at `69841a34`, after merging `ffxu-dev`)

- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Battle|Portrait|Ctb|Anim|Multipart|MirroredBone|SpikeCensus|PoseSelfTest"`: **279/279 passed, 0 failed, 0 skipped**.
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3/3 exact map/update match, median/worst mean RGB diff `6.897 / 9.381` (within 12/255).
- **Ipiria & lizard spike census (`x-boss`, post-fix `9892d3d2`):**
  - `m023` Rem×1: 749 upd / 3945 frames, **0 drawn faults (0+0)**, 275 hand switches.
  - `m023` Rem×2: 1341 upd / 3841 frames, **0 drawn faults (0+0)**, 549 hand switches.
  - `m023` Cla×1: 750 upd / 3957 frames, **0 drawn faults (0+0)**, 271 hand switches.
  - `m023` Cla×2: 1426 upd / 3903 frames, **0 drawn faults (0+0)**, 554 hand switches.
  - `m022` (`90,12,0`), `m025` (`34,0,1`), `m027` (`63,0,0`), `m239` (`88,0,12`): **0 drawn faults (0+0)** each.
- **Cost (`x-left`, `--exclusive`, `--bench=battle --devsave=37 --battle=22,1,0 --look=remastered`):**
  - `209.8 fps, p99 6.64 ms; work 4.36/5.86/6.20 ms, render 1.22/1.59/1.78, gpu 3.24/3.68/3.69 (mean/p95/p99); 610 draws, 1.2 KB GC a frame` (vs pre-review `4.49/6.04`, `1.17/1.61`, `3.28/3.67`, `1.1 KB GC`; flat, 0 GC added by pose/portrait changes, IL2CPP-safe).
  - `GPU during the run: others 0.5% on average, 1.3% at most (06:20:30 gnome-shell:1.3), over 13 samples; GPU busy 53% on average; shader clock 800-1740 MHz, memory clock 100-875 MHz; box CPU busy 26% on average, 37% at most`.

## Owner check

In Mi'ihen Oldroad's Ipiria fight (`mihn04_b`) at ×1 and ×2, both Remastered and Classic: watch Ipiria's idle for ~10 s — no giant teal polygon or spike shooting from its mouth and no tail/tongue pinch. In Sinspawn Gui (`kino02`) and Seymour Flux (`mtgz02`): Gui's Head and Mortiorchis each have a proper CTB portrait.

## Follow-ups

1. **`m140` (`76-0-0`, `/map/ssbt/ssbt03/`) same-hand turn faults:** element 54 (`det 0.224 -> 0.215`, same positive hand, 0 hand switches, repeating every 80 updates at `alpha ~0.16`) is a different class (same-hand rotation/branch jump at an idle loop seam, not mirrored or collapsed bones).
2. **`RetargetJob.Blend` (`Runtime/Animation/RetargetJob.cs:331-347`):** out of scope for B191, but still lerps signed `Scale` linearly when `ScaleFromGame != 0`; if a retargeted model ever mirrors an element, it should apply the same opposite-hand snap.
