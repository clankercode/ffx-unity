# B172 anim-clip-overrides: a pack's own clip for a game motion, in step at every speed (animation layer, lane 7)

The owner approved the animation layer (2026-12-08 20:4x, all eight questions in §10 as recommended). This is §9
lane 7. Its inputs are lanes 1-5:
- B156 anim-rig-maps (`<model>.rig.json`);
- B157 anim-snapshot (`MotionHokan`, `MotionHokanLeft`, `MotionLength`, loop counts, the done bit `0x10000`);
- B166 anim-rig-seam (`Runtime/Animation/`, `IRigView`, sockets);
- B168 anim-retarget (`RetargetJob`, `RetargetRig`, `StandInHumanoid`, `--anim-standin`);
- B169 anim-drawn-moment (landed 9eccc13e): decode in Burst, sampling at the drawn moment, cuts and hokan at speed,
  sockets from job globals.

Spec: `docs/superpowers/specs/2026-12-07-animation-layer-design.md`. Read §1, §4.3, §4.4, §4.6, §4.8, §7 and §8
first. Then read the "Animation layer" entry in `docs/lanes/BACKLOG.md` (the B156-B169 notes),
`.scratch/landed/anim-drawn-moment/REPORT.md` and `REVIEW.md` in the main tree (`/data/projects/ffx-unity`), and
`docs/modding.md` (the Lua sandbox, budgets, API 1-5).

## What to build

1. **A clip registry by the game's motion id** (§4.3). A registration is (game model, motion number) → a clip on
   the canonical rig: per bone, per frame, a rotation, plus a `Hips` position. Registrations are copied once into
   `NativeArray`s; the Burst jobs read only those.
2. **The sampler.** Clip time is `MotionFrame / 30` s, scaled so the clip's length matches `MotionLength`; speed is
   `MotionSpeed`; between updates the frame advances with `Alpha`, as lane 5 samples the retarget. The clip's root
   and hips translation are dropped; position, root motion and events stay the game's. It runs where the retarget
   runs, in `PoseBatch`, with no main-thread work per bone.
3. **Blending as the game does.** On a motion change, cross-fade from the layer's own last drawn pose with weight
   `1 − MotionHokanLeft / max(1, MotionHokan)`, and 1 once the done bit is set (B157,
   `MotionBlendSelfTest.BlendWeight`). A cut (lane 5's rules) snaps. A parked last loop counts as finished.
4. **A minimal pack loader** (§4.6; design §11.2 isn't built). A folder pack under the user's mods folder, with
   a manifest and clip data in a simple format of your choice (JSON or a small binary). Make it a small, contained
   seam that a later full AssetBundle loader can replace. Paths stay inside the mods folder (realpath containment,
   symlinks refused, size caps), as the Lua and editor loaders do.
5. **Lua API 6: `ffxu.anim`** (Lua first, grow the API).
   - `ffxu.anim.override(motion, spec)` (`"c001:0x1040"` or a number; `asset`, `blend`, `mask`, `loop`) and
     `ffxu.anim.clear(id)`.
   - `ffxu.anim.rig(model)` and `ffxu.anim.socket(slot, name)`, read-only.
   - `.motion`, `.motion_frame`, `.motion_speed`, the done bit (B157 follow-up) on battlers and party actors.
   - Event `motion(slot, motion, frame)` on a change only.
   - A live reload clears the mod's registrations first. A bad registration is refused with an overlay error, as mod
     errors are now. Lua never runs per bone or per frame in the pose path; keep the 2 ms frame-handler budget.
   - Document API 6 in `docs/modding.md`. An API 1-5 mod runs as before.
6. **A test pack with an original clip.** Make the clip in code or by hand, never from game data: for example a
   wave, or an exaggerated walk on the stand-in. Register it for one field motion of Tidus (walk or idle) and drive
   it on `--anim-standin=c001`.

Out of scope:
- IK and foot planting. Lane 5's review proposes hand IK for big NPCs' props (n050/f099). Record it as a follow-up;
  don't build it here unless it is small.
- Readers (lane 8), B90 `c10x` (lane 6), creatures (lane 9), the content SDK (lane 10).

## Classic does not change

With no registration, nothing new is scheduled, built or allocated. With a registration, characters not covered keep
their numbers. Classic (F7) never shows an override.

## Checks (spec §7)

- **In step:** the test clip on Tidus at ×1, ×2 and ×4, at 60 and 144 fps caps, devsave 7. The clip's frame follows
  `MotionFrame` (log the drawn clip time against the game's frame); no repeats, back steps or jumps
  (`--selftest-game-frames`); blends in and out over hokan as the game does. Keep 60 fps clips of ×1 and ×4 in
  `.scratch/`.
- **Lua:** EditMode tests for registration, refusal (unknown motion, bad rig, path outside the pack, oversize), and
  clearing on reload. One live hot reload that swaps the clip.
- **Classic exact:** `tools/xleft.sh sweep 7 15 27` exact.
- **Cost (§4.8):** one field bench on x-left `--exclusive` (≤300 s): Classic, the stand-in, and the stand-in with the
  override. Main-thread work, render thread and GPU (mean, p95, p99), and GC. Budget: +0.25 ms mean and 0 B GC a
  frame over the stand-in without overrides. It is a guide.
- **Tests and build:**
  - Native: only if you touch it.
  - `tools/unity.sh check`.
  - `tools/unity.sh test EditMode "Rig|Anim|Retarget|Pose|Motion|UpdateCursor|Modding|Lua"`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder
    (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/anim-clip-overrides`) and `--mute`.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git. The test clip is original. Pictures and clips stay in
  `.scratch/`.
- **The machine:** one Unity job at a time; check `free -g` first. Code must be IL2CPP-safe.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step.
- **Long jobs:** never sit waiting. Run them in the background and keep working.
- Lane 8 (B173 anim-readers-2) runs at the same time in another worktree. Merge `ffxu-dev` when the lead says
  something landed.

## When done

Write `.scratch/anim-clip-overrides/REPORT.md`:
- line 1: `ready <sha>`;
- then what was built, the pack format, the Lua API 6 calls, the in-step table (case, worst frame, clip time vs game
  frame), the blend cases, the cost table, the clips' paths, and follow-ups for lanes 9-10.

Commit it last with `git add -f`. Clean your run folders on both boxes, then stop.
