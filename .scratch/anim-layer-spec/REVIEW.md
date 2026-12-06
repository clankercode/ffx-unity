review anim-layer-spec: land with follow-ups
01cbc7c52b5818f2a72a6778240ac33f408e1f23

# Review: lane B132 `anim-layer-spec`

Reviewed from `045076a5` against `docs/lanes/briefs/B132-anim-layer-spec.md`, `docs/lanes/RULES.md`, today's runtime
and native code, and the lane's own census/labelling/prototype scripts and bench JSONs. All spec errors were fixed in
five atomic commits; no runtime code was changed.

## Findings and fixes (one commit each)

1. **Code survey errors and missed bone/motion readers (`d2cf7c94`):**
   - §2.2 conflated zero-matrix bone shrinking (`BoneDriver.GameGlobal` `HiddenScale = 1e-3f`, `TickRigid` `1e-4f`)
     with `HiddenParts.cs` (`Ch_ModelSetHide` model-id bitmask via `_AlphaThreshold`, remapped by
     `ModelDetailSettings.RemapHiddenPartsMask`).
   - §2.2 named a non-existent `RagdollBody.HandBack` (actual: `RagdollDirector.HandBack`, `RagdollReturn` in
     `RagdollTiming.cs`, and `WeaponVerdict.HandBack` in `RagdollBody.cs`).
   - §2.3 misstated `StateView3D.GameBone` as placing normal held weapons (normal held weapons use the game's own
     `Actor.World` in `UpdateActors`; `GameBone`/`GameBonePose` are called only by `RagdollDirector` for ragdoll grip
     and nearest-bone fallback).
   - §2.3 missed: `StateView3D.GamePose` / `BoneDriver.Present` (read by `RagdollDirector:1388` to record the get-up
     run cycle), `StateView3D.GameBonePose`, `Runtime/ActorGroup.cs` (the weapon group named in the brief),
     `HighDetailClothDrape.cs`, `BattlePortraits.cs` lines 1279-1330 (`FindFace`/`HeadElement`), 1425-1474 and 1529,
     `PortraitFraming.cs` (`PortraitBody.Sample` matching `"SkeletonNode_<element>"`), `LoopSubdivider.cs`
     `DetectHandBoneIndices` (`maxAbsX >= 2.0f` FFX-unit heuristic), plus non-pose `Motion`/`Parent` readers
     (`MapView`/`MapMarkers`, `LoadingModel`/`LoadingScreen`, `StateOverlay`, and diagnostic self-tests).
   - §2.1 clarified `ffxu_classic_character_points` export in `native/ffx-unity-core/src/abi/classic.rs` and the exact
     `ffx-chara` motion fields (`HOKAN` `+0x73a`, remaining hokan `+0x752`, live clip start/end/length
     `+0x718`/`+0x71c`/`+0x720`; game memory holds no previous motion id/frame).
2. **Census and attachment point counts (`a7f896c6`):**
   - §2.4 falsely claimed points `0x10`/`0x11` are on all people; re-running `points.py` showed they appear on only
     9/35 party models, 0/224 NPCs, and 323/341 monsters (`0x2`/`0x3` are on all 249 people with points).
   - §2.4 and §4.1 contradicted each other on point-free party models (9 vs 10): `c051` has 0 points, making 10
     point-free party models (`c051`, `c902`-`c907`, `c921`, `c922`, `c999`). Confirmed `c121` and `c921` share a
     parent list (6 override entries cover 7 models).
   - Reconciled the census table's 859 `.chr` models with 856 skeletons (3 `skl` files have 0 bones; 204 of 856 with
     skeletons have own motions, 207 including the 3 boneless `skl` files).
3. **Baseline citations and unfinished self-test caveats (`87cf8df1`):**
   - Baseline method follows "frame time is work, not the gap" (`main_work_minus_present_wait`, `render_thread`,
     `gpu_frame`, `probe/pose/*` all verified against the four bench JSONs; fixed `kami01` GPU p99 `0.88` -> `0.87`).
   - Added the missing `GPU during the run` lines per `RULES.md` (all four x-left exclusive runs clean: others
     <= 0.7% max, box CPU <= 33% max).
   - Qualified the x-boss `--selftest-pose` timings: saves 7 and 22 timed out at 150 s (exit 124; only save 9 passed),
     and x-boss hidden runs are not cited frame times per `RULES.md`. Noted main-thread `pose/locals.pack` (~0.13 ms
     on Luca update frames) in §4.8.
