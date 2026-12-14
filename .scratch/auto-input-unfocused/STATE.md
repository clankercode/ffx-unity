# B332 auto-input-unfocused: state

- Step: done. REPORT.md is the lane's last commit (line 1 `ready 5c5cac951`).
- Branch: lane/auto-input-unfocused (worktree /data/projects/ffx-unity-wt/auto-input-unfocused); ffxu-dev merged at
  5c5cac951 (39 commits, no conflicts).
- Done: census; `AutoInputHold` helper + 5 owners (Sphere Grid driver, cloister skip, auto Tech Copy, opening logo skip,
  a load's way out of menus); host logs, `AutoInputHeldBy`, `DisableAutoInput`; named cutscene owner; self-test flags
  `--grid-unfocused`, `--grid-plant-hold`, `--cloister-unfocused`, `--cloister-plant-hold`; docs; 17 EditMode tests.
- Checks: check ok; EditMode filter (brief's + AutoInputRun|Opening|LoadAnywhere|SaveController) 323/323 on 5c5cac951.
  Plants: 8 faults in one run fail 10 tests (logs/plant-results.txt).
- Live, x-left, player 936cad02e: grid sweep unfocused PASS (11.49 s, 1168 frames); cloister skip unfocused PASS
  (4.25 s, 0 taps); both plant-hold runs FAIL as they must. Sweep 7 15 27: 3/3 exact. Both boxes cleaned.
- Not run live: Tech Copy, logo skip, load's way out (no self-test).
- Running: nothing. Every PID this lane started has finished (build 2580111 was stopped by hand before it took the lock).
- Finished PIDs: check 2360812, 2382862, 2395215; gate1 2412019, 2419905, 2523593; build 2580111 (stopped), 2851534 (ok).
  The gate-plant, live-run, gate2, sweep, clean, gate3 and gate4 PIDs were each waited on with `tail --pid` and have
  finished; their lines were replaced when this file was rewritten.
