review atel-breaks: land with follow-ups
32197d0e (the last fix; this file is the commit after it)

Independent review (Opus, high) of lane B73 at be26752c, `ffxu-dev` merged twice (a4ecf7e8, then d08f798d with B74).
Two bugs fixed here, one commit each, both with a native test that fails without the fix.

## Fixes (in this branch)

1. **1b1ef673 A breakpoint set while the game runs could be dropped before it was written.** `last_room` is updated
   only at boundaries where something is armed. Arm, clear, change room, then set a breakpoint while running: at the
   next boundary the stale `last_room` read as a room change, and `observe_boundary` dropped every breakpoint,
   including the new one, before its `0x40` was written. The breakpoint vanished from the list without a reason. The
   queue path now records the room it was set in (the parked path already did). Test
   `a_breakpoint_queued_while_running_survives_a_stale_last_room` runs the boundary logic, then the real
   `script_run` to the hit (bit 15, offset 3).
2. **32197d0e Clearing a breakpoint did not restore the game's `ctrl + 0x64` entry exactly.** Clear wrote
   -1/0/0/0 into the entry instead of what was there, while the game's `AtelRequireCtrlWork` sets only `+0`, so the
   ctrl work was not byte-exact after a clear. A slot whose `+0 >= 0` (set by the game itself) could also have been
   taken over and lost. Now the 16 bytes are saved and restored on both paths (clear and `atel_remove_ctrl_work`),
   and a slot the game holds is refused. Test
   `the_ctrl_work_and_block_are_byte_exact_after_four_breakpoints_and_the_games_slot_is_kept`: four set, a fifth
   refused, the whole ctrl work and block compared after clearing, and the game's slot left untouched.

## The carried patch

- Read against pinned `0bdfabe`. All three carried patches apply in order to a clean `git archive`. The result is
  byte-identical to `.build/ffx-rust-patched/0bdfabe4005b-a2d46fede67f` (`diff -r`: no output).
- Unarmed, every hook site costs one relaxed atomic load and a branch: stores (`watch_target()`), natives
  (`watch_target()` before; `execute_native` is a move of the old body with the same writes, order and returns),
  `0x40` (`breaks_active()`), `atel_remove_ctrl_work` (`notify_ctrl_removed` returns at once). No lock, no allocation
  when unarmed.
- With nothing armed, `breakpoint` runs the upstream code unchanged, so the game's own `0x40` entries work as before.
  Only while FFXU has a breakpoint set does it change two things: the `mode == 3` early stop and the stepped-poll
  skip. Mode is the ctrl work's `+8`, which is 3 only after a hit or the game's own stepping.
- The write-up says why, what changed, the tests, and how to drop it. Missing: what upstream would need (a public
  observer trait instead of statics; see follow-up 4).

## Writes into the game: restore cases

Checked in code, tested natively or live:
- clear (native and live): byte-exact, FNV over 69,728 B on save 7, x-boss and x-left;
- 4 slots and a 5th refused (native, new test); the game's own slot refused (native);
- room change through `atel_remove_ctrl_work` (lane test plus the restore change);
- breakpoint set while running, after a room change (native, fix 1);
- close and quit: `clear_all` on close, `reset(shared)` in `stop`;
- a second set on the same PC is refused ("already set"), so the saved byte can't be overwritten;
- the worker ending while parked: the block stays, the byte is restored on clear;
- disassembly and worker reads mask `0x40` (`mask_breakpoints_in_copy`, `original_byte_at`).

Not tested (follow-up 1): a save (F12, autosave) taken while a breakpoint is set. Breakpoints exist only while the
view is open (close clears them), and the `0x40` sits in the script block, not in `g_SaveData`. I expect no leak but
did not run it.

## Pause and threads

A hit sets the native `requested` flag (`request_break_pause`, under the boundary lock). The view then claims its own
`HoldPause` owner. Resume and close release only that owner: another holder (Esc menu, F12, map) keeps the game
paused, and the status line names them. Step 1 is `Game.Step(1)`. Two hits in one update: only the first is recorded
(`pending_frame_hit.is_none()`); follow-up 2. Lock order is boundary then state (`with_parked_boundary`) and never
the reverse. Hooks take the state lock on the game thread and never wait on Unity. Unity reads the hit as a JSON copy
taken under the lock; a packed sequence number avoids allocation while idle.

## F9 / R3 overlap

After the merge, B74 covers both (read, not run live). `FpsOverlay` uses `PressedFree` and `MapView` uses
`PadPressedFree`, and both are quiet while `host.Captured`; the Atel view captures input whenever it is open. Pad
Select also opens the Esc menu in `PauseView`, which routes with `host.Captured`. Not tested live; follow-up 3 would
cover it.

## Cost (x-left Radeon RX 5700 XT, Vulkan, `--exclusive`, 1861×1024, devsave 7)

Player-loop work minus waits, mean/p95 ms:
- Unarmed vs no patch: same `--bench=field` 30 s window, back to back. Build 058 (`ffxu-dev`, no patch):
  work 3.99/8.63, render 0.84/1.18, GPU 2.83/3.94, 233.9 fps. Lane: work 4.06/8.60, render 0.85/1.19,
  GPU 2.82/3.78, 230.2 fps. No measurable difference.
- Self-test phases (8 s each): unarmed closed 4.078/8.814; armed closed 4.072/8.962; armed open 4.557/11.437 (render
  0.907, GPU 3.090); unarmed after 4.062/8.964.
- Others on the GPU 2.4–2.5% average, box CPU 28–30%, same clocks.
- Armed, closed: C# reads one packed `ulong` a frame, with no allocation (GC −1.0 KB/frame shows the counter is off,
  in both builds).

## Checks run

- native build, install-unity, test, clippy: before fixes 283/0 (2 ignored); after fixes 285/0 (2 ignored), clippy
  clean.
- `unity.sh check` ok. EditMode before fixes: 1271/1/7, the failure being `ModdingTests` 105.6 vs 100 ms (the
  BACKLOG flake). After: 1276/0/7 (8 Atel tests pass).
- `--selftest-atel-breaks` PASS on x-boss (hidden) and x-left (`--exclusive --breaks-cost=8`).
  `--selftest-atel-view` PASS on x-boss (workers=68).
- Sweep 7 15 27: 3/3 PASS, exact, median/worst 6.910/9.282. Privacy: clean.

Pictures: `.scratch/atel-breaks/review/shots/01-bp-hit.png` and `02-watch-hit.png` (x-left, 1861×1024). The lane's own
1280×720 pictures (`shots/s7/`) were also checked: banner, watch bar, gutter and list are readable, nothing clipped.
Logs are in `.scratch/atel-breaks/review/`. Both boxes cleaned.

## Follow-ups (not built)

1. A test that saves (F12, autosave) with a breakpoint set and the view open, then checks the save.
2. Two watch writes in one update: count them and show "+N more" in the banner.
3. Self-test through the real input: press `B`/`F9`, pad Select/R3 and the gutter through InputSystem, and check
   that the overlay and the room map stay shut. Today it calls `view.SetBreakpoint` directly.
4. Upstream: an observer trait on `Script_Run` and `atel_remove_ctrl_work` in place of statics. Add it to the
   write-up.