4. **Design contradictions and missing seams (`5746d489`):**
   - Resolved §4.4 vs §10 Q6 lag contradiction: retargeted game poses still blend `past`/`present` by `Alpha` (keeping
     the one-update lag); only extrapolating clip overrides drop it.
   - Separated zero-matrix bones from `HiddenParts` model-id masks in §4.2/§4.6.
   - Fixed §4.3 hokan blending (cross-fade from last drawn pose over `HOKAN`/`+0x752`, using live clip start/length
     `+0x718`/`+0x720`).
   - Fixed §4.5 seams: weapon socket re-placement on replacements vs `Actor.World` in Classic, `ActorGroup` unchanged,
     `RagdollDirector` `GamePose` run cycle in game space, `PortraitBody.Sample` moving off `"SkeletonNode_"` onto
     `IRigView`, and `LoopSubdivider` staying classic-only.
   - Flagged in §4.6 that FFXU has no content-pack / AssetBundle loader yet (design §11.2 unbuilt), broadened Lua
     motion exposure to `ffxu.state.battlers[i]` and `ffxu.anim.actor(slot)`, fixed `tools/sweep.sh` ->
     `tools/xleft.sh sweep` in §4.7, and added an out-of-scope note in §6 for the grouped effect-texture and 3D-object
     speed items.
5. **Lane dependencies and owner questions (`01cbc7c5`):**
   - Fixed §9 lane 1 (`Eyelid.*`), lane 2 (actual `ffx-chara` fields), lane 3 (socket prop placement), lane 7
     (minimal pack/bundle loader + dependency on lane 2 if Q7 approves), lane 8 (`PortraitBody.Sample`, `GamePose`),
     and gating of lanes 2 and 6 on Q7/Q8.
   - Fixed §10 Q6 (clip lag) and Q7 (snapshot fields) and added lead defaults to Q2, Q4, Q5, Q6, Q7, and Q8 so all 8
     owner questions can be answered in one line.

## Numbers re-run

Extracted `chr/*.chr` and `resident*.mgrp` temporarily from `FFX_Data.vbf` into `.scratch/anim-layer-spec/review-tmp/`
(deleted afterwards) and re-ran the lane's scripts and Rust prototype (`rustc -O -C lto=yes -C codegen-units=1`):

- **Census (`census.py`, `families.py`, `match.py`):** 856 skeletons of 859 models (3 boneless `skl`), 283 topologies,
  204 skeleton models with own motions (207 total), 473 borrowing; `k004` 55 users, `k014` 43; `n003` vs `k004` 52/68
  parents match (first diff 13); `c004` == `m112` parent list (156 bones); `c121` == `c921` parent list (278 bones).
- **Points & labelling (`points.py`, `label.py`):** `npc` 220/224, `pc` 21/35 -> 241/259 automatic, 250/259 with
  shared parent lists; `mon` 4/341 as people (`m124`, `m248`-`m250`); `0xe == 0x5` 243/248, `0xf == 0x4` 228/245;
  `0x10`/`0x11` 9/35 `pc`, 0/224 `npc`, 323/341 `mon`.
- **Prototype (`proto/src/main.rs`, 20k iters, x-boss, 1 core):** identity `c001 -> c001` 0.0280 deg / 0.000000 units;
  `c004 -> m112` 0.028 deg; B frame 2.16-6.91 us (`c001>c001` 3976 ns, `c001>c101` 6752, `c004>c104` 6909,
  `c004>m112` 4509, `n003` 2163, `m230` 5731, `s002` 4807); B update 1.03-3.52 us vs A update 4.33-12.70 us; C frame
  0.21-0.70 us. All within ~1-5% of the spec's table.

## Checks

- `git log HEAD..ffxu-dev`: empty.
- `git diff --stat ffxu-dev...HEAD`: spec, `docs/lanes/BACKLOG.md`, `.scratch/anim-layer-spec/REPORT.md` (plus this
  `REVIEW.md`); 0 runtime files changed.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Line length check on spec: max 120, 0 lines over 120.
- Temporary extracted files deleted; `x-left` and `x-boss` run folders cleaned.

## Follow-ups (outside B132)

1. **Failed Echuilles battle bench & timed-out pose self-tests (saves 7, 22):** pre-existing player/test issues to
   track separately for the lead; no spec figure now rests on an unfinished run without qualification.
2. **Content-pack loader (design §11.2):** decide before lane 7 whether to split AssetBundle/pack loading into its own
   lane ahead of `anim-clip-overrides`.
3. **Throwaway `label.py` L/R naming:** line 57 mapped `hand.R: 4, hand.L: 5` (inverted vs actual bind X signs, where
   `0x4`/`0x7`/`0xf`/`0x14` are left and `0x5`/`0x8`/`0xe`/`0x13` are right); lane 1 (`anim-rig-maps`) must follow
   the spec's verified table in §2.4/§4.5, not `label.py`'s dict keys.
