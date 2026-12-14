# Review and fix B345 ragdoll-float (agy Gemini 4 Neon, high)

You own the independent review of lane B345 in `/data/projects/ffx-unity-wt/ragdoll-float` (branch
`lane/ragdoll-float`). The implementer reported `ready 9d395a1c5`; its report is `.scratch/ragdoll-float/REPORT.md`;
the brief is `docs/lanes/briefs/B345-ragdoll-float.md` (owner reports 1052 mtgz07_a: underwater ragdolls float
into space; 1213 dome00_a: low-HP ragdolls stay curled). The diff is `git diff ffxu-dev...9d395a1c5` (11 files,
about 1130 lines: ragdoll joints, water medium, census, RagdollSelfTest, RagdollTests). A glm54 helper already
reviewed it inside the lane (6 findings, fixed in 9d395a1c5); yours is the independent review.

Claimed causes and rules:
- Curl: since 58c5f4108 joints were built in the fall pose, so a low-HP kneel became each joint's rest. Now joints
  are built about the BoneDriver rest pose, anchors from the fall pose, limits start at bend+6° and ease to the
  plan's over 1.2 s, for every character and pose.
- Float: air was the only medium. The FXBV water bit (byte 50) now picks Under: 4% weight, drag 1.6/3.2, hover
  0.95/1.05/1.15 body sizes from the smallest free seed, ceiling 1.5, drift/tumble fading over 9 s, then sleep.
- Air and the KO hand-back unchanged. Flags `--ragdoll-rest=fall`, `--ragdoll-medium=air|water`,
  `--ragdoll-census[=low]`.

## Do

1. First merge `ffxu-dev` into the lane (it is behind; B348-B350 landed) and commit the merge.
2. Check both causes against the code and history (`git show 58c5f4108`). Is the rest pose right for every model
   kind (FFX party, FFX-2 models, HD models, monsters that ragdoll, Classic and Remastered)? Is the water bit read
   from the game's own battle data, and is it the right bit for every underwater battle (not only mtgz07)?
3. The census metric: Rikku reads 8.5° against the 10° line. Is that a real near-fail or a fair reading? Look at
   `.scratch/ragdoll-float/pictures/` (rikku-sheet.png) and say which.
4. Cost: the report says the brief's 0.4 ms ragdoll-cost check fails in both old and new runs and calls it noise.
   Main-thread mean 2.78 → 3.34 ms with ragdolls on. Measure it yourself (`--exclusive` ≤300 s) and say whether the
   water medium's awake bodies are the cost and whether it is within the budget.
5. KO hand-back and revive in both media, a body that dies while another is still settling, and room/battle end
   while bodies are awake: no leaks, no stuck bodies, no NaN.
6. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Ragdoll|Battle"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ragdoll-float-review`, developer saves only: one underwater
  battle and one low-HP death, both looks; the census (`--ragdoll-census=low`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ragdoll-float-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/ragdoll-float/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean the box after (`--host x-left clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
