review ko-ragdoll: land with follow-ups
6f735ab5

# Review of B192 ko-ragdoll (Opus high)

Reviewed `git diff ffxu-dev...HEAD` (lane head f9c58b09, REPORT 953c1918), after merging ffxu-dev a1f34d08 (dc50fc9c).
Native was rebuilt and installed at dc50fc9c.

The lane fixes the owner's bug. The floor box now sits under the arena, not at the world origin, and bodies lie on the
visible ground. I found no bug that blocks landing. There is one new cost finding: the KO frame hitches while the map's
triangles are read. I could not fix it in this review, so it is a follow-up.

## Fixes (one commit each)

- 6f735ab5 `RagdollDirector.cs:595-661`: the floor-build log line now gives the build time and how much of it is the
  map's triangle read. The self-test leaves out frames that built a rig (`_frameBuilt`), so nothing measured this cost
  before. This is diagnostics only; behaviour is unchanged.
- I also tried caching each part's world vertices once and reading normals lazily (`RagdollFloor.SampleVisibleFloor`),
  with a mirrored shared-vertex test that passed (249/249). It did not lower the hitch on x-left (Luca 18.2 ms, Ochu
  12.6 ms), so I reverted it and did not commit it.

## Findings

1. **KO-frame hitch (follow-up, the main finding).** On the first KO, `SampleVisibleFloor` reads every map part's mesh on
   the main thread. Collider cooking costs under 1 ms.

   | Box, arena | Whole build (ms) | Triangle read (ms) |
   |---|---|---|
   | x-left, Luca lchb02 | 17.14 / 16.15 / 19.16 | 15.3-18.2 |
   | x-left, Ochu | 8.58 / 13.35 | 7.9-12.6 |
   | x-boss, Luca | 8.76 the first time, 4.18 the second | |
   | x-boss, Ochu | 5.08 the first time, 0.95 the second | |
   | x-boss, b34 flat | 5.18 the first time, 1.50 / 1.52 after | |

   The later builds are cheaper, so most of the first build's cost is first-call (JIT and the first mesh read).

   Possible fixes:
   - sample the arena once on battle load or at the first command window, before any KO;
   - or spread the read over frames;
   - or read through `Mesh.AcquireReadOnlyMeshData` in a job.
2. **`below` branch** (`RagdollDirector.cs:597-615`, follow-up). When a member falls lower than the current floor, the
   code sets `_baseFloorY = fallenPos.y` (603) without sampling, and it leaves the terrain mesh as it was. This has two
   effects:
   - the box can drop under bodies that are already lying;
   - a visible ground between the old and new floor, under 1.25 u, is no longer in the terrain.

   It is rare: it needs a second, lower KO while others lie.
3. **Full rebuild mid-battle** (`RagdollDirector.cs:617-660`, follow-up). If the level changes while bodies lie, their
   `body.Floor` keeps the old height until the per-frame refresh (408). That refresh runs only while the terrain
   collider is on. With a flat floor after the rebuild, a lying body's `Floor` stays stale.
4. **`IsOpaqueFloorMaterial`** (`RagdollFloor.cs:435`, nit). A missing or null material counts as opaque ground.
   Real map parts always carry materials, but an unknown sky or water shell without one would be accepted.
5. **Marker height** (`RagdollDirector.cs:508/682`, nit). The anchor and target marker Y now come from `FloorAt`. At a
   ledge edge, the marker can step between heights.
6. **Collision scope: OK.** The terrain MeshCollider is on the default layer. RoomColliders are on layer 30, which
   ignores every layer. All other scene queries use `RoomColliders.Mask`, so only the ragdoll bodies touch the
   terrain.
7. **Leak: OK by reading.**
   - `Clear()` (`RagdollDirector.cs:1467-1480`) turns the collider off and destroys `_terrainMesh`.
   - The world GameObject is reused, and a rebuild calls `_terrainMesh.Clear()` (642) instead of making a new mesh.
   - I did not run the 20-battle live leak check.
8. **Lane evidence gap.** In `after/stbv00_12/02-lying.png`, Tidus is upright in mid-air, and `03` is the results
   screen. No picture shows a body lying underwater.
9. **Echuilles** (`--battle=9,1,0`, underwater). No visible ground was found, so the floor fell back to the party's
   feet (108.00). The bodies did not sink, and there were 0 rescues. The self-test's aeon push/shove steps fail there,
   probably because no aeon is summoned underwater. This is not the lane's change.

## Floor choice (check 1)

- **Material filters.** These are rejected:
  - transparent, alpha-test and no-ZWrite materials;
  - water;
  - surfaces facing down.

  Shells above the feet are ignored. Real ground was kept on all 7 arenas I looked at.
- **Outlier rule.** Party feet more than 40 u from the median are ignored. This covers lifted or flying members, and
  aeons are not party feet. A member on a raised ledge is handled by the terrain mesh, not by the box.
