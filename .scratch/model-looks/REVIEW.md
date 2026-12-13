land with follow-ups
reviewed head 23f10b071 (lane code 4eb855a81 + ffxu-dev merge f0234c9a3 + review fix 23f10b071)

# B298 model-looks: review (Opus, medium effort)

## Findings

1. **Far queue 1990 (azit04 walls): sound.**
   - 1990 is in Unity's opaque range (<2450), so the depth pre-passes, SSAO (DepthNormals) and the water's
     `RenderQueueRange.opaque` mirror draw still include the far shell.
   - Nothing else in `Assets/FFXU` sits between 1000 and 2000: no Background-queue material, and the sky uses its own
     path. No code compares a queue to 2000; the only queue tests are `>= 2450` (RagdollFloor) and `>= 2500`
     (FarScenerySkirt, a BattleMenuUx self-test), and 1990 passes both as opaque.
   - Classic and Remastered share `ClassicMaterials.RenderQueue`. In Classic the change only orders an opaque, depth-writing
     shell before the room, which depth makes invisible except where a room part writes no depth, and there it is the
     game's own order. Live, azit04 Classic is unchanged.
   - Blended far parts keep 2600-3099.
2. **Faded queue 3600-3789 (Jecht): sound.**
   - It sits above every room band (≤3599) and below the post parts (3790/3800) and the UI layers (3900+, MapLayers).
   - The FFXU effects tagged `Queue=Transparent` (Remastered fire, falling water, PyreSmoke/pyreflies, footprints, ground
     shadows, battle FX) draw in their own `ScriptableRenderPass`es, not by queue, so a faded actor now drawing at 3600
     doesn't change their order against it.
   - The B249 depth pre-pass (`ActorFadeDepth`, BeforeRenderingTransparents) is unchanged, and so is the clone flow.
   - When a fade ends, `Restore()` puts back the original `sharedMaterials`, so the clones' queues never touch the
     originals. Queues are restored exactly.
   - Within one actor: body 3600-3619, cards 3620+ in rank order, lenses 3700, monotone (test
     `AFadedCharacterKeepsItsOwnOrder`).
   - Two faded actors interleave by band, which is the same as before at 3000+, with Unity's distance sort at equal queues.
   - Accepted side effect: a faded actor now draws after a non-faded character's cards (3020-3099) and lenses. Where a
     faded body stands behind another character's hair card, the faded body is painted over the card. It is
     semi-transparent and depth-tested against the card's depth only where the card writes depth. I judge this minor and
     game-like, but it is worth a look in the owner check.
3. **Clip rigid parts (Bahamut's wheel).**
   - `PlaceClipRigid` allocates nothing per frame (tuple deconstruction, no LINQ or closures), and models without rigid
     parts skip it (`_clipBases == null` unless `_rigid.Length > 0`).
   - It did look up each part's base node in a dictionary every frame. **Fixed** (23f10b071): the node is resolved once
     in `AttachClipBases`.
   - The enemy preview's async base load cannot race a model switch. `Reset()` nulls `_basesLoad` together with
     `_bones`, and `AdvanceIdle` only consumes the task on the same `_bones`. A load finishing after a switch is dropped;
     the result is a cached array, so nothing is leaked.
   - Item 1 (Rikku's braids, follow-up, no code): the reasoning is sound. HairSurface moves Rikku's braids with a
     head-space spring around the rest pose, with no world gravity, so lying down keeps the braids pointing "up" relative
     to the head. This needs real chains with gravity and capsules, which is its own lane (already started as B305
     hanging-braids).

## Fixes

- 23f10b071 `lane(model-looks): clip rigid parts resolve their base node once`. A new assert in
  `ClipPosedRigidPartFollowsItsBaseElement`: a part whose base element has no skeleton node is skipped and keeps its
  place. Mutation (unresolved parts forced onto node 0): the test fails, "Expected: 2 But was: 3". Restored, it passes
  1/1.

## Checks (all on this worktree)

- `tools/unity.sh check`: FFXU compile ok, both at the merged head f0234c9a3 and after the fix.
- `tools/unity.sh test EditMode "AeonIdle|FarShell|FadedActor|ActorFade|ClassicMaterial|StateView|EnemyModel|Room"` at
  f0234c9a3: exit 0, total 233, passed 231, failed 0, skipped 2. After the fix, `AeonIdle` passes 1/1.
- My own mutation: `ClassicMaterials.RenderQueue` set back to `if (!blend) return 2000;` makes
  `RoomFarShellOrderTests.OpaqueFarShellDrawsBeforeTheRoomsOpaqueParts` fail (1/2). Restored.
- Live, with the player built from f0234c9a3 (C# identical to the reviewed head except the fix):
  - azit04 Remastered (x-boss, devsave 7 + warp 219): the wall above the door and the upper back wall are drawn, with no
    navy void (compared with the lane's `azit04-remastered-before/watch-02`).
  - azit04 Classic (x-left): unchanged.
  - bsil01 Remastered (x-left, census room): walls, decks and water all correct; self-test PASS.
  - The azit04 runs report "FAIL: no field control in 60 s" only because the scene there is a cutscene; the pictures are
    good.
  - The pictures are in `.scratch/model-looks/review/shots/`, not in git.
  - The aeon page was not rerun live; the lane's aeon sheet on devsave 109 and the unit test cover it.
- Sweep `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/model-looks-review tools/xleft.sh sweep 7 15 27` (x-left): 3/3 PASS,
  checkpoints matched, 3 exact map/update matches, median / worst mean RGB difference 6.897 / 9.294 (the lane had
  6.889 / 9.261).
- Both boxes cleaned (x-left 420M, x-boss 263M).
- Process note: x-boss was held by ffx-multiplayer's one-slot hold, so my two queued x-boss runs were stopped by their
  recorded PIDs and moved to x-left.

## Follow-ups

- Rikku/Yuna/Kimahri hanging hair chains: B305 (already started).
- Jecht in znkd03 has no live picture, because no developer save reaches story 1630. An owner check, or a devsave near
  that scene.
- A faded actor now draws over another character's cards that stand in front of it (finding 2). Watch for it in story
  fades with two characters close together.

## Owner check text

In a build with B298:
- **Bahamut's wheel:** on the aeon page or a summon card, Bahamut's wheel is on his back, not at his feet; the other
  aeons look as before.
- **azit04 walls:** in Remastered, in the Al Bhed home room where Kimahri says "Yuna!", the walls above the door and at
  the upper left are drawn, with no flat navy area; Classic looks as before.
- **Jecht:** in the Zanarkand dream scene before the throne, Jecht's whole body shows while he fades. When a faded
  character passes behind another character, the front character's hair still looks right.
