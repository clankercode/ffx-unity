ready 6d4bafb51

# B238 il2cpp-quit

Players of 76cbfb6eb, IL2CPP (`FFXU_BACKEND=il2cpp tools/unity.sh build linux64`) and Mono, through `tools/xleft.sh`
under `--timeout`, developer save 22; evidence in `runs/` (`summary.txt`: a line a run).

**IL2CPP, x-boss hidden** (`tools/batch-boss.sh i`): a window manager's close over the movie, 3 runs: exit 0, PASS,
the PID gone after 0.95, 1.29 and 1.00 s (Mono: 0.96, 0.98, 0.98 s); windowed on x-left: 0.93-1.09 s (Mono:
0.89-0.94 s). `SelfTestExit.Quit(1)` over the movie: exit 1; code 0: exit 0. A passing self-test: exit 0
(`--movie-skip=4`; `--selftest-devsave`); a failing one: exit 1 (`--selftest-plant-stall`). Lines as on Mono:
`ffx: movies: quit asked from outside (...): refused: a movie's decoder is busy (no seek in flight); the quit over
the movie is begun (frame 703; ...; asked through SayQuit < Internal_ApplicationWantsToQuit)`; its own quit logs
`quitting over LCI_us.webm (the game's own quit)`. `MovieView.AskedThrough()` does not misread under IL2CPP, so
nothing replaces it: the hook decides by the flag `QuitNow` sets anyway.

**A close while minimized** (Mono, `--api glcore` on x-left; `tools/batch-left-min.sh`): no hang. 18 runs (a plain
run, Save power, "Pause while minimized"): exit 0, 1.06-2.06 s, mean 1.57 s, the usual lines; x-boss: 0.85-1.12 s
(3 runs); IL2CPP: 1.23-1.55 s (3 runs, extra to the brief). The hook runs 0.04-0.18 s after the close and the game
thread has ended by 0.31 s. The rest is Unity's shutdown: 0.37-0.45 s to its first cleanup line with the window shown
or on x-boss, 0.45-1.45 s with the window minimized on x-left, where the main thread waits on a futex while
`UnityGfxDeviceW` sits in `poll` on the X server: neither a throttled loop nor the decoder. Tried and dropped: the
player's pace restored in `OnApplicationQuit` (`pace-at-quit.patch`): A/B of 8 + 8 runs, 1.52 against 1.51 s.

**Runs that failed, all the lane's own harness** (`runs/summary.txt`; none is a product fault). First `i-win-close-1`
(exit 1, 10.47 s) and the first `z-run`, `z-pause`, `zdbg-run`: the close never reached a window (`window.pid` glob
unmatched in `outside.sh`; the checks had run on the Wayland Vulkan window, which no X11 tool sees, for want of
`API=glcore`), so the self-test's own "still running 8 s after the run script was told" FAIL fired and the player
ended through its own quit; reruns pass. `dbg1` and the first `z-plain` (124): `outside2.sh` died on an unbound
variable (`z`) before it closed anything; fixed, rerun exit 0.

**Changes.** No code; `docs/dev-tools.md` :190-201, :799-801, :1102-1109. No EditMode test (no logic changed), no
sweep (nothing drawn changes). `ffxu-dev` did not move.

**Checks** on 6d4bafb51 (C# and native as in `ffxu-dev`). `tools/unity.sh check`: `FFXU compile ok`.
`tools/unity.sh test EditMode "Movie|Quit|SelfTestExit"`: Passed, 200 of 200, 0 failed, 0 skipped.
`python3 -I tools/check-privacy.py`: clean.

**Not run.** A minimized Vulkan (Wayland) window: nothing can minimize it from outside.

**Cleaned.** `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`; `.build/player-il2cpp` and the 6.2 GB of
IL2CPP objects in `Library/Bee` deleted (rebuilding IL2CPP here takes 13 min again); no player of this lane runs.
Left for review: `tools/`, `runs/`, the logs, `pace-at-quit.patch`, `.build/player` (Mono).
