# An animation layer that survives model replacement: design

Date: 2026-12-07. Status: proposal for the owner to approve (lane B132). No runtime code changes with it.

The owner's ask (2026-12-04): "with animations, would it be worth considering a new animation system to port stuff
to? Something where if we replace the models with new models later, it will 'just work'". The lead's five-point
proposal is in `docs/lanes/BACKLOG.md` ("An animation layer that survives model replacement"). This spec surveys
what moves and reads bones today, measures it, proves the risky parts with throwaway prototypes, and proposes a design
and the lanes to build it.

## 1. Summary

- **Recommendation (approach B, section 5):** FFXU's own canonical rigs, not Unity's Mecanim Humanoid at run time.
  Each game model gets a *rig map* made by a tool: canonical bone names (Unity's `HumanBodyBones` names for people, so
  authors can work in Humanoid tools) and named *sockets* from the game's own attachment points. Each frame a Burst
  job retargets the game's pose, sampled at the drawn moment, onto whatever model is shown, with the method gd-ffx
  already proved (R6). A content pack may replace a motion with its own clip. The clip is keyed by the game's motion
  id and sampled at the game's motion frame and speed.
- **Classic stays exactly today's path.** `StateView3D.BoneDriver` and `PoseJobs.cs` are untouched, the new layer
  runs only for characters with a replacement model, and the sweep stays exact.
- **The risky parts are measured.**
  - *Cost:* retargeting at the drawn moment costs 2.0-6.9 µs per character per frame on one core (scalar Rust
    prototype, 70-232 bones). For 20 characters that is about 0.14 ms before it is split across job workers.
    Today's whole pose step costs 0.24-0.47 ms on update frames.
  - *Maps by tool:* attachment points plus a shape check label 241 of 259 people automatically. With parent lists
    shared between models (c90x from c10x, n199/n200 from n066) the count is 250. About 7 need a small override
    file, and Wakka's 2 models need a looser mirror test.
  - *Kimahri and the Ronso:* Kimahri labels, and the Ronso battle model `m112` has exactly Kimahri's parent list and
    plays his motions. A Kimahri pose retargeted onto `m112` keeps every limb direction within 0.03°.
- **Owner questions:** section 10. **Lanes:** section 9, ten small lanes in order.

## 2. What moves and reads bones today (survey)

### 2.1 What the game hands over

The snapshot's actor record (`unity/FFXUnity/Assets/FFXU/Api/GameStateApi.g.cs`, generated from ffx-rust's
`ffx-state`, filled in `upstream/ffx-rust/crates/ffx-state/src/read.rs` `actors()` and `bones()`):

- `Bones`: per element, its global matrix relative to the character (16 floats); element i is `SkeletonNode_i`.
  The game keeps it in the element table at `+0x88` (`ELEM_GLOBAL`), at most 512 elements.
- `World`: the root's world matrix (record `+0x1d0`).
- `Motion`: the motion playing, `character << 16 | number` (`MOTION_ID`, `+0x72c`).
- `MotionFrame`: its frame, in 1/30 s frames, fractional; 8.8 fixed in the game (`MOTION_FRAME`, `+0x740`).
- `MotionSpeed`: its speed, 1 normal; 8.8 fixed (`MOTION_SPEED`, `+0x750`).
- `Parent`, `ParentBone`: what a weapon or prop is bound to, the holder's slot and element (`BIND_PARENT`,
  `BIND_ELEM`).

The motion id names the character whose motions play, not always the actor itself. In a Besaid field self-test
(save 7), NPC `n172` plays `0x60041027`: character `0x6004` is `k004`, a shared skeleton family. A Tidus field motion
is `0x00011040` (`c001`), and an Echuilles motion is `0x10721000` (`m114`). The layout fields named above are in
`upstream/ffx-rust/crates/ffx-chara/src/layout.rs` (and `motion.rs` for the sequence cursor). That record also holds
state the snapshot does not carry:
- the blend frames into the next motion (`HOKAN` `+0x73a`, `NEXT_HOKAN` `+0x73c`, blend steps left `+0x752`, done bit `+0x194` bit 16;
  game memory does not keep a previous motion id or frame, it steps each bone toward the new clip);
- the active clip's live start, end and length (`+0x718`, `+0x71c`, `+0x720`, 8.8 fixed, `Ch_SetMotionSeq`);
- the loop counters (`MOTION_LOOP`, `MOTION_LOOPS_LEFT`);
- the neck's speed and limits (`NECK_SPEED`, `NECK_LIMIT`) and the automatic mouth (`MOUTH_AUTO_TALK`).

The game also keeps a table of *attachment points* per model in the `.chr` file (`+0x20` offset, `+0x24` count,
16-byte entries: an id, a kind, the element it hangs on, an offset). FFXU already reads them:
- `native/ffx-import/src/chars.rs` (`Point`, `points_in`);
- `native/ffx-unity-core/src/classic.rs` (`character_points`, exported as `ffxu_classic_character_points` in
  `native/ffx-unity-core/src/abi/classic.rs`);
- `BattlePortraits.cs`, which uses point 1 to frame a fiend's face.

### 2.2 Who writes bones

- **`Runtime/StateView3D.cs` `BoneDriver` (from line 1845), created in `CreateBoneDriver` (line 585)**:
  One per character. It maps each `SkeletonNode_<element>` transform of the classic model to its element. `Locals()`
  turns the game's globals into parent-relative poses on update frames. `Tick` blends the last two updates by
  `GameStateView.Alpha`. It sends bones the game leaves unposed to their rest (lane B22), shrinks a zero-matrix bone
  to `HiddenScale` (`1e-3f` in `GameGlobal`, `1e-4f` in `TickRigid`) and poses rigid parts (B46). The B71 past-reuse
  is here too. Separately, **`Runtime/HiddenParts.cs`** reads `FfxGame.HiddenPartsInto` (`Ch_ModelSetHide` model-id
  bitmask, not bone matrices) and cuts away submeshes via `_AlphaThreshold`, remapped for `c10x` by
  `Runtime/Look/ModelDetail/ModelDetailSettings.cs` (`RemapHiddenPartsMask`).
