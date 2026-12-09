ready 408058f2

# B173 `anim-readers-2`: Every bone reader works on a replacement model (animation layer, lane 8)

Every remaining bone/skeleton reader in spec §2.3 now reads through `IRigView` (implemented on replacements by `RetargetRigView`, on identity-mapped models by `RigMappedView`, and on Classic by `ClassicRigView` with zero extra work or allocation). Merged `ffxu-dev` (`90aef8f6`, including B158 `hd-faces` and B171 `menu-leftovers`), resolving `ClothView.cs` in favour of both B158's `TickSwappedActor` and B173's replacement skip + PS2 cloth sampling.

## Readers moved (before → after)

| Reader | Before (`90aef8f6`) | After (`408058f2`) | What changed |
|---|---|---|---|
| **Replacement `IRigView`** | `StateView3D.AttachStandIn` set `MappedView = null`, so `world.RigView(slot)` fell back to `ClassicRigView` (`Mapped == false`) | `Animation/RetargetRigView.cs` (`L1–L328`), `StateView3D.cs:816` (`n.RetargetView`), `ActorNode.View` (`StateView3D.cs:1517`) | Full `IRigView` for `StandInHumanoid` and any retargeted replacement: canonical bone lookup, posed socket nodes (`Socket.<name>` or canonical bone), skinned renderers, skeleton/rest list, pre-override game pose, ragdoll game grip & return target. Never created on Classic. |
| **Ragdoll models & plan** | `Battle/Ragdolls/RagdollModels.cs:106` (`world.Skeleton`, `world.ActorModel`); `RagdollPlan.cs:260` (`ClassicLibrary.Instance.Parts`) | `RagdollModels.cs:104–135` (`world.RigView(slot)` + `Of(IRigView, ...)`); `RagdollPlan.cs:245–354` (`Measure(IRigView, ...)`) | Builds ragdoll bodies/joints from the shown model's `IRigView.Skeleton` + `IRigView.SkinnedRenderers` (caches replacement plans under `name + "#replacement"`). Classic calls `ClassicRigView` for bit-identical plans. |
| **Ragdoll weapon grip, nearest bone, reference part, return target & run cycle** | `Battle/Ragdolls/RagdollDirector.cs:798,805,817,902,908,918,1099,1408` (`Array.IndexOf(body.Elements, ...)`, `GameBonePose`, `world.PosedPart`, `world.GamePose`) | `RagdollDirector.cs:788–956,1023–1060,1126–1127,1433–1435` (`rig.BoneIndexForElement`, `rig.RagdollGameGrip`, `rig.WeaponReturnTarget`, `rig.PosedPart`, `rig.GamePose`, `rig.GameElementPose`) | `RetargetRigView` maps held weapon elements to canonical hand bones, carries the game grip onto the shown hand bone frame (pose-invariant so `TakeUp` works while lying), computes pre-override socket return targets from `_buf0` so `HandBack` has zero pop, and records run cycles in the shown skeleton's pose space. |
| **Lane 5 follow-up: `BodyOverride` before socket reads** | `RetargetJob.cs` wrote pure game globals; `PlaceOnSockets` ran only before `AfterActors`, ignoring ragdoll overrides | `RetargetJob.cs:112,199–217`, `PoseJobs.cs:590,609,739`, `StateView3D.cs:347,2075–2088,2391–2430` | Non-direct `BodyOverride` blends into `RetargetJob` globals (while keeping `Output`/`_buf0` as pure game pose for `GamePose` / `WeaponReturnTarget`); `Direct` overrides set `BoneDriver.DirectOverride = true` (falling back to live Transforms) and defer socket placement via `_directSocketProps` right after `AfterActors`. |
| **Cloth modes & unmapped helper chains (Lane 5 follow-up)** | `Effects/ClothView.cs:247` matched PS2 cloth on all non-swapped actors; `StandInHumanoid`'s `Tail_1..Tail_End` sat at rest | `Animation/ClothChains.cs` (`L1–L408`), `Animation/RigMap.cs` (`RestPositions`/`RestRotations`), `Animation/RetargetRig.cs:192–225` (chain retargeting), `Effects/ClothView.cs:249–256,573–673`, `StateView3D.cs:348,817,2014–2042` | Added `ClothMode` (`Game`, `Physics`, `Off`; `--anim-cloth=game\|physics\|off`) and `ClothChainDriver` driving unmapped hair/cloth/tail chains on replacements (game-clock Verlet in `Physics`, PS2 cloth motion/point sampling via `ClothView.TrySamplePoint`/`TrySampleActorClothMotion` in `Game`, rest in `Off`; 0 B/frame GC; never created on Classic). `ClothView` skips `IsReplacement` actors (zero `_unmatched` warnings) while preserving B158 `TickSwappedActor` for `c00x -> c10x`. |
| **CTB portraits & framing** | `UI/Battle/BattlePortraits.cs:467,706,811,1287,1436,1567` and `PortraitFraming.cs:85` matched `"SkeletonNode_<element>"` strings and `a.Bones` | `BattlePortraits.cs:478–596,825–874,952–979,1430–1530,1643–1728,1795–1829`, `PortraitFraming.cs:93–185` (`PortraitBody.Sample(model, IRigView?, most)`) | Frames canonical `Head`/`Neck` bones and sockets through `IRigView` (`FindHeadFromRig`, skipping auto-cloth chains like `Tail_1` when estimating crown), and matches `PortraitBody.Sample` head bone by `Transform` reference via `rig.SkinnedRenderers`. Classic keeps pre-seam path unchanged. |
| **`BodySampler` & `PyreSmoke`** | `Effects/Remaster/BodySampler.cs:102` iterated `ClassicLibrary.Instance.Parts`; `PyreSmoke.cs:252` passed `world.ActorModel(slot)` | `BodySampler.cs:28–100` (`Sample(IRigView, ...)`), `PyreSmoke.cs:249–282` (`OnEvent` + drawing-only `TriggerFromRig`) | Samples the shown model's `SkinnedMeshRenderer`s through `IRigView.SkinnedRenderers` (Classic falls back to `ClassicLibrary.Instance` when `rig` is non-replacement for bit-identical output). |
| **`LoopSubdivider` (classic-only)** | `StateView3D.cs:1118` ran `SyncAttachedDetailMesh(inst)` before `Attach(node)` | `Look/ModelDetail/LoopSubdivider.cs:21–33` (`ShouldSmooth(IRigView?, ...)`), `StateView3D.cs:1124–1144` | Reordered `Attach(node)` before `SyncAttachedDetailMesh(node)` and gated smooth-hands subdivision so replacements skip `LoopSubdivider`. |
| **`GameFramesMovers` & remaining §2.3 audit** | `Effects/GameFramesMovers.cs:120` iterated `inst.Parts`; `GroundShadowView.cs:242` called `world.Skeleton(...)` | `GameFramesMovers.cs:67,116–137` (`rig.SkinnedRenderers`); `GroundShadowView.cs:242,476` (`warmRig.Skeleton`); `CameraModes.cs:686`; `IRigView.cs` (`RigReadAudit`) | Removed the last `world.Skeleton` warm-up call in `GroundShadowView`, moved `GameFramesMovers.BoneMiddle` onto `IRigView`, and added zero-alloc `RigReadAudit` counters covering every §2.3 reader. |
| **Lane 5 review: non-uniform root scale** | `Animation/RetargetRig.cs:510` multiplied `holderRoot.lossyScale` component-wise into world-space offset | `Animation/RetargetRig.cs:559–568` (`holderRoot.TransformVector((Inverse(holderRoot.rotation) * viaRot) * relPos)`) | Converts the unmapped relative offset into `holderRoot`'s local space before applying `TransformVector` so rotated + non-uniformly scaled holders match full matrix multiplication. |
| **Lane 5 nit: `StateView3D.cs:2008`** | Passed `holder.FramePrevious` and `retarget.LastAlpha` to `ElementFrame` without the `prop.FramePrevious != null` guard | `StateView3D.cs:2097` (`ElementFrame(..., prev, decoded, alpha, ...)`) + `RetargetRig.cs:532–545` (decodes `previous` if a same-update call previously cached `HasPrev = false`) | Passes the guarded `prev` and `alpha` to `ElementFrame`, keeping `ElementFrame` and `GameElementWorldPose` on the same blend moment across prop warps and motion cuts. |

