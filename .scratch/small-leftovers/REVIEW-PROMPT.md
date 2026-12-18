You are the independent reviewer (and fixer) for lane B547 small-leftovers in
/data/projects/ffx-unity-wt/small-leftovers (branch lane/small-leftovers, ready 072d98d87, head 00b18b4dc). Work only
in this worktree. Merge ffxu-dev first if it has moved, keeping both sides.

Read first:
- docs/lanes/RULES.md
- docs/lanes/briefs/B547-small-leftovers.md
- .scratch/small-leftovers/REPORT.md
- the diff: `git diff ffxu-dev...HEAD` (five small items, one commit each, plus docs and a test fix)

The REVIEW.md now in .scratch/small-leftovers/ is an old one from another lane (B207): replace it.

Review hard, then fix what you find. Commit each fix, with a red test first where the fix is code.

1. **Each item against the brief.** For all five, does the change do what the brief asks, for every case, not only
   the one in the test? In particular:
   - item 3: the shared EncounterMapTracker. Is it read once a room, never per frame, and reset on room change, load
     and title? Does the enemy editor's field list still show the right encounters after a load into another room?
     Any per-frame allocation added?
   - item 4: does every under_minimap window forget its place on a room change, including a load and a battle return
     into a different room, and not on a battle return into the same room?
   - item 5: BattleFreeNow as one state. Does the bar's indicator, Free and Auto agree in every path: field Free
     carried into battle, Free asked in battle, battle end, look switch (F7)? Is the camera given back on Auto?
2. **Tests.** Do the new tests fail on the old code (check by reverting the product change locally)? Do they test
   the real classes, not stand-ins?
3. **Checks.**
   - Run `tools/unity.sh check`.
   - Run `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, starting from
     `GearExchange|ArenaHelper|EnemyEditor|EncounterMap|Minimap|FreeCam|BattleCameras|AutoBattleResultsSkip|ModdingTests|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`.
     Widen it if it needs to.
   - Run `tools/unity.sh test EditMode` with that filter, and write the final filter to
     .scratch/small-leftovers/filter.txt.
   - Item 5 has no still. If you can take one with a short self-test step (Free carried into a battle on a developer
     save, the bar showing "Camera · free"), do it hidden on x-boss with
     `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-leftovers`; if it would take more than about 30 minutes, say so in
     REVIEW.md as a follow-up instead.
   - PIDs 2496191, 1664712 and 3191551 are the owner's players. Never touch them.

Rules:
- Never push, never run tools/wt.sh land, and never edit the main tree (/data/projects/ffx-unity).
- Run players only through tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs.
- Never end your turn to wait for something: poll logs yourself (sleep, then tail) in the same turn.
- Use developer saves only, and never open ~/.config/unity3d/.
- Nothing from the game goes in git: `git diff --name-only ffxu-dev...HEAD` must list no picture, frame, clip or
  dump.
- Before each commit:
  1. restore any re-saved Settings/*.asset, ProjectSettings/*.asset and `git checkout -- unity/FFXUnity/Packages/`;
  2. git add;
  3. python3 -I tools/check-privacy.py;
  4. commit, with no attribution lines.
- Clean your run folders on both boxes at the end.

Finish by writing .scratch/small-leftovers/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then:
  - findings;
  - fixes, with their commits;
  - checks, with numbers;
  - an "Implementer quality (glm-5.4)" section;
  - follow-ups;
  - an owner-check paragraph (what the owner can try in a build for items 1, 4 and 5);
  - the paths of any new stills.

Commit REVIEW.md last, with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head
sha and the filter you ran. Send it to "ffx-unity" with SendMessage, then stop.
