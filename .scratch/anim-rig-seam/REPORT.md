ready 72d8b5f2

# B166 anim-rig-seam: report

**Built.**
- `Runtime/Animation/`: CanonicalRig, RigMap (FORMAT 2, checked on load, mirror-X), IRigView, ClassicRigView,
  RigMappedView, RigRetarget (global-rotation helpers for lane 4).
- StateView3D's ActorNode is its own classic view: a pure read over BoneDriver, nothing built in Classic.
- `--rig-seam=identity` (Remastered) shows every character through its own map, so the named paths run live.
- Held props on a mapped holder keep the game's grip on the shown socket. Attach points such as Weapon.R are not skin
  joints, so they ride their named posed ancestor.
- Readers moved, one commit each: ragdoll grips, camera eye and size, ground shadows, blink (Eyelid chains).
- Doctor and first run report stale or missing maps.
- Docs: dev-tools.md.

**Checks.**
- Sweep `7 15 27`: exact (3/3).
- EditMode `Rig|Anim|Camera|GroundShadow|Blink|Ragdoll|Motion|ModelDetail`: 198/198. The census read all 856 maps
  with 0 failures: person 308, creature 358, prop 190; party and NPC 259, as in §2.4.
- Native: clippy clean, 376/0/2, rig 13/13.
- Self-tests, both looks:
  - ops-cameras, ground-shadows and model-detail pass.
  - Ragdolls (devsave 12, battle 34) pass 17/17 in Remastered, with and without identity; weapon grips are 0.00 from
    the game's matrices.
  - Classic makes no ragdolls (`RagdollDirector.On`). On devsave 7, battle 8,0,4 never reaches its first command
    window in either look, so that run is a self-test limit.
- Identity: every prop sits 0.000 from the game's place (Weapon.R and Item.L). The blink logs its chains (c101 131/132,
  c105 67/68).

**Cost** (x-left, exclusive; the GPU line shows others ≤0.7%).
- Classic, work/render/GPU means: Luca +0.001/-0.005/+0.007 ms, kami01 +0.02/-0.005/-0.004, battle +0.03/+0.006/0.
- GC is flat.
- Remastered Luca, three runs: 3.01-3.10 ms against 3.04; p99 5.03-5.41 against 4.80. That is noise-level, but worth
  a watch.
- Figures are in `.scratch/anim-rig-seam/bench-compare.txt`.

**Review** (Opus high): land with follow-ups. Five fixes went in 72d8b5f2:
- the socket offset was counted twice;
- "via" is now stable (ancestor, cached);
- posed checks in SocketFrame;
- a lazy mapped view after F7;
- pooled frames cleared.

**Follow-ups.**
- Lane 4: use RigRetarget, apply Hips scaling.
- Lane 8: ragdoll bodies, cloth, portraits, BodySampler.
- A content-pack loader to replace `--rig-seam=identity`.
- `rig_cache_status` parses every map at each start, and it counts models the catalog never maps as "missing".
- The bit-equal test needs a swapped-BoneDriver (retarget) case.
- The ragdoll self-test cannot start battle 8,0,4 from devsave 7.
