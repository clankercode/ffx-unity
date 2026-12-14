You are the implementer for lane B337 speaker-names-2 in /data/projects/ffx-unity-wt/speaker-names-2
(branch lane/speaker-names-2). Read docs/lanes/briefs/B337-speaker-names-2.md and do what it says, following its Rules. Keep .scratch/speaker-names-2/STATE.md
current (step, findings, what's running with its PID). Finish with .scratch/speaker-names-2/REPORT.md (line 1 `ready <sha>` or
`blocked <sha>`), committed last with git add -f.

Notes:
- Fix the class, not the instance (RULES): one rule for every case, with a census.
- Never end your turn while a build or player run is going: wait on its exact PID (tail --pid) and carry on.
- If a turn ends on a server error, carry on from STATE.md.