- **`Runtime/PoseJobs.cs` (lane B77)**: The Burst work: `ComputeLocalsJob` (globals to locals, with B90's
  `RetargetOffset`) and `ApplyBonesJob` (blend and write transforms, only what changed). `PoseBatch` keeps persistent
  `NativeArray`s and one `TransformAccessArray`.
- **`Runtime/Look/ModelDetail/ModelRetarget.cs` (lanes B90, B116)**: Builds `SkeletonRetargetMap` (consumed by
  `BoneDriver` and `ComputeLocalsJob`), matching a `c10x` cutscene model's bind pose to its `c00x` field model in
  5 passes (exact, chain, close, jaw, fingers). It maps a high element to a low element with an offset
  `R_low^-1 * R_high`. The map is pairwise, field only and experimental.
- **`Runtime/Battle/Ragdolls/` (lane R5)**: `RagdollDirector` sets a `StateView3D.BodyOverride` (Direct,
  Weight, OwnsRoot, KeepShown) over a character's driven bones. `RagdollDirector.HandBack` and `RagdollReturn` (in
  `RagdollTiming.cs`) hand the body back to the game's pose; `WeaponVerdict.HandBack` (in `RagdollBody.cs`) judges
  held weapons' jump and `RagdollSelfTest.cs` judges the bones'.
- **`Runtime/Look/ModelDetail/ProceduralBlink.cs`**: Turns eyelid bones, found by `SkeletonNode_` name, on
  `c10x` models.
- **`Runtime/Look/ModelDetail/HighDetailClothDrape.cs`**: Reads `boneWeights` and `bindposes` to drape single-bone
  protruding cloth strips downward on swapped `c00x -> c10x` field meshes.
- **`Runtime/Effects/ClothView.cs` (ported from gd-ffx)**: Draws the game's simulated cloth: PS2 vertex
  positions and weights by segment, matched to the classic mesh's pieces.

### 2.3 Who reads bones

- **`StateView3D.GameBone` (line 1614), `GameBonePose` (line 1634), `GameRoot`**: `a.Bones[element]` matrix blended
  between updates; called only by `RagdollDirector` (`GameGrip`, `GameNearestBone`) for ragdoll weapon grips and
  nearest-bone fallback. Normal held weapons are placed by the game's own `Actor.World` in `UpdateActors`, not via
  `GameBone`.
- **`StateView3D.GamePose` (line 1599), `BoneDriver.Present` (line 2065)**: parent-relative poses of driven bones;
  called by `RagdollDirector` (line 1388) to record a fighter's run cycle (`RagdollModel.Record`) for the get-up run.
- **`StateView3D.PosedPart` (line 1622), `MeasureSize` (line 1771)**: driven bones, game elements; why:
  ragdoll root part; size of a fiend as posed (B22).
- **`StateView3D.Skeleton` (line 1587), `TryResolveSnapshotElement` (line 2292)**: the classic transforms
  with parents, elements, rests; for: ragdolls, shadows, camera.
- **`Battle/Ragdolls/RagdollModels.cs`, `RagdollPlan.cs`**: `world.Skeleton`, `skin.bones`; for: bodies
  and joints from the classic skeleton, and run-cycle storage.
- **`Battle/Ragdolls/RagdollDirector.cs` (lines 798, 917, 930, 1388)**: `Array.IndexOf(body.Elements, w.ParentBone)`,
  `GameBonePose`, `GamePose`; why: which ragdoll bone holds a weapon, its grip and the get-up run cycle.
- **`Runtime/ActorGroup.cs` (lane B108, the weapon group)**: follows `Actor.Parent` chains (not bone matrices) to
  group a character with its held weapons/props for battle target outlines, battle picking, click-to-move and CTB
  portrait slots.
- **`Cameras/CameraModes.cs` (lines 410-421, 668)**: `GameStateView.BonePoint` over `a.Bones`, skinned
  elements only; for: first-person eye (highest skinned bone), third-person body size.
- **`UI/Battle/BattlePortraits.cs` (lines 459-513, 1279-1330, 1425-1474, 1529)**: `SkeletonNode_` names,
  `BonePoint`, attachment point 1 (`HeadElement`/`FindFace`); for: CTB portrait head framing, fiend face box and
  passing `"SkeletonNode_" + element` into `PortraitBody.Sample`.
- **`UI/Battle/PortraitFraming.cs` (lines 91, 120-133)**: `skin.bones`, bind poses and a `"SkeletonNode_<element>"`
  string match for the head bone; for: rest-pose framing classification.
- **`Effects/Remaster/BodySampler.cs`, `Look/ModelDetail/LoopSubdivider.cs` (line 850)**: `skin.bones` and bind
  poses; for: points on the posed body (pyreflies); detecting hand bones (classic FFX-unit `maxAbsX >= 2.0f`
  heuristic) for smooth-hands subdivision.
- **`Look/GroundShadows/GroundShadowView.cs` (lines 235, 418)**: `world.Skeleton`; for: blob and contact
  shadows under feet.
- **`Effects/GameFramesMovers.cs` (line 122)**: `skin.bones`; for: which transforms move each update
  (B27/B36).
- **`GameStateView.cs` `ActorFrame.Bones` (line 343)**: `BonePoint` of every element, blended; for: debug
  markers and `Effects/GameFramesTest.cs`.
- **`Field/ClickToMove/ClickToMoveController.cs` (line 547)**, **`Setup/LoadingModel.cs` (line 291)**,
  **`Map/MapView.cs` (line 869) / `MapMarkers.cs`**, **`Debug/StateOverlay.cs` (line 105)**: non-pose readers of
  `Parent`, `ParentBone` or `Motion`/`MotionFrame` (logs, weapon owner on loading screen, chest state, overlay).
- **Self-tests**: `SelfTests/PoseSelfTest.cs`, `SelfTests/ModelDetailSelfTest.cs`, `Effects/Remaster/FxSelfTest.cs`
  read `a.Bones`, `ParentBone`, `Motion`/`MotionFrame` and `MeasureSize` for diagnostics.

Every reader names classic elements or classic transforms. None of them goes through a name or a socket. This is the
coupling the owner wants gone.

### 2.4 The game's skeletons (census)

