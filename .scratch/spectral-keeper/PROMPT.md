You are the implementer for lane B334 spectral-keeper in /data/projects/ffx-unity-wt/spectral-keeper
(branch lane/spectral-keeper). Read docs/lanes/briefs/B334-spectral-keeper.md and do what it says, following
its Rules. Keep .scratch/spectral-keeper/STATE.md current (step, findings, what's running with its PID). Finish
with .scratch/spectral-keeper/REPORT.md (line 1 `ready <sha>` or `blocked <sha>`), committed last with git add -f.

Notes:
- The circle rule belongs in the shared battler list (B292's not-target rule), not in each mod.
- Never end your turn while a build or player run is going: wait on its exact PID (tail --pid) and carry on.
