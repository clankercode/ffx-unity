You are the implementer for lane B333 double-input-speed in /data/projects/ffx-unity-wt/double-input-speed
(branch lane/double-input-speed). Read docs/lanes/briefs/B333-double-input-speed.md and do what it says, following
its Rules. Keep .scratch/double-input-speed/STATE.md current (step, findings, what's running with its PID). Finish
with .scratch/double-input-speed/REPORT.md (line 1 `ready <sha>` or `blocked <sha>`), committed last with git add -f.

Notes:
- Lane B332 auto-input-unfocused (another worktree) is changing `GameHost.HoldAutoInput` callers and may touch
  `GameInput`. Keep your change to the press-to-update mapping; when `ffxu-dev` moves, merge it and keep both sides.
- Never end your turn while a build or player run is going: wait on its exact PID (tail --pid) and carry on.
