# Review and fix B353 ctb-chains (agy Gemini 4 Neon, high)

You own the independent review of lane B353 in `/data/projects/ffx-unity-wt/ctb-chains` (branch `lane/ctb-chains`).
The implementer reported `ready da3c97c32`; its report is `.scratch/ctb-chains/REPORT.md`; the brief is
`docs/lanes/briefs/B353-ctb-chains.md` (owner report 2148: Anima's CTB portrait is framed on her chains, not her).
The diff is `git diff ffxu-dev...da3c97c32` (7 files: `PortraitFraming.Core/CoreCentre`, `BattlePortraits`,
`PortraitSelfTest`, tests).

Claimed rule: points within 2.2x the median radius of the coordinate median stay; points beyond stay only if their
local neighbour count within 1.4x median radius is at least 25% of the body's 85th-percentile density, so thin
chains, whips, tails and props drop out of the framing for every model.

## Do

1. Merge `ffxu-dev` into the lane first (it is behind) and commit the merge.
2. The rule changes far more than Anima. Look at `.scratch/ctb-chains/census-aeons.png` and `census-fiends.png`:
   Valefor 57%→88%, Bahamut 61%→84%, Mindy 43%→74% and Ifrit now look like tight close-ups; Yojimbo 68%→49%,
   Piranha B 31%→25%. For each changed portrait, say whether it is better, the same or worse for the player
   (a recognisable head-and-shoulders or body, not a crop of a wing or a torso). Fix any that got worse without
   undoing Anima. B37 (ctb-portraits) set the original rules; keep its framing modes.
3. Party members (all 7, FFX and FFX-2 models, HD on/off) must be unchanged: check pictures, not only numbers.
4. Cost: the density pass runs over posed vertices. Measure it per portrait update and in a busy battle; 0 B/frame.
5. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Portrait|BattleHud|Ctb|WeaponGroup"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ctb-chains-review`, developer saves only: the aeon census and a
  party portrait sheet, both looks; look at every picture you take.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ctb-chains-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/ctb-chains/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git (pictures stay untracked); clean the box after (`--host x-left clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
