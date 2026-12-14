You are the implementer for lane B338 bossbar-kill-overkill in /data/projects/ffx-unity-wt/bossbar-kill-overkill
(branch lane/bossbar-kill-overkill). Read docs/lanes/briefs/B338-bossbar-kill-overkill.md and do what it says, following its Rules. Keep .scratch/bossbar-kill-overkill/STATE.md
current (step, findings, what's running with its PID). Finish with .scratch/bossbar-kill-overkill/REPORT.md (line 1 `ready <sha>` or
`blocked <sha>`), committed last with git add -f.

Notes:
- Fix the class (RULES): the killing blow's number for every role, and every overkill style against the reference.
- Never end your turn while a build or player run is going: wait on its exact PID (tail --pid) and carry on.
- If a turn ends on a server error, carry on from STATE.md.