## Classic-equal & replacement EditMode tests (`408058f2`)

New suite: `unity/FFXUnity/Assets/FFXU/Tests/EditMode/AnimReadersTests.cs` (13 tests):
- **Classic-equal (bit-identical through `ClassicRigView`):**
  - `RagdollPlanAndGripThroughClassicRigViewMatchDirectClassicBitEqual`
  - `BodySamplerThroughClassicRigViewMatchesDirectInstanceBitEqual`
  - `PortraitBodyThroughClassicRigViewMatchesDirectInstanceBitEqual`
  - `LoopSubdividerStaysClassicOnlyAndSkipsReplacements`
- **Replacement (`RetargetRigView` / `StandInHumanoid`), cloth, overrides & lane 5 fixes:**
  - `ReplacementStandInBuildsRagdollPlanGripAndReturnTargetThroughRigView`
  - `BlendedAndDirectBodyOverridesUpdateSocketReadsOnReplacement`
  - `UnmappedSocketOnNonUniformlyScaledTurnedHolderMatchesMatrixReference`
  - `ElementFrameWithoutPropPreviousEvaluatesUnmappedRelationAtT1`
  - `ClothChainDriverDiscoversPonytailAndDrivesPhysicsAndOffModes`
  - `RetargetRigMapsMatchingGameChainsIntoBurstJob`
  - `PortraitsFrameStandInHeadAndSamplePortraitBodyThroughRigView`
  - `PortraitFindHeadFromRigEstimatesCrownWhenModelLacksHeadTopBone`
  - `BodySamplerSamplesReplacementSkinnedRenderersAsPosed`

