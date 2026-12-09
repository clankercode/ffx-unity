ready 33830e1f

# B203 retarget-snap

## Audit & fixes
Audited every bone-transform blend in `Assets/FFXU/Runtime/` and unified B191's snap rule into one Burst/IL2CPP-safe helper:
- **Shared helper (`Runtime/PoseJobs.cs:23-102`):** `PoseBlend` (`IsCollapsed`, `NeedsSnapDet`, `OtherHand`, `ScaleAxisFlips`, `ShouldSnap`, `PickFirst`, `MixRotation`, `BlendTRS`). Opposite-hand, axis-sign-flipping, collapsed/sheared-flat (`|det| < 1e-4*|x||y||z|`), or near-singular (`|det| <= 1e-6`) poses snap to `t < 0.5 ? a : b`; same-hand solid poses blend.
- **Retarget path (`Runtime/Animation/RetargetJob.cs:63-104,148-438`, `RetargetRig.cs:51-62`):** `DecodeMatrix` collapses sheared-flat matrices (`Hidden=1, Snap=1`) and flags `|det| <= 1e-6`; `RetargetJob.Blend` uses `PoseBlend.BlendTRS`; `Execute` propagates transition snap via a 256-bit register bitset to descendants (including `ShrinkHidden==0`, `HasFollowers`) and sets `Output.Solid = SnapOnly` for `BodyOverride` safety without stepping solid children of permanently hidden bones; `AimDirection` skips slerp and uses same-update base when either endpoint snaps.
- **Unified across all other bone blends:** `NativePose` (`PoseJobs.cs:167-316,722`), `StateView3D.Pose`/`FromBoneMatrix`/`RetargetGameC`/`GameBonePose`/`BoneDriver` (`StateView3D.cs:847-884,1618-1636,2166-2172,3045,3106-3180`), attach blends (`RetargetRig.cs:666-739`, `RetargetRigView.cs:282-320`), `RetargetReport.cs:228-272`, `AnimClip.cs:201`, `ReserveIdle.cs:114-126`. Verified safe without changes: `RootScale` (unsigned), `ClipLayerJob` (unit rotations), `ClothChains`/`ClothView`/`PartyHairRuntime`, ragdoll rigid bodies.
- **Census (`SpikeCensus.cs`, `PoseSelfTest.cs`):** added `--pose-spikes-all` for field/retargeted actors; require `|det| >= 1e-6` before calibrating `GameUnit`/`DrawnUnit`. Docs: `docs/dev-tools.md:122-145`.

## Live census (before `ae0fcd52` -> after `20cd983a`/`33830e1f`)
Ipiria `m023` (`--devsave=37 --battle=22,1,0 --rig-seam=identity`, 12 s idle; `total (game-hidden + own)`):
- Rem ×1: `41 (2+39)` / 133 switches -> **`0 (0+0)`** / 138 switches (`33830e1f`).
- Rem ×2: `107 (1+106)` / 242 switches (`89 (0+89)` clip run) -> **`0 (0+0)`** / 266 switches (`e91c20a9`).
- Rem ×4: `181 (1+180)` / 342 switches -> **`0 (0+0)`** (x-left `20cd983a`, 306 switches); x-boss `33830e1f` (544 switches): 0 dips/turns/jumps (40 game-hidden + 4 1-update game mirror flips at full size).
- Cla ×1/×2/×4: `0 (0+0)` / `0 (0+0)` / `64 (64+0)` (0 own faults).
- HD field (`devsave=7, 15, 27`, `c101..c106`) & `anim-wave` clip overrides (`c101`, `StandInHumanoid`): 0 switches, **0 drawn faults**.

Evidence in `.scratch/retarget-snap/`: `before-ipiria-x2-spike.png`, `after-ipiria-x2-clean.png`, `before-ipiria-rem-x2.mp4`, `after-ipiria-rem-x2.mp4`.

## Checks, cost & review
- `tools/unity.sh check`: `FFXU compile ok` (`33830e1f`).
- `tools/unity.sh test EditMode "Retarget|Mirrored|Pose|Anim|ModelDetail|Hair|Cloth"`: **150/150 passed**, 0 failed (5 env-gated skipped; 7 new tests in `MirroredBoneBlendTests.cs`).
- `python3 -I tools/check-privacy.py`: clean.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, exact match, median/worst RGB diff `6.889 / 9.168`.
- Cost (`x-left --exclusive`, `--bench=field --devsave=15 --high-detail-field-models=on --look=remastered`, `klyt00`, `others 0.5%`, `shader 800-2020 MHz`, `mem 100-875 MHz`, `CPU 25%`): before `work 4.35/6.45`, `render 1.17/1.69`, `gpu 3.43/5.13` ms (`0.6 KB GC`) -> after `work 4.36/6.49`, `render 1.14/1.68`, `gpu 3.44/5.11` ms (`0.6 KB GC`), mean/p95 (flat).
- Review (`57170ff4`): 0 Critical, 3 Medium, 5 Minor — all fixed (`e91c20a9`). Lua: untouched (Burst pose layer; `ffxu.anim` benefits automatically).
- Left in `.scratch/retarget-snap/`: `PROMPT.md`, `REPORT.md`, and the 4 cited stills/clips.

## Owner check
Ipiria battle (`mihn04_b`) with `--rig-seam=identity` at ×1/×2/×4 (both looks) and busy HD field rooms (`--high-detail-field-models=on`, with/without `anim-wave`): no tongue spikes or bone collapses.