This census is a throwaway. The scripts are `.scratch/anim-layer-spec/tools/census.py`, `label.py` and `points.py`.
They ran over the `chr/` folder extracted from the player's own archive into `.scratch` (deleted afterwards; nothing
of it is in git). It covers 856 models with a skeleton (of 859 `.chr` models; 3 `skl` files have 0 bones), which have
283 distinct parent lists. 204 of those 856 models have motions of their own (207 including the 3 boneless `skl` files)
and 473 play another character's.

| Kind | Models | Bones min | max | median | Notes |
|---|---|---|---|---|---|
| party `c` | 35 | 118 | 278 | 218 | Tidus `c001` 136, Kimahri `c004` 156, `c101` 217, `c104` 232 |
| NPC `n` | 224 | 68 | 205 | 78 | most borrow a `k` family's motions |
| monster `m` | 341 | 1 | 481 | 115 | |
| aeon `s` | 29 | 5 | 332 | 104 | |
| skeleton family `k` | 40 | 35 | 244 | 84 | 3 without a skeleton; `k004` lends to 55 models, `k014` to 43 |
| weapon `w` | 79 | 2 | 32 | 4 | bound by `Parent`/`ParentBone` |
| object `f` | 111 | 1 | 121 | 5 | |

**A family is a list of motion channels by bone index, not a skeleton by bone meaning.** A borrower's parent list
differs from its family's. `n003` (70 bones) and `k004` (68) share 52 parents, and the first difference is at
bone 13. So a map from canonical names to elements must be made **per model**, not per family. The tool makes it, so
this costs nothing by hand.

**Attachment points are the game's own named anchors.** Their meanings were read from the party's bind poses and from
the live bindings:
- Tidus's sword `w002` is bound to element 50, which is point 5 and point 0xe.
- His `w066` is bound to element 13, which is point 0xf.

- 0x1 and 0x9: head; 0x9 is the neck turn (`Ch_Neck`). All people; 326 of 341 monsters have 0x1.
- 0xd: jaw (`Ch_Mouth`). All people.
- 0x2, 0x3: upper body and chest. All people; monsters 324 (0x2) and 326 (0x3). 0x10, 0x11: chest points on 9 of 35
  party models, 0 NPCs and 323 monsters.
- 0x6: hips. All people; 326 monsters.
- 0x4, 0x5: left hand, right hand. All people; 34 and 36 monsters.
- 0xe, 0xf: right-hand and left-hand item points. Usually the hand's own element (243 of 248 and 228 of 245
  people); on Tidus 0xf is the left forearm. All NPCs; 24 and 21 party models.
- 0x7, 0x8: left foot, right foot. All people; 326 monsters.
- 0x13, 0x14: right and left shoulder. 25 of 35 party models.
- 0x0: root. 25 party models, 327 monsters.

"People all" means 224 of 224 NPCs and 25 of 35 party models. The other 10 party models (`c051`, the `c90x` and `c92x`
copies, and `c999`) carry no points.

### 2.5 Today's cost (baseline)

The baseline was measured on test-box with `--exclusive`, 1920x1080, Vulkan, RX 5700 XT, build 7dc16b08, Classic
unless noted, 10 s each. Work is main-thread work less the present wait, all in ms (mean/p95/p99).

| Scene | fps | Work | Render thread | GPU | Draws |
|---|---|---|---|---|---|
| Luca `lchb02` (`--bench=luca`) | 399 | 2.35/3.60/4.09 | 0.53/0.70/0.77 | 1.18/1.27/1.28 | 214 |
| Luca, Remastered | 313 | 2.88/4.11/4.74 | 0.73/0.97/1.05 | 2.20/3.21/3.57 | 263 |
| `kami01`, save 52 (busy field) | 341 | 2.82/5.28/5.53 | 0.46/0.59/0.64 | 0.85/0.87/0.87 | 203 |
| battle `bsil05_a`, Garuda (8,0,4) | 394 | 2.31/3.06/3.48 | 0.65/0.85/0.98 | 1.21/1.24/1.25 | 240 |

GPU environment (`GPU during the run`, all four exclusive runs clean):
- Luca Classic: others 0.0% avg, 0.5% max; GPU busy 40%; shader 800-805 MHz, mem 100-875 MHz; CPU 22% avg, 29% max.
- Luca Remastered: others 0.0% avg, 0.7% max; GPU busy 62%; shader 800-2020 MHz, mem 100-875 MHz; CPU 21% avg, 28% max.
- `kami01`: others 0.1% avg, 0.5% max; GPU busy 22%; shader 800-805 MHz, mem 100-875 MHz; CPU 22% avg, 28% max.
- Garuda battle: others 0.1% avg, 0.7% max; GPU busy 35%; shader 800-800 MHz, mem 100-875 MHz; CPU 22% avg, 33% max.

The pose probes from the same runs, in ms (mean/p95/p99). An update frame is a frame on which a new game update
arrived (30 a second). Between frames only blend.

| Scene | `pose/actors_total` update | between | `pose/locals` update | `pose/apply_bones` between |
|---|---|---|---|---|
| Luca | 0.401/0.475/0.818 | 0.152/0.179/0.258 | 0.183/0.221/0.252 | 0.069/0.090/0.131 |
| Luca, Remastered | 0.438/0.518/1.397 | 0.160/0.189/0.285 | 0.192/0.257/0.352 | 0.073/0.095/0.144 |
| `kami01` | 0.473/0.538/0.698 | 0.169/0.191/0.280 | 0.223/0.262/0.373 | 0.084/0.100/0.143 |
| Garuda battle | 0.242/0.284/0.352 | 0.105/0.124/0.174 | 0.112/0.129/0.179 | 0.049/0.060/0.086 |