Test & build results at `408058f2`:
- `tools/unity.sh check`: **FFXU compile ok**.
- Filtered EditMode (`Rig|Anim|Retarget|Pose|Ragdoll|Cloth|Portrait|BodySampler|GroundShadow|Camera|ModelDetail`): **288 passed, 0 failed, 3 skipped (291 total)**.
- Full EditMode suite (`tools/unity.sh test EditMode`): **2372 passed, 0 failed, 13 skipped (2385 total)** — stamped `/data/projects/ffx-unity/.scratch/proven/editmode-d97bc71ca12a29bb-aa99873cd3a9fe30`.
- `tools/unity.sh build linux64`: **Succeeded (0 errors)**.

## Live verification & replacement pictures (`408058f2`)

Every check below ran on `x-left` at `408058f2` with `0 exception/error line(s)` from `log-scan`:

1. **Battle replacement readers** (`--devsave=12 --language=en --assume-focus --battle=34,0,0 --anim-standin=all --selftest-anim-readers --anim-readers-shots=shots --mute`, `logs/battle-anim-readers.log`):
   - **PASS:** `pyreflies=256 fell=True returned=True handBack=0.03 weaponJump=0.09`
   - Portraits: all 3 stand-in party members (`slot 0..2`) framed `person (rig)` on their heads/visors; both fiends (`m209` `midpoint`, `m080` `frame-all`) framed cleanly.
   - `RigReadAudit.Summary()`:
     `rig-readers: ragdollModels=5(mapped=3) ragdollGrips=2(mapped=2) ragdollRuns=0(mapped=0) clothChains=4744(game=0,phys=4744) portraitHeads=3(mapped=3) portraitBodies=2(mapped=0) bodySamplers=1(mapped=1) loopSkipped=11 cameraEyesMapped=0 groundShadowsMapped=4 sockets=4933`
   - Pictures visually inspected:
     - `shots/battle-portraits.png`, `shots/portraits-atlas.png`: CTB portraits framing all 3 stand-ins' heads (Yuna with staff, Wakka with blitzball) plus fiends.
     - `shots/battle-pyreflies.png`: golden/blue pyrefly burst sampled from 256 surface points on Tidus stand-in's posed body via `BodySampler(IRigView)`.
     - `shots/battle-ragdoll-lying.png`, `shots/battle-ragdoll-back.png`: Tidus stand-in lying on the floor (sideways in CTB portrait) and standing back up with weapon in hand.
