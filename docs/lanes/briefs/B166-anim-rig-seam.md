# B166 anim-rig-seam: one seam for everything that reads bones (animation layer, lane 3)

The owner approved the animation layer (2026-12-08 20:4x: all eight questions in §10 as recommended). This lane is
§9 lane 3. Lanes 1 (B156 anim-rig-maps, landed e5275b28: `<model>.rig.json` per game model) and 2 (B157
anim-snapshot, landed 92143224: the game's blend data in the snapshot) are its inputs. Spec:
`docs/superpowers/specs/2026-12-07-animation-layer-design.md`; read §1, §2.2, §2.3, §4.1, §4.5, §4.7, §7 and §8
first, then the B156 and B157 BACKLOG entries ("Animation layer") for their follow-ups.

## What to build

1. **`Runtime/Animation/`**: `CanonicalRig` (the person, creature and prop names of §4.1), `RigMap` (loads
   `<model>.rig.json` as B156 writes it, FORMAT 2; JsonUtility-readable; mirror-X as stated there), and `IRigView`:
   bone by canonical name, socket frame by name (§4.5 table), the shown model's skinned renderers.
   - Classic and the Remastered look with no replacement implement `IRigView` as a **pure read over `BoneDriver`**,
     returning exactly today's numbers (§4.7). No rig map, no job, nothing built in Classic.
   - Retarget with **global rotations** (B156 follow-up: the static Chest/Neck helpers), ready for lane 4.
   - A model with no map, or a failed one, keeps its classic path and logs once.
2. **Socket-based prop placement for replacements only**: `StateView3D.GameBone`/`GameBonePose` gain
   `SocketFrame(slot, element)`; on a replacement model a held prop maps `Actor.Parent`/`ParentBone` to a socket
   (gd-ffx `AttachMap` rule) with the game's relative grip. In Classic, held weapons stay on `Actor.World`.
3. **Move the readers that only need a frame** behind `IRigView`, one commit each:
   - `GameBone`/`GameBonePose` (ragdoll grips, nearest bone);
   - the camera eye and third-person body size (`CameraModes` → `Head`);
   - ground and blob shadows (`GroundShadowView` → `Foot.L`, `Foot.R`, `Hips`);
   - blink (`ProceduralBlink` → the `Eyelid.*` chains, element numbers gone).
   Ragdolls, cloth, portraits and `BodySampler` are lane 8; don't move them.
4. **Doctor and first run** (B156 follow-up): notice missing or stale rig maps and say how to rebuild them.

## Checks

- **Classic stays exact:** `tools/xleft.sh sweep 7 15 27` exact; an EditMode test that `IRigView` over `BoneDriver`
  returns today's numbers for every moved reader (bit-equal, not "close").
- Each moved reader's own self-test: ops-cameras (first and third person), ground shadows, blink, a ragdoll battle
  (devsave 7 `--battle=8,0,4`) with a weapon grip, in both looks.
- A census self-test that every shipped rig map loads and passes its checks (counts against spec §2.4).
- Cost: the four bench scenes before and after (work/render/GPU mean, p95, p99, GC); the seam must be free in
  Classic.
- Native: `tools/native.sh clippy` and test if you touch native (doctor); `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Rig|Anim|Camera|GroundShadow|Blink|Ragdoll|Motion"`.

## Rules

Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules). Work only in this
worktree; never edit the main tree; never push; never run `tools/wt.sh land`. Players only through `tools/xleft.sh`
with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/anim-rig-seam`), `--mute`, developer saves only.
Never `pgrep -f`/`pkill -f`; stop only PIDs you recorded. Nothing derived from the game in git. One Unity job at a
time. IL2CPP-safe code. Commit: git add, `python3 -I tools/check-privacy.py`, commit, no attribution.

## When done

Write `.scratch/anim-rig-seam/REPORT.md` with line 1 `ready <sha>`, then what moved, the checks with numbers, cost,
and follow-ups for lanes 4-8. Commit it with `git add -f` last, clean your run folders on both boxes, and send the
lead (team-lead) line 1 and a five-line summary.
