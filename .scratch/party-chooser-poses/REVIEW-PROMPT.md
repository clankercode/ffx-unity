# Review and fix B382 party-chooser-poses (agy Gemini 4 Neon, high)

You own the independent review of lane B382 in `/data/projects/ffx-unity-wt/party-chooser-poses` (branch
`lane/party-chooser-poses`). The implementer reported `ready ffe840b7c` (head f5a315b42); its report is
`.scratch/party-chooser-poses/REPORT.md` (pictures in `shots/`, logs in `logs/`); the brief is
`docs/lanes/briefs/B382-party-chooser-poses.md`. The diff is `git diff ffxu-dev...HEAD` (12 files, +1409/−107:
new `Runtime/Animation/RetargetClipPose.cs` 543 lines, `PartyPickerStage`, `PartyPickerView`, `ReserveGearStage`,
`StateView3D`, `ModelRetarget`, tests).

The lane's fixes: (1) the highlighted chooser card draws in front of its neighbours (`PickerDrawOrder`, one batched
`PickerEnsembleLayer`); (2) Tidus faces the camera more (`CharacterYawOffset("c001") = -8°`, edge yaw cap 72° → 48°);
(3) FFX-2 Yuna/Rikku in the chooser and the battle swap-party avatars play their FFX battle idles retargeted onto the
FFX-2 skeleton (`RetargetClipPose`, a zero-GC FK evaluator) and hold their FFX weapons; Rikku's camera pitch +0.10 and
her scarf chains draped by gravity for a modest framing.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **RetargetClipPose.** Is it the same math as the live retarget (`RetargetJob`, `AttachX2Canonical`), or a second
   copy that can drift? If it duplicates logic, can it share the live code instead (fix the class, not a copy)? Is it
   really zero-GC per frame; does it handle a missing bone, a clip with fewer tracks, and NaN?
3. **Draw order.** `PickerEnsembleLayer` moves the 3D quads out of each card: check card transitions (translate,
   scale, opacity), clicks/hover hit areas, the member strip, 4:3/16:9/21:9 and UI scale 1-2 are unchanged, and the
   highlighted card wins for mouse, keys and pad.
4. **Live toggle.** Turning FFX-2 models on/off with the picker open, and the swap-party avatar mid-battle: no stale
   pose, no leak (render textures, game objects), no exception.
5. **Cost.** The open picker is 1.32 ms mean / 1.64 p95 for the picker and 607 B GC per frame with FFX-2 models: is
   that new (compare ffxu-dev at FFX-2 off and on), and can the per-frame GC go to 0?
6. **Pictures.** Look at the lane's shots yourself (Tidus facing, each card highlighted, FFX-2 Yuna/Rikku holding
   weapons, Rikku's framing) and take your own of the chooser with FFX-2 on, both looks, at 16:9 and 21:9, and the
   swap-party avatar; say what each shows. Is Rikku's pose modest from the chooser camera?
7. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "PartyPicker|Formation|Portrait|ModelDetail|MenuModels|AnimClip|Reserve|Retarget"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/party-chooser-poses-review`, developer saves only (devsave 109).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/party-chooser-poses-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/party-chooser-poses/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f`
for REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save; never
  load or copy an owner report's saves.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
