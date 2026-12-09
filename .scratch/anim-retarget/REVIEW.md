review anim-retarget: land with follow-ups
9e9008ff

Independent Opus-high review of lane B168 anim-retarget (animation layer, lane 4). The lane reported ready at
204df8ce (report 5ead0dd3). The review added two fix commits on top; 9e9008ff is the reviewed code head.

## Findings and fixes

1. **Props on the stand-in stayed where the game holds them (fixed, e630f79e).**
   `StateView3D.cs:1683` added props to `_socketProps` only for `mappedSeam` (the `--rig-seam=identity` path). The
   stand-in has `MappedView == null`, so its weapons were never placed on the B166 sockets. They hung at the game
   model's hand, half a body away (Kimahri's lance clear of his hand). Fix:
   - `StateView3D.cs:1529`: `standIns = StandInHumanoid.Active`, and `:1683` also adds props when stand-ins are on.
   - `StateView3D.cs:1962`: `PlaceOnSockets` takes a non-identity `RetargetState` when `RetargetActive`, otherwise
     the B166 `RigMappedView`.
   - `RetargetRig.cs:343-397`: `RetargetState.ShownBoneOf`, `ElementFrame` and `MappedFrame`.
     - A mapped element's frame is its shown bone turned back by the rest offset: `R_shown·O⁻¹ = R(G_e)` before
       the aim swing.
     - An unmapped attach point follows the nearest mapped element in the game's pose. That element is chosen once
       and then moved by their relation each update.
     - No lambdas, no per-frame allocation (GC per frame unchanged in the bench).
   - `StandInHumanoid.cs:188`: `Active`.
   - Test `RetargetTests.APropOnTheStandInHangsFromItsHandInTheGamesTurn` (`RetargetTests.cs:512`): the hand frame
     sits on the LeftHand bone (<1e-4) and turns like the game's element (<0.05°). An attach point turns like its
     game element (<0.05°). An unknown element is refused.
   - Fails without the fix: with `MappedFrame` using `t.rotation` (no offset), it is one of 2 failures in a 12/14
     run.
   - Live: devsave 12 `--battle=34,0,0 --anim-standin=all` logs `placed on socket Weapon.R / Item.L` for c001, c002
     and c006 in both looks. The frames show the sword, staff and doll in the stand-ins' hands.
2. **Every stand-in leaked a Mesh and two Materials (fixed, 9e9008ff).**
   `StandInHumanoid.Build` made a new Mesh and two Materials per character. `Destroy(root)` in Pool, TrimPool and
   TrimReady, on a room change and on F7 does not free runtime assets, so each rebuild leaked them. Fix
   (`StandInHumanoid.cs:89-117`): one shared Mesh (bindposes set once) and one shared Material pair, rebuilt only if
   Unity destroyed them.
   - Shared materials are safe: ActorFader clones materials for fades, and HiddenParts uses property blocks.
   - Test `StandInsShareOneMeshAndLeakNoneWhenDropped` (`RetargetTests.cs:553`): five Build+DestroyImmediate cycles
     leave the Mesh and Material counts unchanged, and builds share the same mesh and material.
   - Fails without the fix: forcing `if (true)` on both builds is the second failure in the 12/14 run.

## What was checked and held

- **Classic stays exact.**
  - `StateView3D.cs:1697` enqueues a retarget only when `bones.Retarget != null && (RetargetAlways || !Classic)`.
  - `PoseJobs.cs` makes the retarget arrays only when `_rosterHasRetarget` (`:703`, `:715`, `:739`). It disposes
    them in Dispose and on roster change (`:684`). A classic model runs no job, makes no arrays and allocates
    nothing.
  - `ApplyBonesJob` and `BoneDriver` are untouched for non-retarget items. `Blend = blend && !item.Retarget` (`:567`)
    is the only change on the shared path.
  - The swapped-driver bit-equal test exists: `ClassicIsBitEqualWithTheRetargetPassInTheBatch` (`RetargetTests.cs:239`).
    Also present: `TurningTheRetargetOffGivesTheClassicPoseBack` (`:302`).