`UpdateAllSkinnedMeshes` (Unity's skinning) adds 0.11-0.27 ms a frame.

The self-tests count characters (`--selftest-pose --pose-size`, hidden on local-box; note per `RULES.md` that local-box
hidden times are rough local checks rather than cited test-box frame times, and the save 7 and save 22 runs hit their
150 s timeout after logging the field census, while save 9 finished):
- Besaid field, save 7 (timed out in its later stage): 14 characters, 12 models posed, 390 bones (~0.192 ms on the
  update frame on local-box).
- Echuilles battle, save 9 (passed): 10 characters, 369 bones (~0.148 ms on local-box).

That puts the pose step at roughly 0.015 ms per visible character on an update frame (confirming the scale of the
test-box baseline above). Tidus drives 81 of his 136 bones (the rest stay at rest, B22). An Echuilles drives 146 of 168,
a small m115 21 of 26.

The battle bench on save 9 (Echuilles) did not reach its scene (`ffx bench: FAIL (scene did not become ready)`), so
the battle row is the Garuda bench. That failure goes to the lead, not into this design.

## 3. Requirements for the layer

1. A replacement model moves with every motion the game plays, with no clips authored and no hand map. Its author
   supplies only a skeleton named by the canonical names, or a small rig file.
2. Everything that reads bones reads **names and sockets**, never classic element numbers. Weapons, ragdolls, cloth,
   portraits, effects, shadows, cameras and the hand-back keep working when the model shown is not the classic one.
3. A pack may replace a motion's look with its own clip. The game still owns position, timing and events, so the clip
   is sampled at the game's motion frame and speed.
4. Motion is smooth at every game speed and frame rate. It is sampled at the drawn moment, never shown in 30 Hz steps
   (owner rule: all 3D animation smooth).
5. Classic is bit-exact with today. The sweep stays exact, and Classic pays nothing for the layer.
6. Cost: every visible character retargeted every frame within the 100 fps budget (design §12). Bone work in Burst
   jobs, no allocation per frame, IL2CPP-safe.
7. Lua first (RULES): what a pack registers is hot-reloadable Lua or data. Heavy per-frame work stays in Burst.

## 4. The design

### 4.1 Canonical rigs and the rig map

A **canonical rig** is a set of bone names and socket names with one meaning across models. There are three kinds:

- **Person.** The core is Unity's `HumanBodyBones` names:
  - `Hips`, `Spine`, `Chest`, `UpperChest` (optional), `Neck`, `Head`, `Jaw`;
  - per side: `LeftShoulder`, `LeftUpperArm`, `LeftLowerArm`, `LeftHand`, `LeftUpperLeg`, `LeftLowerLeg`,
    `LeftFoot`, `LeftToes` (optional);
  - fingers optional.

  FFXU adds chains Unity has no name for, each a list of bones: `Tail` (Kimahri, the Ronso), and `Hair.*`,
  `Cloth.*` and `Eyelid.*`.

  The names are Humanoid's so that a pack author can build an avatar in Unity, or bring Mixamo or mocap clips, and
  convert them offline (section 4.4). At run time nothing uses Mecanim.
- **Creature.** Named by part and side, with no humanoid assumption:
  - `Root`, `Hips`, `Body`, `Head`, `Jaw`;
  - `Limb.<side><n>.<segment>`, `Tail`, `Wing.<side>`, and `Chain.<n>` for the rest.

  The anchors are the monster's points: 0x0 root, 0x1 head, 0x2/0x3 body, 0x6 hips, 0x7/0x8 feet, 0x10/0x11.
- **Prop.** `Root`, plus sockets only (weapons, objects).

A **rig map** belongs to one game model. It records:
- for each canonical bone, its game element, or none;
- for each socket, its element and offset (from the attachment points);
- the alignment `K`: half a turn about z, as `StateView3D.GameRoot` already places models; the game's y-down; the
  model's height from its feet.

**How a map is made: by tool, never by hand per model.** The importer (`native/ffx-import`) runs it at first run on
the player's machine, beside the classic models, so no element table of the game sits in git:

1. Read the parent list, the bind pose (`.chr`, local = T·Rz·Ry·Rx·S) and the attachment points.
2. For people, the anchors are points 0x9 (head), 0x6 (hips), 0x4/0x5 (hands) and 0x7/0x8 (feet). Walk each limb from
   its anchor up to the spine, merging bones that sit at one place. Name the joints along it by their long segments
   (upper, lower, hand). Name the spine from the hips to the head.
3. Check the result:
   - each arm has two long segments, and each leg two or three;
   - the hands mirror each other about the body (within 5% of the height);
   - the head is above the hips.
   A model that fails keeps its classic path and is listed in the import report.
4. A model with no points, or one that fails, takes its map from a model with exactly the same parent list (`c90x`
   from `c10x`, `n199`/`n200` from `n066`), then from the override file.
5. Write `<model>.rig.json` into the data folder next to the model.

The prototype labeller (`.scratch/anim-layer-spec/tools/label.py`) ran this over every model:

- NPCs: 220 of 224. Not labelled: `n199` and `n200` (a hand held at the body in the bind pose fails the mirror
  test); `n240` and `n248` (arms too short for the segment test).
- Party: 21 of 35. Not labelled: 10 with no points (`c051`, `c902`-`c907`, `c921`, `c922`, `c999`); `c003` and `c045`
  (Wakka: the bind pose holds the left hand at the body); `c043` and `c121` (segment test).
- Monsters: 4 of 341 label as people (`m124`, `m248`-`m250`). The rest are creatures, labelled from their points as
  above.

With step 4, 250 of the 259 people get a map. `c902`-`c907` and `c922` share a parent list with a labelled model, and
`n199`/`n200` share `n066`'s. Then:
- an **override file** names the bones for `c043`, `c051`, `c121` (which `c921` inherits via its matching parent list),
  `c999`, `n240` and `n248` (6 entries covering 7 models);
- **Wakka's** two models (`c003`, `c045`) need only a looser mirror test for the hands (the bind pose is asymmetric,
  the skeleton is not).

The override file is a short table of element numbers per model, like the eyelid elements `ProceduralBlink.cs`
already carries (open question 2).

**Kimahri and the Ronso.** `c004` and `c104` label as people. The Ronso battle model `m112` has `c004`'s parent list
exactly and plays `c004`'s motions, so it takes Kimahri's map by step 4. His tail is a `Tail` chain.

**The rest-pose correction.** The game's bind pose is not a T-pose (Wakka's hand at his body), and a replacement's
rest may be a T- or A-pose. The two rests are never matched. Each mapped bone keeps a rest offset
`O = R(G_e,rest)^-1 · R(T_bone,rest)` in the aligned character space. That is gd-ffx's formula
(`upstream/gd-ffx/godot/src/Characters/Retargeter.cs`). B90's `R_low^-1 · R_high` is the same idea between two game
skeletons.

### 4.2 Retargeting by default