2. **Field cloth & hair** (`--devsave=7 --language=en --assume-focus --anim-standin=all --selftest-anim-readers --anim-readers-field --anim-readers-shots=shots --mute`, `logs/field-anim-readers.log`):
   - **PASS:** `field cloth physicsMax=70.0deg gameMax=70.0deg unmatched=0`
   - `RigReadAudit.Summary()`:
     `rig-readers: ragdollModels=0(mapped=0) ragdollGrips=0(mapped=0) ragdollRuns=0(mapped=0) clothChains=5172(game=1716,phys=3456) portraitHeads=0(mapped=0) portraitBodies=0(mapped=0) bodySamplers=0(mapped=0) loopSkipped=13 cameraEyesMapped=0 groundShadowsMapped=0 sockets=0`
   - Pictures visually inspected:
     - `shots/field-cloth-physics.png`, `shots/field-cloth-game.png`: Tidus stand-in running in Besaid with ponytail (`Tail_1..Tail_End`) trailing behind head, matching ground shadow, and zero `_unmatched` PS2 cloth warnings.
3. **R5 ragdoll self-test (`--devsave=12 --language=en --assume-focus --selftest-ragdolls --battle=34,0,0 --party=01000405ff020306 --mute`):**
   - **Classic models** (`logs/ragdolls-classic.log`): **PASS** — `17 check(s), 0 failed; 3 fall(s), 1 hand-back(s), 1 push(es), 3 shove(s), 2495 physics steps; 0.157 ms/f, 0 bytes` (`w004` lying grip `0.07`/`0.04`, hand-back jump `0.08`, from game `0.00`; `w066` `0.00`/jump `0.02`; bone hand-back `0.03`).
   - **Stand-in replacements (`--anim-standin=all`)** (`logs/ragdolls-standin.log`): **PASS** — `17 check(s), 0 failed; 3 fall(s), 1 hand-back(s), 1 push(es), 3 shove(s), 2496 physics steps; 0.097 ms/f, 0 bytes` (`c001`/`c002`/`c005` 31 bones, 15 bodies; run cycles recorded via `IRigView.GamePose` for all 3 stand-ins; `w004` lying grip `0.10`/`0.02`, hand-back jump `0.12`, from game `0.00`; `w066` hidden-at-fall taken on return, jump `0.02`, from game `0.00`; bone hand-back `0.06`).
   - Unobstructed stand-in ragdoll pictures visually inspected: `shots/ragdoll-standin-lying.png` (Tidus stand-in flat on the floor holding sword and shield, CTB portrait sideways) and `shots/ragdoll-standin-back.png` (back on his feet in battle stance with both weapons in hand).
4. **Classic exact sweep** (`tools/xleft.sh sweep 7 15 27`, `logs/sweep-report.md`):
   - **3/3 PASS exact** (`3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB: 6.896 / 9.164`): save 7 `9.164`, save 15 `6.896`, save 27 `6.669`.

## Cost (`x-left --exclusive`, 1861×1024, Vulkan, RX 5700 XT, `408058f2`)

