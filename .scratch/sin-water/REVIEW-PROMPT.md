# Review and fix B352 sin-water (agy Gemini 4 Neon, high)

You own the independent review of lane B352 in `/data/projects/ffx-unity-wt/sin-water` (branch `lane/sin-water`). The
implementer reported `ready 8513a56b8`; its report is `.scratch/sin-water/REPORT.md`; the brief is
`docs/lanes/briefs/B352-sin-water.md` (owner report 2143, `sins00` at ×2: harsh edges and too reflective in
Remastered). The diff is `git diff ffxu-dev...HEAD` (13 files, about 400 lines: `FfxuRoomFloor.shader` loses its
`FloorDepth` and `DepthOnly` passes, `GroundShadowView`/`FfxuGroundShadow.shader` get a `GroundShadowFloor` pass so
blobs still land on rebuilt floors, `RebuiltRoom.TryGetActiveFloor`, census, tests).

Claimed cause and rule: `sins00` has no water material at all; the rebuilt 2D room's walk-mesh floor wrote depth, so
the room's FXDR water and cloud effects were clipped to the walk-mesh polygon, showing the painted sky and airship
through hard-edged holes. Rule: rebuilt 2D room floors never write depth. Census: 12 of 78 rebuilt rooms were
clipped (sins00, mtgz03, znkd12, znkd13, bvyt0x, azit0x, djyt05); all now match flat, 0 regressions.

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. What needed that floor depth? Find every reader of the active depth and the depth-only pass in rebuilt 2D rooms
   (SSAO and its depth-normals, screen-space reflections, water's scene depth copy, soft particles, fog, depth of
   field, see-through/fade circles, room shadows B149, outlines, click-to-move picking B70, footstep effects, the
   3D room characters' sorting against the floor) and show each one still works or now uses something correct. Is
   `DepthNormals` still enough for SSAO without a depth write?
3. Characters and props standing on a rebuilt floor: do they still sort right (no floor drawn over feet, no feet
   through the floor), both looks, with Shadows Off / Low / High and SSAO on and off?
4. The new `GroundShadowFloor` pass: stencil use (ref 64) against other stencil users, blobs only on the floor and
   not on walls or characters, no double blobs, cost.
5. The census: is the "rebuilt vs flat" metric able to see the bug class (it reports 12 rooms), and are the 5
   rooms called "animation noise" really that? Look at `.scratch/sin-water/before` and `after`.
6. The owner said "too reflective": is anything in `sins00` still shinier than Classic after this fix? Compare with
   Classic (F7) in both camera views.
7. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Water|FallingWater|Underwater|Rooms3D|GroundShadow|Ssao"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-water-review`, developer saves only: `sins00` both views
  (`--devsave=108`), two other fixed rooms from the census, one rebuilt room with characters walking near the
  camera, Shadows Off/High.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-water-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/sin-water/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean the boxes after (`--host x-left clean --all`, `--host x-boss clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
