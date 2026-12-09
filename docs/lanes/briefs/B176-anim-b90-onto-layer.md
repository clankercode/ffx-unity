# B176 anim-b90-onto-layer: the high-detail field models move through the animation layer (animation lane 6)

The owner approved the animation layer (2026-12-08 20:4x, all eight questions in §10 as recommended; Q8: "B90 moves
onto the layer as lane 6, once lane 5 is proven"). Lane 5 landed (B169 9eccc13e). B158 hd-faces fixed the c10x
models' faces, cloth and hands on the old pairwise path and landed as 6edef14e; this lane was waiting for it.

Spec: `docs/superpowers/specs/2026-12-07-animation-layer-design.md`. Read §1, §2, §4.1, §4.2, §4.5, §4.7, §4.8, §5
(option C) and §9 lane 6 first. Then read, in the main tree (`/data/projects/ffx-unity`):
- `docs/lanes/BACKLOG.md` › "Animation layer" (the B156-B169 notes) and the B158 note under "Owner bug reports
  2026-12-08";
- `.scratch/landed/hd-faces/REPORT.md` and `REVIEW.md`, especially "Follow-ups for animation lane 6";
- `.scratch/landed/anim-drawn-moment/REVIEW.md` and `.scratch/landed/anim-retarget/REVIEW.md` (lane 6 notes).

## What to build

Today `ModelRetarget` builds a pairwise `SkeletonRetargetMap` (c00x → c10x, five passes) that `BoneDriver` and
`ComputeLocalsJob` consume through B90's `RetargetOffset`. It is field only and marked experimental.

1. **The matcher becomes a rig-map source.** `ModelRetarget`'s matches produce a rig map for each c10x model (the
   same `RigMap`/canonical names that `<model>.rig.json` gives), so a c10x model is one more replacement on the layer:
   posed by `RetargetJob` in `PoseBatch`, sampled at the drawn moment (lane 5), with sockets (§4.5).
2. **Keep everything B158 fixed** (its follow-ups, verbatim in spirit):
   - `HighDetailClothRetarget` + `ClothView.TickSwappedActor` stay whenever a c10x stands in for a c00x (braids,
     sleeves, Wakka's hair come from the PS2 cloth, not from bone tracks);
   - jaw offsets in head-local space (Seymour c108's head is tilted 10.55° in bind pose); release the legacy dummy
     jaws under Head on c103/c104/c106/c108;
   - the c104 eye rest override (`RestRotationOverrides`) when no eye tracks drive the eyes;
   - fingers and thumbs with their orientation guards.
3. **One path, not two.** When the move is complete, the old pairwise `RetargetOffset` path in `ComputeLocalsJob` is
   removed or reduced to what the layer calls. No double posing.
4. **Smooth at every speed.** The c10x models get lane 5's drawn-moment blending: ×1-×4, 60-144 fps, no steps.
5. **Unmapped helpers** (lane 4/5 follow-up): helpers the map can't name follow the nearest mapped bone, unless cloth
   drives them. Coordinate with B173 anim-readers-2 (agy, running): it does the readers and cloth modes; you do the
   c10x map. If you both touch `ClothView`, merge `ffxu-dev` when the lead says B173 landed.
6. **Experimental?** Report whether the setting can drop "(experimental)": list what still differs from the game
   (battle stays on the usual models, per the owner). The owner decides; don't rename it yourself.

Out of scope: clip overrides (B172), readers (B173), creatures (lane 9), IK.

## Classic does not change

With the setting off, and in Classic (F7), every number is as now. `tools/xleft.sh sweep 7 15 27` exact.

## Checks (spec §7)

- **The census test** (`FFXU_HD_CENSUS_DIR`, B158's `ModelDetailCensusTests`) on all 8 pairs, before and after:
  heads, jaws, fingers, eyes, cloth binds unchanged or better.
- **Live**, setting on, developer saves only, using `--hd-faces-warp` and `--hd-faces-tap` (B158's review added
  them): Lulu (klyt11), Yuna (klyt03), Tidus (swin02) and Seymour (lchb03) speaking, with a measured jaw angle for
  each (B158 measured these only on owner save copies); Lulu's braids, Yuna's sleeves, Wakka's hair (lchb13).
  Pictures before and after, and 60 fps clips at ×1 and ×4.
- **Smooth:** `--selftest-game-frames` with the setting on at ×1/×4, 60 and 144 fps: 0 repeats, backs or jumps.
- **Cost:** one field bench on x-left `--exclusive` (≤300 s): setting off, setting on before (ffxu-dev), setting on
  after. Main-thread work, render thread and GPU (mean, p95, p99), and GC. Guide: no worse than before.
- **Tests and build:**
  - Native: only if you touch it.
  - `tools/unity.sh check`.
  - `tools/unity.sh test EditMode "ModelDetail|ModelRetarget|Rig|Anim|Retarget|Pose|Cloth|ProceduralBlink"`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder
    (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/anim-b90-onto-layer`) and `--mute`.
  - Developer saves only (`--devsave=N`). Never use an owner save, never copy one, and never open
    `~/.config/unity3d/`.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`.
- **The machine:** one Unity job at a time; check `free -g` first. Code must be IL2CPP-safe.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step.
- **Long jobs:** never sit waiting. Run them in the background and keep working.
- B172 (clip overrides), B173 (readers, cloth) and B174 (backfaces: character cull state) run at the same time.
  Merge `ffxu-dev` when the lead says something landed.

## When done

Write `.scratch/anim-b90-onto-layer/REPORT.md`:
- line 1: `ready <sha>`;
- then what moved (file:line, before and after), the census table, the live jaw measurements, pictures and clips'
  paths, the smoothness table, the cost table, the "experimental" verdict, and follow-ups for lanes 9-10.

Commit it last with `git add -f`. Clean your run folders on both boxes, then stop.
