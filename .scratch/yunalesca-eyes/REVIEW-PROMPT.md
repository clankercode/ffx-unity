# Review and fix B325 yunalesca-eyes (agy Gemini 4 Neon)

You own the independent review of lane B325 `yunalesca-eyes`: the worktree `/data/projects/ffx-unity-wt/yunalesca-eyes`
(branch `lane/yunalesca-eyes`). The implementer reported `ready ff8dd0fd2`; its report is
`.scratch/yunalesca-eyes/REPORT.md`; the brief is `docs/lanes/briefs/B325-yunalesca-eyes.md`. The diff is
`git diff ffxu-dev...ff8dd0fd2` (13 files, +346/-51).

The owner reported that Yunalesca's eyes (and tongue) were missing in her last form. The lane found that her model
holds a second skeleton (`SkeletonNode2_*`) that FFXU never posed, because bone names were parsed with a hard-coded
`"SkeletonNode_"` prefix. It added `StateView3D.BoneDriver.TryParseSkeletonElement` and used it in about a dozen places.

## Do

1. **Correctness of the parse.** `SkeletonNode<digits>_<uint>`: check it matches the game's own rule (the report cites
   `ChrMeshInstances_buildSuffixes_006a2390`), never mis-parses names that are not bones, and that a second
   skeleton's element numbers can't collide with the first one's in any of the places that now use it (bone driver,
   Burst `PoseBatch`, clip bases, reserve holder cache, raw bone transforms, snapshot element lookup, rig views,
   garment skin, cloth retarget, retarget, blink, portraits, party picker). Look for any place that still hard-codes
   `"SkeletonNode_"` (grep the whole Runtime tree) and say whether it matters.
2. **The class.** The census says only `m130` uses a numbered second skeleton. Check that claim, and that every other
   model poses exactly as before (sweep, plus one field and one battle with party models).
3. **Look at it.** Read the lane's pictures in `.scratch/yunalesca-eyes/before-p3/` and `after-p3/`, then make your own
   on x-left from the head you review: Yunalesca phase 3 (the report's command line), both looks, ×1 and ×4, and one
   other boss with HD faces/hair on. Eyes in their sockets, tongue in the mouth, nothing else moved.
4. **Cost.** The parse runs in hot posing paths: no allocations, no per-frame strings (`AllocCounter` where it fits).
5. Fix what you find, each as its own commit with a test where one fits.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode` with the filter
  `"CharacterPose|Backface|HiddenPart|ClassicMaterial|RigMap|Portrait|ClothGarment|Retarget|PartyPicker|Blink"`.
- Live (fresh `tools/unity.sh build linux64`, `tools/xleft.sh --host x-left sync`): the phase-3 pose self-test in both
  looks; `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yunalesca-eyes-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/yunalesca-eyes/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, what the pictures show, cost, checks, follow-ups, and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yunalesca-eyes-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both
  sides).
- Processes:
  - Never `pgrep -f`, `pkill -f` or `killall`, not even read-only. Stop only PIDs you started and recorded
    (`$!`); wait on exact PIDs.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A release build (`tools/release.sh`) may hold the build lock for a while: queue behind it, never break it.
