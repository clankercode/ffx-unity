You are the implementer for lane B336 x2-hair-see-through in /data/projects/ffx-unity-wt/x2-hair-see-through
(branch lane/x2-hair-see-through). Read docs/lanes/briefs/B336-x2-hair-see-through.md and do what it says, following its Rules. Keep .scratch/x2-hair-see-through/STATE.md
current (step, findings, what's running with its PID). Finish with .scratch/x2-hair-see-through/REPORT.md (line 1 `ready <sha>` or
`blocked <sha>`), committed last with git add -f.

Notes:
- Fix the class, not the instance (RULES): one rule for every case, with a census.
- Never end your turn while a build or player run is going: wait on its exact PID (tail --pid) and carry on.
- If a turn ends on a server error, carry on from STATE.md.
