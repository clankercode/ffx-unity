# B553 auto-run-after-battle: Auto-run Until keeps circling after each battle, not only the first

Owner report, build 246, Remastered, ×3, auto battle on, Lua mods incl. smart-autobattle and walk-model. Read only
its text, screenshot, `map.png`, `snapshot.txt` and `player-log-tail.txt`; never load or copy the report's saves.

1. `.scratch/owner-2026-12-18g/reports/2026-12-18_1340_nagi05/` (Cavern of the Stolen Fayth, `nagi05`): "tried auto
   battle run until, and it worked for one fight, then died".

## What is known

- B524 auto-run-until (landed 28f0b4eed) and B523 smart-autobattle-2 (in review). Code:
  `Runtime/Modding/FieldLoopDriver.cs` (steering, `TryFindPlayer`, `PauseSteering`), `Runtime/Modding/ModHost.Api51.cs`
  (`PollLoop`: battle pauses; `!s.Control || !s.HasLeader` for over `NoControlGraceUpdates` = 900 updates ends the run
  "no player control"), the self-test `AutoRunUntilSelfTest.cs`.
- The log: circle planned (12 points, radius 30), "pausing … battle=True" at update 4338, battle won, auto results
  skip ("open for 108 game updates"), then twice `scene hold: … control with no leader drawn, not held: save
  availability 2, game menu True` and the walk-model swap `x2-models: retarget c001 -> c121`. No "resumed" and no
  "ending (…)" line follows; the owner saw it stop. The leader was in the field at the report (c001 at 20.8, 2.7,
  203.6).
- Likely causes, check in this order: (a) after the battle the leader is drawn by the walk model (c121), so
  `TryFindPlayer` (first actor with `Actor.Player`) or `HasLeader` never finds a player and steering stays paused
  until the 900-update grace ends the run; (b) the driver's `_paused`/`_planned` state after a battle return keeps it
  from re-planning; (c) the results skip's input hold (`auto-battle results skip`) and the loop's own hold fight.
- The B524 self-test passed with one battle and without the walk-model mod: that is why this was missed.

## Do

1. Reproduce on a developer save in an encounter room (nagi05 if a developer save reaches it, else any) with the
   smart-autobattle and walk-model mods on, ×3: Run Until with "None" stop, let it fight at least 3 battles. Log
   each pause/resume/end with its reason.
2. Fix the class: every way the field comes back after a battle (results skip on/off, walk model on/off, an HD
   model, a level-up screen, a captured fiend's toast) must resume the same circle. Leader lookup must use the same
   rule everywhere (driver, host `HasLeader`, scene hold): one helper.
3. When a run does end, the reason is shown (toast and the mod's status), never a silent stop.
4. Tests that fail first: the leader-lookup rule with a walk-model actor; a pause → battle → results → resume
   sequence on number-only fixtures; the end reason reaches the mod.
5. Grow the self-test: 3 battles in a row, walk model on.

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` then
  `tools/unity.sh test EditMode "<filter>"` (start from
  `AutoRun|FieldLoop|ModHost|Modding|WalkModel|AutoBattle|AllocationWindowsRuleTests|UiOrderTests`).
- Live hidden on x-boss, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/auto-run-after-battle`, developer saves only: the
  3-battle self-test PASS with the walk model on and off; log lines in REPORT.md.

## Not this lane

- Smarter Autobattle's own rules (B523).