Battle bench (`--devsave=12 --battle=34,0,0 --look=classic`, matching lane 5 `anim-drawn-moment`'s `a5e5e11e` setup):

| Mode | FPS | Main work (ms, mean / p95 / p99) | Render thread (ms, mean / p95 / p99) | GPU (ms, mean / p95 / p99) | GC (KB/f, Gen0) | Draws |
|---|---:|---:|---:|---:|---:|---:|
| Battle Classic (`--look=classic`) | 302.9 | 2.912 / 4.374 / 4.767 | 1.016 / 1.299 / 1.439 | 1.522 / 1.568 / 1.585 | 0.892 (0) | 362 |
| Battle stand-in (`--look=classic --anim-standin=all`) | **383.9** | **2.361 / 3.202 / 3.619** | **0.763 / 1.047 / 1.232** | **1.477 / 1.521 / 1.537** | **0.845 (0)** | 262 |

- **Against budget (+0.25 ms mean guide, Classic unchanged):** stand-in main-thread work is **−0.551 ms mean / −1.148 ms p99** vs Classic (and **−0.008 ms mean / −0.013 ms p99** vs lane 5 `anim-drawn-moment`'s `2.369 / 3.161 / 3.632 ms`), even with `RetargetRigView` and `ClothChainDriver` active on all 3 stand-ins every frame, with **0 Gen0 collections** and **−0.047 KB/f GC** vs Classic.
- **Verbatim `GPU during the run` lines:**
  - `battle-classic`: `GPU during the run: others 0.6% on average, 1.4% at most (15:52:56 gnome-shell:1.4), over 10 samples; GPU busy 34% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 26% on average, 37% at most`
  - `battle-standin`: `GPU during the run: others 0.6% on average, 1.4% at most (15:54:14 gnome-shell:1.4), over 10 samples; GPU busy 42% on average; shader clock 800-805 MHz, memory clock 100-875 MHz; box CPU busy 26% on average, 38% at most`

## Lua vs C# boundary (spec §4.6)

Per spec §4.6, all bone/retarget/ragdoll/cloth/portrait/body-sampler readers stay in C#/Burst (zero per-frame/per-bone Lua overhead; zero per-frame managed allocation). Mod-facing Lua animation hooks (`ffxu.anim`) belong to lane 7 (B172).

## Left in `.scratch/anim-readers-2/`

- `shots/`: `battle-portraits.png`, `portraits-atlas.png`, `battle-pyreflies.png`, `battle-ragdoll-lying.png`, `battle-ragdoll-back.png`, `ragdoll-standin-lying.png`, `ragdoll-standin-back.png`, `field-cloth-physics.png`, `field-cloth-game.png`.
- `logs/`: `battle-anim-readers.log`, `field-anim-readers.log`, `ragdolls-classic.log`, `ragdolls-standin.log`, `sweep-report.md`.
- `bench/`: `bench-battle-classic.json`, `bench-battle-standin.json`, `battle-classic.log`, `battle-standin.log`.
- Run folders on both `x-left` and `x-boss` cleaned (`tools/xleft.sh --host <box> clean --all`).

## Follow-ups for lanes 9–10

1. **Creature / non-humanoid rigs (lane 9):** `RetargetRigView` and `ClothChainDriver` work on arbitrary canonical/unmapped skeletons via `RigMap`, while `BattlePortraits.FindHeadFromRig` looks for a `Head`/`Neck` bone or `Socket.Head` (falling back to classic bounds for creatures without `Head`). Lane 9's creature rig maps should populate canonical `Head` (or a `Head` socket) for fiends/aeons whose portraits frame a head.
2. **Explicit `ClothChainSpec` tables in `.rig.json` (lanes 9–10):** `ClothChainDriver` currently auto-discovers unmapped `Tail`/`Hair`/`Cloth`/`Skirt`/`Cape`/`Scarf`/`Ribbon`/`Tassel`/`Braid`/`Ponytail` chains and drives `ClothMode.Game` from actor-level PS2 cloth motion; content packs with explicit PS2 vertex bindings can pass `ClothChainSpec` with `Ps2Model`/`Ps2Piece`/`Ps2Vertices` to bind individual chain links directly to `ClothView.TrySamplePoint`.
3. **B172 clip overrides + ragdoll/cloth interaction:** `ClothChainDriver` ticks after `AfterActors` (using the live shown parent bone transforms) and `RetargetJob` blends non-direct `BodyOverride` before socket reads; once B172 lands clip overrides, verify clip-override poses feed both `ClothChainDriver` and `PlaceOnSockets` on the same frame.
