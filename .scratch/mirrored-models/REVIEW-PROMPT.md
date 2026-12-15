# Review and fix B372 mirrored-models (agy Gemini 4 Neon, high)

You own the independent review of lane B372 in `/data/projects/ffx-unity-wt/mirrored-models` (branch
`lane/mirrored-models`). The implementer reported `ready e81314802`; its report is `.scratch/mirrored-models/REPORT.md`
(evidence beside it); the brief is `docs/lanes/briefs/B372-mirrored-models.md`. The diff is
`git diff ffxu-dev...HEAD` (11 files: `SkinMirrorCull`, `ActorFadeDepth`, `ActorFader`, `StateView3D`,
`EnemyModelPreview`, `PartyPickerStage`, tests).

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **The cull rule.** `NeedsCullFlip` now flips when `det(boneLocalToWorld) * sign(det(bindpose)) < 0`. Check the
   claim it rests on: Unity draws a `SkinnedMeshRenderer` with an unscaled draw matrix, so hardware
   `oddNegativeScale` never flips skinned draws. Check it for root-mirrored actors, bone-mirrored ones (rest-pose
   negative bones: `m006` Gandarewa, `m109` Geosgaeno), a mirror on both root and bone (must not flip twice), and rigid
   `MeshRenderer`s (must stay Unity's own flip). Double-sided (`CullMode.Off`) materials must stay Off.
3. **B339 still right.** The lane changed `MirrorWindingAndAirshipPortraitTests` "for the corrected contract". Make
   sure B339's Sin airship case (owner check 308) is still drawn right, live, not only by the changed test. Say
   plainly why the old expectation was wrong.
4. **Every pass and every view.** Main, depth, `FFXU_FadeDepth`, depth-normals (SSAO), shadow caster, outlines
   (battle target outlines and B87 portrait outlines), mirror/SSR reflections (a mirror camera that inverts culling
   must not double-flip), battle portraits, `StateView3D` maps, enemy editor preview, party picker, and field and
   cutscene actors (the census lists `matu0000`, `guad0700`, `nagi0000`). Name any view still unflipped.
5. **Lifetime and cost.** Flipped material clones are released on battle end, room change, F7 look switch and
   actor fade-out; no leak over 20 battles. `HasNegativeAncestorScale` and the `MaterialRevision` refresh do no
   per-frame allocation and no per-frame hierarchy walk on unmirrored models. The report's 240 B/f "own" portrait
   cost is the same before and after: say where it comes from and whether it predates this lane.
6. **Classic.** The game culls these models single-sided with outward faces; Classic must match. Check one
   picture per look.
7. **Pictures.** Take your own before (ffxu-dev) and after pictures, developer saves only (`--devsave=106`), and look
   at them yourself: Gemini A and B (`--battle=77,0,3`), Sin's Right Fin (`74,0,0`), Penance's arms (`52,1,0`), one
   rest-pose mirrored monster (Gandarewa, e.g. `25,0,1`), both looks.
8. **Tests.** The new tests must fail on ffxu-dev's `SkinMirrorCull` (revert the runtime file in a scratch commit,
   run them, restore). Add a test for any fix.
9. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Battle|StateView|Backface|Outline|Shadow|Mirror|Fade|PartyPicker"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mirrored-models-review`, developer saves only.
- If you change product code: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mirrored-models-review tools/xleft.sh --host
  x-left sweep 7 15 27` exact, and the Gemini fight cost (main + GPU, mean + p95) against the report's.

## Finish

Write `.scratch/mirrored-models/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
