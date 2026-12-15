# Review and fix B385 blitz-skip-button (glm-5.4, medium)

You own the independent review of lane B385 in `/data/projects/ffx-unity-wt/blitz-skip-button` (branch
`lane/blitz-skip-button`). The implementer reported `ready 706da881f`; its report is
`.scratch/blitz-skip-button/REPORT.md`; the brief is `docs/lanes/briefs/B385-blitz-skip-button.md`. The diff is
`git diff ffxu-dev...HEAD` (`CutsceneSkip.cs`, `SkipCutsceneButton`, `PauseView.cs`, the UI README, dev-tools,
`CutsceneSkipRoomTests`).

The owner's reports: the "Skip cutscene" button showed on the blitzball half-time screen and on the airship menu. The
lane made one named set (`CutsceneSkip.NoCutsceneRooms`, all `bltz*` rooms + the airship NavMap 382) read by the
button, the chord skip and the stop reason, and made a running mini-game loop (the native mini-game marker) count as
not a cutscene (found live on the Bevelle conveyor).

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. Correctness: every room in the set is truly never a cutscene the player would want to skip (check the blitz room
   list and 382 against `docs/rooms-3d-census.md`, B355/B380 airship notes and the scripts' names); real story
   cutscenes around Luca's match and the airship's own scenes (Cid, arrivals, room 382's neighbours) stay skippable.
   The mini-game marker: it can't stick on after a mini-game ends (which would hide the button in the next real
   cutscene), and it's read without per-frame allocation.
3. The button, the chord skip and the stop reason all read the same set; no second scattered map check remains
   (grep for old `BlitzMatchMap` / map-number checks).
4. The `PauseView.cs` change: what and why, no side effect on the pause menu.
5. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "CutsceneSkip|SkipCutscene|SkipFmv|Blitz|Minigame|Airship|NavMap|Pause"`.

## Finish

Write `.scratch/blitz-skip-button/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f`
for REVIEW.md only), then stop. Your final answer is one line: `B385 review <verdict> <sha>`.

## Rules

- Read `docs/lanes/RULES.md` first. Work only in this worktree. Never edit the main tree, never push, never run
  `tools/wt.sh land`. No subagents. You cannot read images; don't try.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any save.
- Long jobs: wait on their exact PID. Never `pgrep -f`, `pkill -f` or `killall`.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
