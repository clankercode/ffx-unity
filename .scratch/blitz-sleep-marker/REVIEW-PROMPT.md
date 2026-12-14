# Review and fix B362 blitz-sleep-marker (agy Gemini 4 Neon, high)

You own the independent review of lane B362 in `/data/projects/ffx-unity-wt/blitz-sleep-marker` (branch
`lane/blitz-sleep-marker`). The implementer (glm-5.4) reported `ready 84f0e3c81`; its report is
`.scratch/blitz-sleep-marker/REPORT.md`; the brief is `docs/lanes/briefs/B362-blitz-sleep-marker.md` (owner: a sleeping
blitzball player's minimap marker should be drawn darkened). The diff is `git diff ffxu-dev...HEAD`: the native match
record "FXBZ" goes to v3 (848 bytes: a status byte and sleep ticks per slot after v2's 800), the radar draws a sleeping
swimmer at 65% of his team colour, Lua swimmers gain `asleep`/`sleep`, a `--blitz-sleep` direct-state drill.

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. The field: the lane says sleep is the Atel variable `v95[slot]` in `bltz0000` (`v94` in `bltz0002`), a tick
   countdown. Check this read-only against the shipped scripts and references (`upstream/ffx-rust`, ff33 notes,
   `/data/projects/ffx-*`), every blitzball map/script that runs a match (tutorials, tournament, league), and slot
   order (both teams, 12 slots). A wrong field or slot is a blocker.
3. Native safety (this matters now: release 185's EditMode run shows memory corruption since build 184, lane B363):
   the reader only reads, never writes game memory; every read is bounds-checked; it refuses cleanly when no match or
   no game is loaded; the v3 size is asserted on both sides; v2 readers/older records stay safe.
4. The look: darkened but readable on both team colours, both looks, the arrow too; waking restores at once; no
   per-frame allocation or string work (idle 0 B).
5. Fix the class: anything else that draws a blitz player (cards, Lua HUD mods) and the other statuses in the same
   field: say what you did or left.
6. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`; `tools/unity.sh test EditMode
  "Blitz|Modding"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-sleep-review`, developer saves only: the `--blitz-sleep` drill
  in both looks, and try for a real sleep tech in a match if a developer save allows. Look at the pictures yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-sleep-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/blitz-sleep-marker/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line
2 `reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only, then commit it), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git (no pictures, no game text); clean the boxes after (`--host x-left clean --all`,
  `--host x-boss clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