- **Negative-scale parts.** The winding is flipped by the determinant sign. The lane's test covers it, and my reverted
  mirrored test passed against the lane code.
- **No triangle found.** The floor falls back to the lowest grounded foot (Echuilles: 108.00, no sinking).
- **znkd08.** A stage shift reruns `EnsureWorld`; finding 3 covers what happens while a body is lying.

## Checks

- **Unity.**
  - `tools/unity.sh check`: compile ok.
  - `tools/unity.sh test EditMode "Ragdoll|Battle|Anim"`: 248/248, both before and after 6f735ab5.
  - Player build linux64: Succeeded.
- **Live `--selftest-ragdolls` on x-boss** (devsave 12, `--party=01000405ff020306`). All runs had the lowest bone at
  0.00/−0.01 above the floor and 0 rescues.

  | Battle | Floor | Result |
  |---|---|---|
  | b34 Thunder Plains ×1 | flat | PASS; hand-back jump 0.09; w004 grip jump 0.15 |
  | Ochu `10,0,0` ×1 | raised mesh, 73 tris | PASS 17/17; hand-back 0.08; w004 0.18 |
  | Luca `12,0,0` ×4 | raised mesh, 104 tris | falls rest correctly; grip 0.28/0.26; aeon Arrive step FAIL |
  | Echuilles `9,1,0` | no ground found | see finding 9 |

  The Luca Arrive failure is pre-existing: build 110 (ffxu-dev ad69e760) fails the same step.
- **w004 grip is pre-existing contention, not a regression.**
  - Build 110 on b34, run alone: 0.08/0.09, PASS.
  - Lane build, run alone: PASS 17/17, grip 0.09/0.05.
  - The 0.58-0.70 failures came only from runs with two players on x-boss at once.
- **Classic** (`--look=classic`, Luca): no ragdoll and no floor build ("no ragdoll was made for the KO"). Classic is
  unchanged.
- **Smoothness.** Hand-back jumps are 0.08-0.09 and w004 tip jumps 0.15-0.18 (limit 0.5). The ×4 Luca falls rest with no
  pop. The lane reports kino02 ×2 is OK. A floor refresh moves only the box or terrain, not the bodies, so it cannot
  pop.
- **Cost.** x-left, `--exclusive`, windowed, Luca lchb02, 1861×1024, RX 5700 XT.

  | Measure | 3 KO | 0 KO |
  |---|---|---|
  | main-thread work, mean | 3.841 ms (p95 5.993, p99 6.654) | 3.764 ms (p95 6.174) |
  | render thread | 1.402 ms (p95 1.848) | 1.420 ms (p95 1.872) |
  | GPU | 3.516 ms (p95 3.891) | 3.521 ms (p95 3.877) |

  - The ragdolls' own time is 0.369 ms falling and 0.241 ms lying, with 0 B allocated per frame.
  - Short 8 s runs showed 0.46 ms falling against the 0.4 budget, and the known 1968 B allocation on Ochu's first frame.
  - The code is IL2CPP-safe: no reflection, no dynamic code, and pooled lists.
- **Sweep.** `tools/xleft.sh sweep 7 15 27` on 6f735ab5: 3/3 PASS, 3 exact map/update matches, median/worst 6.897/9.349.

## Pictures

My pictures are in `.scratch/ko-ragdoll/review/pics/`, on four arenas the lane did not try:

- b34 Thunder Plains `02-lying`: Tidus lies flat on the ground, with no clipping.
- Ochu `02-lying`: flat on the forest floor.
- Luca dock `02-lying`, `04-lying-again`: flat on the tiles, at both KOs.
- Echuilles `02-lying`: the body is too far from the camera to judge contact.

The lane's pictures:

- kino02 before: the body is buried, with hair through the dirt. After: flat on the dirt.
- slik02 after: flat on the deck.
- znkd08 before: no KO body in frame.
- stbv00_12: see finding 8.

## Owner check (next build)

1. Fight Sinspawn Gui at Mushroom Rock Ridge (kino02/kino03) in Remastered at ×1 and ×2, and let Tidus and Yuna be KO'd.
   They should lie on top of the dirt with no clipping, and get up cleanly after a Phoenix Down.
2. On the first KO of a battle, watch for a short stutter (about 10-20 ms on the GPU box). It is a known follow-up.
3. Press F7 to Classic during a KO. The game's own KO pose should show, with no ragdoll.

## Follow-ups

1. Move the arena floor sampling off the KO frame (finding 1).
2. In the `below` branch, resample and keep the terrain (finding 2).
3. Refresh lying bodies' `Floor` after a full rebuild (finding 3).
4. Treat a missing material as not ground, or log it (finding 4).
5. Smooth the marker Y at ledges (finding 5).
6. Run a live 20-battle leak check of the terrain mesh (finding 7).
7. Add a lying-underwater picture or check (findings 8-9).
8. Fix the aeon Arrive step on Luca (pre-existing on ffxu-dev).
