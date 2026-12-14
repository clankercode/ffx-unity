You are the implementer for lane B339 sin-airship in /data/projects/ffx-unity-wt/sin-airship
(branch lane/sin-airship). Read docs/lanes/briefs/B339-sin-airship.md and do what it says, following its Rules. Keep
.scratch/sin-airship/STATE.md current (step, findings, what's running with its PID). Finish with
.scratch/sin-airship/REPORT.md (line 1 `ready <sha>` or `blocked <sha>`), committed last with git add -f.

Notes:
- Two separate faults: the airship avatar in Cid's fights, and Sin's mirrored right fin. Fix both as classes (RULES).
- The owner's saves ffx_528-531 are allowed only as the brief says (run-folder copy, never committed, deleted after).
- Never end your turn while a build or player run is going: wait on its exact PID (tail --pid) and carry on.
- If a turn ends on a server error, carry on from STATE.md.
