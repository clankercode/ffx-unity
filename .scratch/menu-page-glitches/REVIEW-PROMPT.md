# Review and fix B373 menu-page-glitches (glm-5.4, medium)

You own the independent review of lane B373 in `/data/projects/ffx-unity-wt/menu-page-glitches` (branch
`lane/menu-page-glitches`). The implementer reported `ready 94765f735`; its report is
`.scratch/menu-page-glitches/REPORT.md` (run logs in `runs/`); the brief is
`docs/lanes/briefs/B373-menu-page-glitches.md`. The diff is `git diff ffxu-dev...HEAD` (12 files: `StatusPage`,
`StatusOverdriveState`, `ExtraStyledPage`, `ExtraMenusDriver`, `AeonsPage`, two self-tests, three test files).

The lane's causes: (1) Status drew its main body (about 470 px) for the game's in-between control states 7/9/11/13
on Next Page; it now keeps the outgoing sub-page until the next wait. (2) The Aeons driver sent taps on a stale
window focus, between the game's waits; a stray Cancel closed Aeons and a stray Confirm reached "not enough items".
Taps now go out only at the game's waits (`AeonWaits`), the commit hold ends only on a settled wait, and styled pages
hold their last frame (at most 0.25 s) between places.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Never a lost or doubled input.** Read `ExtraMenusDriver` and `AeonsPage`: a tap the player made while the game
   is between waits is either sent once at the next wait or dropped on purpose (say which, and that it can't be sent
   twice); the hold can't stick forever (the game never settles, the menu closes, a room or battle change, the game
   speed ×1/×2/×3); Back/Cancel from the player still closes Aeons when the player meant it.
3. **The held frame.** `ExtraStyledPage` holds the last frame up to 0.25 s: check what shows when the page really
   closes or the menu closes inside that window (no stale page over the main menu or the field), and that Status's
   `Settled` rule can't keep an old character's page after a character switch (L1/R1).
4. **The class.** The report's census says only Status and Aeons were wrong. Spot-check two other pages it lists
   (Items, Equipment) in code for the same "drawn or tapped on an in-between state" pattern.
5. **Tests.** The new tests must fail on ffxu-dev's runtime files (revert them in a scratch commit, run, restore).
   Per-frame cost: no allocation added on the hold path.
6. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "FieldMenu|StatusOverdrive|AeonsPage|StatusPage|AeonPage|Input|TriangleHeader|ExtraMenus|Overdrive|CharacterRename"`.
- No live runs needed unless you change product code; then
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-page-glitches-review tools/xleft.sh --host x-left run ...
  --selftest-...` for the self-test you touched (devsave 109), and
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-page-glitches-review tools/xleft.sh --host x-left sweep 7 15 27`
  exact. You can't read images: say so where a picture would be needed, and leave it as a follow-up.

## Finish

Write `.scratch/menu-page-glitches/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f`
for REVIEW.md only, then commit it), then stop. Clean any run folders you made on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save; never
  load or copy an owner report's saves.
- Long jobs run in the background; wait on their exact PID and keep working.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
