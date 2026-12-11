land
reviewed head cac5d2e5a

1. Numbers: all match `runs/` (IL2CPP close 0.954/1.292/0.995 s, Mono 0.964/0.977/0.975 s, windowed IL2CPP
   0.930-1.086, Mono 0.886-0.938; exit codes as stated; IL2CPP minimized 1.234/1.543/1.546; x-boss 0.849-1.119).
   The "18 runs, 1.06-2.06 s, mean 1.57 s" is the t/u/z/v/a set (recomputed 1.058-2.062, mean 1.567); the b set
   (the pace-at-quit A/B arm, up to 2.165 s) is rightly kept out; the A/B means are 1.514 and 1.520 s.
2. Failed runs: all harness faults, no product problem. `i-win-close-1` (first) and `z-run`/`z-pause`/`zdbg-run`:
   no close reached the window (unmatched `window.pid` glob; the checks used the Wayland Vulkan window, no `--api
   glcore`), so the self-test's own "still running 8 s" FAIL fired and the player ended through its own quit;
   reruns pass. `dbg1` and the first `z-plain` (124): `outside2.sh` "z: unbound variable" before any close.
   Report did not say so: added a paragraph to REPORT.md.
3. Origin claim holds: `WantsToQuit` returns true on `_quitThrough` (set only in `QuitNow`) or when `OutsideQuit`
   judges on view state; `AskedThrough()` is only inside `SayQuit`'s log string.
4. Minimized cause supported by `*.trace` (recomputed over 25 runs): hook 0.04-0.19 s, game thread end 0.08-0.31 s
   after the close; the gap from there to `[Physics::Module] Cleanup` is 0.37-0.40 s windowed, 0.45-1.44 s minimized
   on x-left. `threads` show the main thread in futex waits; the `poll` on the X server is seen in some runs
   (a1-plain: 21 samples) but not all (k-plain: none, which is x-boss). Weaker than the prose, not wrong.
5. Docs: three passages are in fitting sections, every line at most 120 characters, privacy check clean. No fix.

Follow-ups: none needed. Nit: the Mono windowed "0.89-0.94 s" includes `t-win` (0.886), not only the three
`m-win` runs (0.909-0.938).