- **The maths (§4.2, §4.4).**
  - `RetargetJob` computes `K⁻¹·R(G_e)·O`, then an `Arc` swing toward the mapped child's game position (the
    antiparallel case is handled). Unmapped bones keep their rest.
  - The blend is nlerp along the shorter arc plus a position lerp at Alpha. A cut, or a motion change without the
    game's own blend, snaps (`BlendsOnlyTheSameMotionOrTheGamesOwnBlend`).
  - Hips (`RetargetRig.cs:221-238`): ratio = shown leg / game leg, guarded `>1e-4` / `>1e-6`, and
    `alignOffset = gAnkle − sAnkle/ratio`.
    - A NaN leg fails `> 0`, so it falls back to hips-over-root and then to height.
    - A model with no legs or no ankle mapping uses the same fallbacks.
    - A mirrored map uses the ankle midpoint, which is symmetric.
  - `Decode` (`:283-302`): identity gives no element. A non-finite translation gives none. A NaN or degenerate basis
    makes `det` non-finite or ~0, so the element is drawn hidden.
  - Identity rig, devsave 7 (the lane's run `live/id7`; I did not rerun it): max 0.0000° on c001/f002, mean
    ≤0.0003°. NPCs n175/n176 peak at 0.48° / 0.52° on single frames. I did not investigate why; it is follow-up 4.
    The EditMode identity test is under 0.05°, but it uses the same `RetargetJob.Blend` as the job.
- **Burst, job safety and IL2CPP.**
  - `[ReadOnly]` is set on Tasks, Bones, Present and Past.
  - Outputs use `[NativeDisableParallelForRestriction]`, and each task writes only its own range.
  - `Schedule(count,1).Complete()` (`PoseJobs.cs:668`) runs before `ApplyBonesJob` and before any follow/camera
    reader, so nothing races.
  - No managed code runs in the job.
  - The C# 9 pattern fix keeps the code IL2CPP-safe (no extended property patterns).
- **The stand-in.**
  - It is code-made: 31 bones, 22 canonical, and no game data (`TheStandInHasTheCanonicalBonesAndNoGameData`).
  - `--anim-standin` is read once. Nodes are rebuilt on room change or pool trim, so turning it off takes effect on
    the next room.

## Checks (on 9e9008ff unless noted)

- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test EditMode "Rig|Anim|Retarget|Pose|Camera|GroundShadow|Blink|Ragdoll|Motion"`: 231 total, 230
  passed, 0 failed, 1 skipped. RetargetTests 14/14. Baseline before the fixes was 228/229.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, checkpoints matched; mean 9.205 / 6.896 / 6.667.
- Live stand-in runs (`--anim-standin=all --anim-report`, x-left): all PASS, 0 exceptions.

  | run | fps | foot slide | socket lines |
  |---|---|---|---|
  | devsave 7 Classic | 60.3 | 0.24–1.71 u/s | none: no props in that room |
  | devsave 7 Remastered | 43.7 | 0.12–0.94 u/s | none |
  | devsave 12 `--battle=34,0,0` Classic | 34.7 | 0.12–0.73 u/s | 6 |
  | devsave 12 `--battle=34,0,0` Remastered | 54.6 | 0.13–0.48 u/s | 6 |

- Cost: battle bench, devsave 12 `--battle=34,0,0`, x-left `--exclusive`, 150 s. Main work minus present wait, mean
  / p95 / p99 ms:

  | run | main work | GPU | GC KB/frame | load |
  |---|---|---|---|---|
  | lane Classic after | 2.837 / 4.229 / 4.694 | 1.466 | 1.129 | 3.0 |
  | review Classic | 2.904 / 4.320 / 4.695 | 1.468 | 0.872 | 8.5 |
  | review Classic, rerun | 2.935 / 4.383 / 4.820 | 1.463 | 0.905 | 5.1 |
  | lane stand-in | 2.313 / 3.152 / 3.627 | 1.423 | 0.877 | 6.8 |
  | review stand-in | 2.911 / 4.241 / 5.556 | 1.425 | 0.885 | 10.0: box busy, discarded |
  | review stand-in, rerun | 2.446 / 3.319 / 3.835 | 1.436 | 0.893 | 5.9 |

  - Classic is flat against the lane's before/after (2.882 / 2.837), and `pose/actors_total` is 0.170 vs 0.167.
  - On the stand-in, `pose/retarget` is 0.036 / 0.157 ms, the same as the lane's.
  - `pose/actors_total` is 0.257 vs 0.166: about +0.09 ms for fix 1's socket placement of 6 props, with no GC.
  - That is within §4.8 (+0.25 / +0.5). The stand-in is still 0.4 ms under Classic.

## Follow-ups (lanes 5-8)

1. **Socket placement cost.** About 15 µs per prop on the stand-in (fix 1): Transform reads plus up to three
   `GameBonePose` calls and a matrix inverse for attach points.
   - Lane 5/6 could read the shown bones from the job output instead of Transforms.
   - It could also cache each attach point's relation per update.
2. **`retarget.pack` p99.** Up to 0.16–0.19 ms here. Move the element decode into the job, as the lane's report
   says.
3. **NPC foot slide.** Up to 9.5% of height per second on n174 (devsave 7) under the plain retarget. Lane 7 (IK and
   foot planting) should take the slide report as its baseline.
4. **Identity test reference.** The identity test uses `RetargetJob.Blend`, the spec's nlerp, as its reference, so
   a bug shared by both would not show. A follow-up test should compare against an independent slerp at small
   angles. The same lane should explain the single-frame 0.48° / 0.52° identity peaks on NPCs n175/n176
   (devsave 7).
5. **Unmapped helpers.** Tail, hair and cloth roots keep their rest pose on a retargeted model. Lane 6/8 should
   drive them from the nearest mapped bone, or from the existing cloth.
6. **Report closure.** `ReportRetarget`'s local `GameC` (`StateView3D.cs:712`) may allocate a closure, but only under
   `--anim-report`.

Evidence (not in git): `.scratch/anim-retarget/review/` holds the run logs, `live/*/player.log` and frames,
`bench-*.json`, `runs.txt` and `mutant.log`.