Per frame, for each character whose shown model is not the classic one, `RetargetJob` (Burst, `IJobParallelFor`
over characters) does the following. It is gd-ffx R6's method (`upstream/gd-ffx/docs/remake.md`, "Retargeting").

1. **The game's pose at the drawn moment** (4.4): per element a rotation and a position in character space. They are
   decomposed once per update (cheap, below) and blended between the two updates.
2. **Per target bone, parents first:**
   - **A mapped bone** turns to its element's rotation times its rest offset, `K⁻¹ R(G_e) O`. Then it is swung so the
     mapped child it aims at points where the game has that child's element. The game's motions move joints as well
     as turn them: Tidus's wrist slides along his forearm.
   - **Its position** is its own rest offset under its parent (the model keeps its proportions). The `Hips` instead
     take the game's joint, scaled by the alignment, so the walk and the ground contact are the game's.
   - **An unmapped bone** keeps its rest under its parent.
   - A zero-matrix (hidden) element shrinks nothing on a replacement by default, and `HiddenParts.cs` (`Ch_ModelSetHide`
     model-id bitmask) cuts only classic submeshes. A pack may map hidden model ids (e.g. Rikku's goggles bit) or
     zero-matrix elements to named parts on its model.
3. Write target locals into the same `NativePose` arrays `ApplyBonesJob` already writes to transforms
   (`PoseJobs.cs`). `ApplyBonesJob`, the `TransformAccessArray` and the change-only writes are reused.

**What a replacement model must provide to "just work":**
- a skinned model in a content pack;
- a skeleton whose bones carry the canonical names, at least the 17 core bones: `Hips`, `Spine`, `Chest`, `Neck`,
  `Head`, and per side `UpperArm`, `LowerArm`, `Hand`, `UpperLeg`, `LowerLeg`, `Foot`. Or it brings a `rig.json`
  naming its own bones;
- its up axis, facing and scale (or none: then feet at 0, y up, facing +z, metres, as glTF exports).

Optional:
- socket transforms named `Socket.<name>`; otherwise sockets sit on the mapped bones at the game's offsets;
- cloth chains;
- blend shapes `mouth_open` and `blink`, driven by the jaw (point 0xd) and the procedural blink.

Nothing else: no clips, no per-model code.

### 4.3 Clip overrides by the game's motion ids

A pack may register a clip for a (character, motion number) pair, the two halves of `Actor.Motion`. FFXU samples it
at the game's frame:
- **The clip's time** is `MotionFrame / 30` s, scaled so the clip's length matches the game motion's frame count
  (from the active clip's live start/length `+0x718`/`+0x720` once lane 2 adds them, falling back to the motion group's
  clip length read by the importer).
- **Speed** is `MotionSpeed`. Between updates, the frame advances smoothly with `Alpha` or `MotionSpeed × 30 × age`
  (4.4, open question 6), so a clip runs smoothly at any game speed.
- **Position, root motion and events** stay the game's. A clip's root and hips translation are dropped. The game's
  `Hips` position is used as in 4.2.

The clip is authored on the canonical rig, so one clip drives every model mapped to it. A Humanoid clip (mocap,
Mixamo) is converted once, offline, by the content SDK, not at run time. Clip data is per bone, per frame:
a rotation, plus a position for the `Hips`.

Blending in and out of motions. The game blends into the next motion over `HOKAN` updates (`Ch_MotionSetHokan`; game
memory does not store a previous motion id or frame). `Ch_SetMotionSeq` loads the countdown `+0x752` with `HOKAN` (0 as
1); each update that applies the motion moves every bone `1/left` of the way to the new clip (`SG_BlendToTarget`), then
counts it down while above 1. With `HOKAN` 4 the snapshots read 3, 2, 1, and the first 1 is still a quarter short; the
next update lands and sets `Actor.Flags` bit 16 (`0x10000`). So the weight toward the new clip is
`1 - MotionHokanLeft / MotionHokan` until that bit is set, then 1; `MotionHokanLeft <= 1` alone is not "done". Lane 2
(B157, API 14) adds these fields with the live clip start/length (`+0x718`/`+0x720`, `MotionLength` the span in frames)
and loop counts. On a motion change the layer cross-fades from its own last drawn pose with that weight (or over a fixed
4 updates without lane 2).

A layer may also add to the pose rather than replace it: a look-at, a breathing layer, a pack's idle fidget, with a
weight and a bone mask. Additive layers apply after the game pose or override, before `ApplyBonesJob`.

### 4.4 Sampling at the drawn moment

Today's two-update blend lives in `BoneDriver.Tick` and `ApplyBonesJob`. They blend the parent-relative locals of the
past and present updates by `GameStateView.Alpha`, which is the age of the newest update over the update interval
(`GameStateView.cs` line 128). At speeds above ×1, `Span` (`TicksBetween`) widens the cut limits. Above ×1 the update
cursor (`Effects/UpdateCursor.cs`, B27) shows updates in order.

The new layer samples one moment per drawn frame, `t = Alpha`, from the same two updates:
- **The game pose** blends element *globals*: rotation nlerp, position lerp. Then it retargets. Blending globals
  keeps hands and feet on the game's path even where the retarget changes bone lengths. Blending locals then
  retargeting would let a long arm wander. Because it interpolates between `past` and `present`, it keeps the same
  one-update lag as the character's root, camera and classic props.
- **A clip override** can sample at the blended frame (`MotionFrame` interpolated by `Alpha`, keeping the one-update
  lag so limbs stay locked to the blended root and `Hips`) or extrapolate forward at
  `MotionFrame_present + MotionSpeed × 30 × age` (clamped to one update ahead, dropping the ~33 ms lag at ×1 at the
  cost of leading its blended root and classic props slightly; open question 6). Either way, the clip has every frame
  and never steps at speed.
- **A cut** (`GameStateView.Cut`, a warp, a motion id change with no blend) snaps, as today.

This replaces the two-update blend for retargeted characters only. **Classic keeps `BoneDriver` exactly**, including
its lag. Changing Classic's timing would change the picture, and the sweep must stay exact.

The decode per update is cheaper than today's: the prototype's "B update" (globals to rotation and position) costs
1.0-3.5 µs per character, against 4.3-12.7 µs for today's "A update" (globals to locals).

### 4.5 Named sockets

A **socket** is a named frame on the rig. Its default comes from the game's attachment point, the element plus the
point's offset. A replacement model may place it itself (`Socket.<name>`).

| Socket | Game point | Used by |
|---|---|---|
| `Head` | 0x1 | portraits (fiends), cameras, look-at |
| `Neck` | 0x9 | head turn, CTB head framing |
| `Jaw` | 0xd | mouth |
| `Chest` | 0x3, 0x10, 0x11 | effects aimed at the body |
| `Hips` | 0x6 | ragdoll root, shadows |
| `Hand.L`, `Hand.R` | 0x4, 0x5 | held props |
| `Weapon.R` | 0xe (often the right hand itself) | weapons (Tidus's sword on element 50) |
| `Item.L` | 0xf | shields and arm pieces (Tidus's `w066`, on his forearm) |
| `Foot.L`, `Foot.R` | 0x7, 0x8 | ground shadows, footprints |
| `Shoulder.R`, `Shoulder.L` | 0x13, 0x14 | the party's neck turn |
| `Root` | 0x0 | |

How each reader moves:
- **Weapons and held props.** In Classic, held weapons stay on the game's own `Actor.World`. On a replacement model
  whose arm length or pose differs from classic, `Actor.Parent` / `Actor.ParentBone` are mapped by the rig map to a
  socket (the socket whose point hangs on that element, else the nearest mapped bone above it — gd-ffx's `AttachMap`
  rule), and the prop is re-placed on the shown model's socket with the game's relative grip (from `GameBone` vs
  weapon `Actor.World`). `StateView3D.GameBone` / `GameBonePose` gain `SocketFrame(slot, element)`. `ActorGroup`
  follows `Actor.Parent` chains only and keeps working unchanged. `RagdollDirector`'s
  `Array.IndexOf(body.Elements, w.ParentBone)` stays (below).
- **Ragdolls and the hand-back.** The ragdoll keeps simulating on the game skeleton's mapped elements, as today
  (`RagdollPlan`, `RagdollBody`), and `RagdollDirector`'s get-up run cycle (`StateView3D.GamePose`) stays recorded in
  game-skeleton space. Its `BodyOverride` output is read as element globals, and that is *the input to the retarget*:
  a ragdolling replacement model falls with the game skeleton's physics, and the hand-back blends in game space as it
  does now (`RagdollReturn`, `RagdollDirector.HandBack`). One body plan per game model, whatever is shown.
- **Cloth.** `ClothView` draws the game's PS2 cloth onto the classic mesh only. A replacement's cloth chains choose a
  mode, as gd-ffx's `ClothMode` does:
  - `Game`: turn each chain bone by how far the game's simulated cloth hangs from its skinned direction;
  - `Physics`: Unity springs on the chain;
  - `Off`.
- **Portraits.** `BattlePortraits` frames the head from `SkeletonNode_` bones and point 1, and `PortraitFraming`
  (`PortraitBody.Sample`) looks up the head bone by `"SkeletonNode_<element>"`. Both move to the `Head` and `Neck`
  sockets/bones from `IRigView` and the shown model's skinned bones, so a replacement portrait frames its own face.
- **Effects and smoothing.** `BodySampler` already reads whatever `SkinnedMeshRenderer` is shown and needs only the
  shown model handed to it. `LoopSubdivider` (classic low-poly hand smoothing, FFX-unit `maxAbsX >= 2.0f`) applies to
  classic models only and is skipped on replacement models.
- **Cameras and shadows.** `CameraModes` (eye bone) moves to `Head`. `GroundShadowView` moves to `Foot.L`, `Foot.R`
  and `Hips`.
- **Blink.** `ProceduralBlink` moves from element numbers to the `Eyelid.*` chains.

All of these read through one seam, `IRigView` (bone by name, socket frame, skinned renderers). Classic implements it
over `BoneDriver` with the same numbers as today. That keeps Classic exact while the readers move.

### 4.6 The Lua mod API (API 3) and content packs

Heavy data (models, clips) lives in content packs: AssetBundles registered by the game's ids (design §11.2). **Not
yet built:** FFXU does not yet have a content-pack / AssetBundle loader, so lane 7 either adds a minimal pack loader
(AssetBundle or folder glTF + clip data) or depends on a separate content-pack loader lane. What a pack *registers*,
and the knobs on it, is hot-reloadable Lua. Lua never runs per bone or per frame in the pose path: the frame handler
budget is 2 ms (`docs/modding.md`).

- `ffxu.anim.replace(model, spec)`: shows a pack model for game model `model` (`"c001"`). `spec`: `asset`; optional
  `rig` (a rig file in the pack), `cloth` mode, `hide` (named parts mapped from `HiddenParts` model ids or zero-matrix
  elements).
- `ffxu.anim.override(motion, spec)`: registers a clip for `motion` (`"c001:0x1040"` or a number). `spec`: `asset`,
  `blend` frames, `mask` (bone names), `loop`.
- `ffxu.anim.layer(slot_or_model, spec)`: an additive layer (look-at, breathing): `asset` or `target`, `weight`,
  `mask`.
- `ffxu.anim.clear(id)`: removes a registration; a live reload clears the mod's registrations first.
- `ffxu.anim.rig(model)`: read-only, the canonical bones and sockets the map found for `model` (tooling, checks).
- `ffxu.anim.socket(slot, name)`: read-only, a socket's world position and rotation this frame.
- `ffxu.anim.actor(slot)` and `.motion`, `.motion_frame`, `.motion_speed` on `ffxu.state.battlers[i]` (and `party[i]`
  when the party member has a live actor): exposes the motion fields (2.1) for party, enemies and field NPCs.
- Event `motion(slot, motion, frame)`: a character's motion changed (not per frame).

Registrations are data the C# side copies into `NativeArray`s once. The Burst jobs read only those. A bad
registration (an unknown motion, a rig that fails its checks) is refused with an error shown in the overlay, as mod
errors are today.

### 4.7 Classic stays bit-exact

- The Classic look never builds a rig map, a retarget job or a clip sampler. It runs `BoneDriver` and `PoseJobs`
  exactly as now.
- The Remastered look with no replacement registered runs the same path. The layer costs nothing until a pack
  replaces a model.
- The `IRigView` seam (4.5) is a pure read over `BoneDriver`. Each reader moves behind it in its own lane, with:
  - the sweep (`tools/test-box.sh (not published) sweep`) exact;
  - an EditMode test that the seam returns today's numbers;
  - the reader's own self-test.

### 4.8 Cost budget and the numbers behind it

The prototype is `.scratch/anim-layer-spec/proto/` (Rust, release, LTO). It ran single-threaded on local-box (Ryzen AI
Max+ 395), over the game's real skeletons (parents and bind poses) with random motion-like poses, and allocates
nothing in the timed loops. All figures are ns per character, mean of 20,000 runs.

| Game model > shown model (bones shown) | A update | A frame | B update | B frame | C frame |
|---|---|---|---|---|---|
| c001 > c001 (136) | 8143 | 438 | 1998 | 3823 | 391 |
| c001 > c101 (217) | 8139 | 440 | 1817 | 6544 | 622 |
| c004 > c104 (232) | 9402 | 528 | 2624 | 6944 | 663 |
| c004 > m112 (156) | 9455 | 535 | 2292 | 4473 | 448 |
| n003 (70) | 4347 | 229 | 1005 | 1992 | 205 |
| m230 (205) | 12723 | 698 | 3498 | 5788 | 584 |
| s002 (168) | 10449 | 549 | 2462 | 4612 | 510 |

The columns:
- **A** is today's path: locals on update frames, the blend of locals every frame.
- **B** is the recommended path:
  - on update frames, decode the globals to rotation and position;
  - every frame, blend the globals at the drawn moment and retarget onto the shown rig. About 45% of the target's
    bones are mapped, each aimed at a mapped child.
- **C** samples a 60-frame clip at a fractional frame.

Checks in the same run:
- an identity rig `c001 > c001` reproduces the game's globals to 0.028° and 0.000000 units;
- Kimahri's pose on `m112` keeps every aimed limb within 0.028° of the game's direction.

What it means at 100 fps (10 ms a frame):
- **Worst case:** 20 retargeted characters of about 200 bones each. B frame is about 20 × 6.5 µs = 0.13 ms single
  threaded. As an `IJobParallelFor` over characters on 4 or more workers it is about 0.04 ms plus scheduling. Burst's
  SIMD maths is expected to match the scalar Rust or beat it (and the prototype is slightly conservative on unmapped
  bones, splitting `rest_local` each frame instead of caching a quaternion), while omitting main-thread matrix packing
  (`pose/locals.pack` is ~0.13 ms on Luca update frames today) and optional cloth/additive passes; lane 4 measures the
  full Unity cost.
- **Per update:** B update is cheaper than today's A update (1.0-3.5 µs against 4.3-12.7 µs per character).
- **Writing transforms** stays `ApplyBonesJob`, today 0.05-0.09 ms a frame for a whole scene.

**Budget proposed for the layer** (test-box, `--exclusive`, the four bench scenes, every character replaced by the
stand-in):
- at most +0.25 ms main-thread work on the mean and +0.5 ms at p99 over today;
- GPU and render thread flat apart from the models' own draw cost;
- 0 B GC per frame.

Cost budgets are guides (owner, 2026-12-05). A lane slightly over goes on.

## 5. Approaches

**A: Unity Humanoid at run time.** Each character gets an `Animator` with a Humanoid avatar. The game's pose is
turned into muscles by `HumanPoseHandler`, then put onto the shown avatar.
- People: yes, but muscle space clamps the game's poses (twist, the wrist slide, Kimahri's tail is lost).
- Monsters and aeons: no; they are not humanoid.
- Clip overrides: Mecanim clips, timed by the Animator, not by the game.
- Sockets for readers: Humanoid bones only.
- Cost: `HumanPoseHandler` and the Animator run on the main thread per character. Not measured here; known heavy.
- Authoring: any Humanoid model drops in. Classic untouched.

**B: canonical rigs and a Burst retarget (recommended).** Sections 4.1-4.6.
- People: yes, the game's pose as it is, plus chains.
- Monsters and aeons: yes, creature rigs from the points.
- Clip overrides: sampled at the game's frame and speed.
- Sockets for readers: named sockets from the game's points.
- Cost: 2-7 µs per character in a job (measured, 4.8).
- Authoring: canonical names (Humanoid's names) or a rig file; Humanoid clips converted offline. Classic untouched.

**C: grow B90's pairwise maps.** `ModelRetarget`'s bind-pose matcher runs between every replacement and its classic
model.
- People: yes, where the bind poses are close.
- Monsters and aeons: only near copies of a game model.
- Clip overrides and sockets: none.
- Cost: as today's B90 path.
- Authoring: a model close to the game's skeleton. Classic untouched.

**C** is what B90 and B116 have now. It works for `c10x` because those skeletons are near copies, and it would not
reach a model made elsewhere. **A** buys drop-in Humanoid models but loses monsters, the game's exact timing and
poses Humanoid can't hold, at a main-thread cost per character. **B** keeps the game's pose and timing, covers every
kind, and still lets authors use Humanoid tools, because the canonical names are Humanoid's and clips are converted
offline. B also absorbs C: B90's matcher becomes one more way to make a rig map (lane 6).

## 6. What stays as it is

- `ClothView`'s classic path, `HiddenParts`, the B22 rest rule, B46's rigid parts and the B71 past-reuse, all in
  `BoneDriver`.
- The game's motion timing and events: the layer never advances a motion, it only reads the frame.
- The snapshot copy and decode (`GameStateView`), apart from lane 2's added fields.
- Out of scope for this layer (grouped in `docs/lanes/BACKLOG.md` under speed/animation): battle effects' animated
  textures and 3D map objects stepping at high speed are separate non-skeleton systems (`EffectDrawView`, map
  `UpdateObjects`).

## 7. Checks each lane keeps

- Classic: the sweep exact on test-box; the `IRigView` EditMode test (today's numbers through the seam).
- Maps: the import report's counts (labelled, inherited, overridden, failed) against 2.4, and a census self-test that
  every map passes its checks.
- Retarget: an identity rig reproduces the game's pose to under 0.05°. A stand-in humanoid (original, made in code
  as gd-ffx's `StandInHumanoid`, no game data) driven by Tidus in field save 7 and battle 8,0,4, with pictures.
- Smoothness: retargeted characters at ×1, ×2 and ×4, 60 and 144 fps. No frame where a bone jumps by more than its
  speed allows (a B27-style step check).
- Cost: the four bench scenes before and after, work/render/GPU mean, p95 and p99, and GC.

## 8. Risks

- **Bind poses that are not symmetric** (Wakka): the mirror test needs a tolerance or the shape of the skeleton
  rather than the bind pose. Lane 1 decides with the 2 cases.
- **Monsters with no hand points** (34 and 36 of 341 have 0x4/0x5): creature rigs have no hands. Their limbs are
  named by chains from the body, and only a pack that replaces a monster needs more (its own rig file).
- **Hips scale.** The `Hips` take the game's joint scaled by height. A replacement much taller or shorter than the
  game's model keeps its feet on the ground only if the alignment scales by leg length, not total height. Lane 4
  measures foot slide on the stand-in.
- **Motion blend data** (hokan) needs a carried patch to `ffx-state` (open question 7).

## 9. Migration plan (lanes, in order)

Each lane is small enough for one review, keeps Classic exact, and proves one thing.

1. **anim-rig-maps** (native `ffx-import`, tests). Writes `<model>.rig.json` (canonical bones, sockets, alignment,
   and `Eyelid.*` chains from points/overrides) at import, with the labeller, parent-list sharing and the override
   file. *Proves:* maps by tool. The import report matches 2.4 (250 of 259 people, creature rigs for monsters).
2. **anim-snapshot** (a carried patch to ffx-state, regenerated `GameStateApi.g.cs`; gated on Q7). Adds `HOKAN`
   (`+0x73a`), remaining hokan (`+0x752`), live clip start/length (`+0x718`, `+0x720`) and loop count
   (`MOTION_LOOPS_LEFT`). *Proves:* the clip sampler has the game's exact blend length and active clip range.
3. **anim-rig-seam** (`Runtime/Animation/`: `CanonicalRig`, `RigMap`, `IRigView` over `BoneDriver`). Adds socket-based
   prop placement for replacements while keeping Classic on `Actor.World`, and moves the readers that only need a
   frame: `GameBone`/`GameBonePose`, camera eye, shadows and blink. *Proves:* one seam, with the sweep exact.
4. **anim-retarget** (`RetargetJob` in Burst, in `PoseBatch`; the stand-in humanoid in code). Tidus, Kimahri on the
   stand-in, field and battle. *Proves:* quality and cost against 4.8.
5. **anim-drawn-moment** (globals blended at `Alpha`, `Span` at speed, cuts). *Proves:* smooth at ×1-×4, 60-144 fps.
6. **anim-b90-onto-layer** (gated on Q8; the `c10x` models through the layer; `ModelRetarget`'s matcher as a map
   source). *Proves:* the existing high-detail path moves with no regression; B90 can leave "experimental".
7. **anim-clip-overrides** (clip registry by motion id, sampler, hokan cross-fades from last pose; Lua API 3
   `ffxu.anim`; minimal pack/AssetBundle loader since design §11.2 is not built yet; a test pack with an original clip
   on the stand-in). *Proves:* a pack clip runs in step with the game at every speed.
8. **anim-readers-2** (ragdolls and their `GamePose` run cycle feeding the retarget, cloth modes, `BattlePortraits`
   and `PortraitBody.Sample` off `SkeletonNode_` onto `IRigView`, and `BodySampler` on the shown model). *Proves:*
   every reader in 2.3 works on a replacement.
9. **anim-creatures** (creature rigs for monsters and aeons, families by parent list such as `m112` from `c004`,
   portraits and ragdolls on them). *Proves:* the layer is not people-only.
10. **anim-pack-sdk** (content SDK template: a model with canonical names or a rig file, the Humanoid clip
    converter, `--selftest-rig <pack>`). *Proves:* an author outside the project can ship a model that "just works".

Lanes 1 and 2 can run in parallel. 3 needs 1, 4 needs 3, and 5 needs 4. 6 (if Q8 approves), 7 (also needs 2 if Q7
approves) and 8 need 5 and can run in parallel. 9 needs 8, and 10 can start after 7.

## 10. Questions only the owner can answer

1. **Humanoid names.** Should the canonical person rig use Unity's `HumanBodyBones` names, so authors can use Humanoid
   tools and clips (converted offline), while the run time stays FFXU's own Burst retarget? (Recommended: yes.)
2. **The override file.** The maps are made on the player's machine from their files. 6 entries covering 7 models need
   a short table of element numbers in git, like `ProceduralBlink.cs`'s eyelid elements. Is that acceptable, or should
   those models stay classic? (Recommended: yes, matching `ProceduralBlink.cs`.)
3. **Who owns timing.** May a pack's clip change a motion's length or move the character (root motion)? (Recommended:
   no. The game owns position, timing and events, and a clip is stretched to the game motion's length.)
4. **Monsters.** Is retargeting monsters within a shared parent list (`m112` from Kimahri) plus a pack's own rig file
   enough, or should FFXU build a richer creature rig with named limbs for all 341? (Recommended: shared parent lists
   plus a pack's own rig file first.)
5. **Cloth on replacements.** Which default: follow the game's cloth (`Game`), Unity springs (`Physics`), or `Off`?
   (Recommended: `Game` where a cloth capture matches, else `Physics`.)
6. **Clip lag.** Should clip overrides extrapolate from `MotionFrame_present` (dropping ~33 ms lag at ×1, slightly
   leading the blended root and classic props) or sample at the blended `Alpha` frame (keeping the one-update lag,
   locked to root, hips, camera and props, like retargeted poses)? (Recommended: sample at `Alpha` so clips stay
   locked to the root and props.)
7. **The snapshot patch.** Is a carried patch to `ffx-state` (hokan frames, live clip start/length and loop count)
   acceptable, or should the layer guess blends on motion changes (4 frames)? (Recommended: yes, as lane 2.)
8. **B90.** Should `c10x` high-detail field models move onto the layer (lane 6) and leave "experimental", or stay as
   they are until a pack needs them? (Recommended: yes, as lane 6, once lane 5 is proven.)
